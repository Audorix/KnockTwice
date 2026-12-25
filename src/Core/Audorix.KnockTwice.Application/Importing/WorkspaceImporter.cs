using System.Globalization;
using System.Text.Json;
using Audorix.KnockTwice.Application.Administration;
using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Conversations;
using Audorix.KnockTwice.Application.Organizations;
using Audorix.KnockTwice.Application.Realtime;
using Audorix.KnockTwice.Application.Widgets;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.Application.Importing;

/// <summary>
/// The dry run and the import itself (Phase 80). A channel is written in batches; each batch is
/// saved together with the position it reached, so a try after an error or a crash continues after
/// the last saved message and nothing is written twice. Nobody is in the channel until it is
/// complete. Nobody is notified: old messages are history (see ChatXDbContext).
/// </summary>
public sealed class WorkspaceImporter(
    IWorkspaceImportStore store,
    IConversationStore conversations,
    IOrganizationStore organizations,
    IVisitorAccounts standIns,
    IAttachmentStorageProviderRegistry storage,
    IRealtimePublisher publisher,
    AuditService audit,
    TimeProvider time)
{
    private const int BatchSize = 200;
    private const int MaxListed = 1000;

    public static string Key(string sourceId) => $"{WorkspaceImport.Slack}:{sourceId}";

    public async Task<string> CheckAsync(WorkspaceImport import, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(import);
        var file = await OpenAsync(import, cancellationToken).ConfigureAwait(false);
        await using var _ = file.ConfigureAwait(false);
        using var export = await SlackExport.OpenAsync(file, cancellationToken).ConfigureAwait(false);
        var members = await MatchAsync(import.OrganizationId, export, cancellationToken).ConfigureAwait(false);
        var authors = new Dictionary<string, string>(StringComparer.Ordinal);
        var channels = new List<ImportReportChannel>();
        var listed = new List<ImportReportSkip>();
        foreach (var channel in export.Channels)
        {
            int messages = 0, reactions = 0;
            DateTimeOffset? from = null, to = null;
            var skipped = new SortedDictionary<string, int>(StringComparer.Ordinal);
            await foreach (var record in export.ReadChannelAsync(channel, cancellationToken).ConfigureAwait(false))
            {
                if (record.Message is { } message)
                {
                    messages++;
                    reactions += message.Reactions;
                    from ??= SlackExport.At(message.Position);
                    to = SlackExport.At(message.Position);
                    authors.TryAdd(message.AuthorKey, message.AuthorName);
                }
                else if (record.Skipped is { } skip)
                {
                    skipped[skip.Reason] = skipped.GetValueOrDefault(skip.Reason) + 1;

                    // Joins and the like are only counted; the list is for what someone might miss.
                    if (skip.Reason != "system" && listed.Count < MaxListed)
                    {
                        listed.Add(new ImportReportSkip(channel.Name, skip.At, skip.Reason, skip.Detail));
                    }
                }
            }

            channels.Add(new ImportReportChannel(channel.Id, channel.Name, channel.Private, channel.Archived, messages, from, to, reactions, skipped));
        }

        var unmatched = authors.Where(a => !members.ContainsKey(a.Key)).Select(a => a.Value).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        return JsonSerializer.Serialize(new ImportReport(authors.Count, authors.Keys.Count(members.ContainsKey), unmatched.Take(MaxListed).ToList(),
            export.DirectConversations, channels, listed), WorkspaceImportService.Json);
    }

    /// <param name="progress">Called with the number of messages written so far.</param>
    public async Task ImportAsync(WorkspaceImport import, Func<int, Task> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(import);
        ArgumentNullException.ThrowIfNull(progress);
        var workspaceId = import.WorkspaceId ?? throw new ImportFileException("import_not_ready");

        // The rights of the person who started it, at the time of writing.
        if (await organizations.FindMemberAsync(import.OrganizationId, import.UserId, cancellationToken).ConfigureAwait(false) is not { IsActive: true, Role: OrganizationRole.Owner }
            || await organizations.FindWorkspaceAsync(import.OrganizationId, workspaceId, cancellationToken).ConfigureAwait(false) is null
            || await organizations.FindWorkspaceMemberAsync(workspaceId, import.UserId, cancellationToken).ConfigureAwait(false) is not { IsActive: true })
        {
            throw new ImportFileException("import_not_allowed");
        }

        var file = await OpenAsync(import, cancellationToken).ConfigureAwait(false);
        await using var _ = file.ConfigureAwait(false);
        using var export = await SlackExport.OpenAsync(file, cancellationToken).ConfigureAwait(false);
        var members = await MatchAsync(import.OrganizationId, export, cancellationToken).ConfigureAwait(false);
        var people = await store.ListPeopleAsync(import.OrganizationId, cancellationToken).ConfigureAwait(false);
        var selection = WorkspaceImportService.ReadSelection(import).ToHashSet(StringComparer.Ordinal);
        var done = 0;
        foreach (var channel in export.Channels.Where(c => selection.Contains(c.Id)))
        {
            var known = await store.FindChannelAsync(import.OrganizationId, Key(channel.Id), cancellationToken).ConfigureAwait(false)
                ?? await CreateChannelAsync(import, workspaceId, channel, cancellationToken).ConfigureAwait(false);
            done += known.Messages;
            if (known.Completed)
            {
                continue;
            }

            if (known.ImportId != import.Id)
            {
                known.ContinueBy(import.Id);
                await SaveAsync(cancellationToken).ConfigureAwait(false);
            }

            var position = known.Position;
            var batch = new List<SlackMessage>(BatchSize);
            await foreach (var record in export.ReadChannelAsync(channel, cancellationToken).ConfigureAwait(false))
            {
                if (record.Message is not { } message || message.Position <= position)
                {
                    continue;
                }

                batch.Add(message);
                if (batch.Count == BatchSize)
                {
                    done += await WriteAsync(import, channel, batch, members, people, cancellationToken).ConfigureAwait(false);
                    batch.Clear();
                    await progress(done).ConfigureAwait(false);
                }
            }

            if (batch.Count > 0)
            {
                done += await WriteAsync(import, channel, batch, members, people, cancellationToken).ConfigureAwait(false);
            }

            await OpenChannelAsync(import, workspaceId, channel, members, cancellationToken).ConfigureAwait(false);
            await progress(done).ConfigureAwait(false);
        }

        await audit.RecordAsync(AuditActions.ImportCompleted, import.UserId, "organization", import.OrganizationId.ToString(), new Dictionary<string, object?>
        {
            ["source"] = WorkspaceImport.Slack,
            ["channels"] = selection.Count,
            ["messages"] = done,
        }, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Copies an upload to a temporary file that goes when it is closed, enforcing the limit while reading.</summary>
    internal static async Task<FileStream> BufferAsync(Stream content, long maxSize, CancellationToken cancellationToken)
    {
        var file = new FileStream(Path.Combine(Path.GetTempPath(), "chatx-import-" + Guid.NewGuid().ToString("N")), FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        try
        {
            var chunk = new byte[81920];
            int read;
            while ((read = await content.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (file.Length + read > maxSize)
                {
                    throw new PayloadTooLargeException("import_too_large");
                }

                await file.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            await file.FlushAsync(cancellationToken).ConfigureAwait(false);
            file.Position = 0;
            return file;
        }
        catch
        {
            await file.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task<FileStream> OpenAsync(WorkspaceImport import, CancellationToken cancellationToken)
    {
        var stored = import.StorageKey is { } key
            ? await storage.Resolve(import.StorageProvider).OpenReadAsync(key, cancellationToken).ConfigureAwait(false)
            : null;
        if (stored is null)
        {
            throw new ImportFileException("import_file_missing");
        }

        await using var _ = stored.ConfigureAwait(false);
        return await BufferAsync(stored, long.MaxValue, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Slack user ids of people who are active members here, by confirmed email address.</summary>
    private async Task<Dictionary<string, Guid>> MatchAsync(Guid organizationId, SlackExport export, CancellationToken cancellationToken)
    {
        var emails = export.People.Values.Where(p => p.Email is not null).Select(p => (p.Id, Email: p.Email!.Trim().Normalize().ToUpperInvariant())).ToList();
        var members = await store.MatchMembersAsync(organizationId, emails.Select(e => e.Email).Distinct().ToList(), cancellationToken).ConfigureAwait(false);
        return emails.Where(e => members.ContainsKey(e.Email)).ToDictionary(e => e.Id, e => members[e.Email], StringComparer.Ordinal);
    }

    /// <summary>A private channel without anyone in it: it opens when it is complete.</summary>
    private async Task<ImportedChannel> CreateChannelAsync(WorkspaceImport import, Guid workspaceId, SlackChannel source, CancellationToken cancellationToken)
    {
        var report = WorkspaceImportService.ReadReport(import)?.Channels.FirstOrDefault(c => c.Id == source.Id);
        var now = time.GetUtcNow();
        var created = new[] { source.CreatedAtUtc, report?.From, now }.OfType<DateTimeOffset>().Min();
        for (var attempt = 1; ; attempt++)
        {
            var name = await FreeNameAsync(workspaceId, source.Name, cancellationToken).ConfigureAwait(false);
            var channel = Conversation.CreateChannel(Guid.CreateVersion7(now), import.OrganizationId, workspaceId, name, ChannelVisibility.Private, import.UserId, created);
            channel.Describe(source.Description is { Length: > Conversation.DescriptionMaxLength } longText ? longText[..Conversation.DescriptionMaxLength] : source.Description);
            var known = ImportedChannel.Begin(Guid.CreateVersion7(now), import.OrganizationId, Key(source.Id), channel.Id, import.Id);
            conversations.Add(channel);
            store.Add(known);
            if (await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
            {
                return known;
            }

            if (attempt == 5)
            {
                throw new ConflictException("conflict");
            }
        }
    }

    private async Task<string> FreeNameAsync(Guid workspaceId, string wanted, CancellationToken cancellationToken)
    {
        var name = new string(wanted.Where(c => !char.IsControl(c)).ToArray()).Trim();
        name = name.Length == 0 ? "imported" : name.Length > Conversation.ChannelNameMaxLength ? name[..Conversation.ChannelNameMaxLength].Trim() : name;
        for (var number = 1; ; number++)
        {
            var suffix = number == 1 ? string.Empty : "-" + number.ToString(CultureInfo.InvariantCulture);
            var candidate = name[..Math.Min(name.Length, Conversation.ChannelNameMaxLength - suffix.Length)] + suffix;
            if (!await store.ChannelNameExistsAsync(Conversation.ChannelKeyFor(workspaceId, candidate), cancellationToken).ConfigureAwait(false))
            {
                return candidate;
            }
        }
    }

    /// <summary>Writes one batch and the position it reached, together.</summary>
    private async Task<int> WriteAsync(
        WorkspaceImport import, SlackChannel source, List<SlackMessage> batch, Dictionary<string, Guid> members, Dictionary<string, Guid> people, CancellationToken cancellationToken)
    {
        foreach (var author in batch.Where(m => !members.ContainsKey(m.AuthorKey) && !people.ContainsKey(Key(m.AuthorKey))).DistinctBy(m => m.AuthorKey))
        {
            // Saved together: the account and the row that finds it again.
            var id = Guid.CreateVersion7(time.GetUtcNow());
            store.Add(ImportedPerson.Create(id, import.OrganizationId, Key(author.AuthorKey)));
            await standIns.CreateAsync(id, author.AuthorName, "en", cancellationToken).ConfigureAwait(false);
            people[Key(author.AuthorKey)] = id;
        }

        store.Clear();
        var known = await store.FindChannelAsync(import.OrganizationId, Key(source.Id), cancellationToken).ConfigureAwait(false) ?? throw new ConflictException("conflict");
        var channel = await conversations.FindAsync(known.ConversationId, cancellationToken).ConfigureAwait(false) ?? throw new ConflictException("conflict");
        var roots = await store.FindMessagesAsync(channel.Id, batch.Select(m => m.ThreadPosition).OfType<long>().Distinct().Select(ClientId).ToList(), cancellationToken)
            .ConfigureAwait(false);
        foreach (var message in batch)
        {
            var at = SlackExport.At(message.Position);
            var author = members.TryGetValue(message.AuthorKey, out var member) ? member : people[Key(message.AuthorKey)];
            var clientId = ClientId(message.Position);
            foreach (var (text, part) in Parts(message.Text))
            {
                var entry = ConversationEvent.Post(Guid.CreateVersion7(at), channel, author, part == 0 ? clientId : $"{clientId}:{part}", text, null,
                    SlackExport.MaxMessageLength, at);
                entry.MarkImported(WorkspaceImport.Slack, message.EditedPosition is { } edited && edited > message.Position ? SlackExport.At(edited) : null);

                // A reply whose first message was left out stays, as an ordinary message.
                if (message.ThreadPosition is { } thread && roots.GetValueOrDefault(ClientId(thread)) is { IsDeleted: false, IsThreadReply: false } root)
                {
                    entry.PlaceInThread(root, message.Broadcast);
                }

                conversations.Add(entry);
                if (part == 0)
                {
                    roots[clientId] = entry;
                }
            }
        }

        known.Advance(batch[^1].Position, batch.Count);
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        store.Clear();
        return batch.Count;
    }

    /// <summary>The channel is complete: its real visibility, its people, and the entry that says where it came from.</summary>
    private async Task OpenChannelAsync(WorkspaceImport import, Guid workspaceId, SlackChannel source, Dictionary<string, Guid> members, CancellationToken cancellationToken)
    {
        store.Clear();
        var known = await store.FindChannelAsync(import.OrganizationId, Key(source.Id), cancellationToken).ConfigureAwait(false) ?? throw new ConflictException("conflict");
        var channel = await conversations.FindAsync(known.ConversationId, cancellationToken).ConfigureAwait(false) ?? throw new ConflictException("conflict");
        var now = time.GetUtcNow();
        conversations.Add(ConversationEvent.Record(Guid.CreateVersion7(now), channel, ConversationEventKind.Imported, import.UserId, null, WorkspaceImport.Slack, now));
        channel.SetVisibility(source.Private ? ChannelVisibility.Private : ChannelVisibility.Public);
        if (source.Archived)
        {
            channel.Archive(now);
        }

        var inWorkspace = (await organizations.ListActiveWorkspaceMembersAsync(workspaceId, cancellationToken).ConfigureAwait(false)).Select(m => m.UserId).ToHashSet();
        var joining = source.Members.Select(m => members.GetValueOrDefault(m)).Where(inWorkspace.Contains).Append(import.UserId).Distinct().ToList();
        foreach (var person in joining)
        {
            // They were in the channel, so they see all of it. It is old: nothing is unread.
            var participant = ConversationParticipant.Join(Guid.CreateVersion7(now), channel.Id, person,
                person == import.UserId ? ParticipantRole.Administrator : ParticipantRole.Member, 1, now);
            participant.MarkRead(channel.LastSequence, channel.LastSequence);
            conversations.Add(participant);
        }

        known.Complete();
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await publisher.PublishToUsersAsync(joining, new ConversationUpdated(channel.Id, "created", channel.LastSequence), cancellationToken).ConfigureAwait(false);
        store.Clear();
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (!await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("conflict");
        }
    }

    private static string ClientId(long position) => string.Create(CultureInfo.InvariantCulture, $"{WorkspaceImport.Slack}:{position}");

    private static IEnumerable<(string Text, int Part)> Parts(string text)
    {
        var part = 0;
        while (text.Length > SlackExport.MaxMessageLength)
        {
            // At a line end or a space if there is one near, never inside a surrogate pair.
            var cut = text.LastIndexOfAny(['\n', ' '], SlackExport.MaxMessageLength - 1, 2000);
            cut = cut > 0 ? cut : char.IsHighSurrogate(text[SlackExport.MaxMessageLength - 1]) ? SlackExport.MaxMessageLength - 1 : SlackExport.MaxMessageLength;
            if (text[..cut].Trim().Length > 0)
            {
                yield return (text[..cut], part++);
            }

            text = text[cut..].TrimStart();
        }

        if (text.Length > 0)
        {
            yield return (text, part);
        }
    }
}
