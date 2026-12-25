using System.Globalization;
using System.Text.Json;
using Audorix.KnockTwice.Application.Administration;
using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Organizations;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Domain.Organizations;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Application.Importing;

/// <summary>Import policy, bound from the <c>Imports</c> section.</summary>
public sealed class ImportSettings
{
    public const string SectionName = "Imports";

    /// <summary>An unfinished import and its file are erased after this time; the file of a finished one at once.</summary>
    public static readonly TimeSpan FileLifetime = TimeSpan.FromDays(7);

    /// <summary>Largest export file; 0 turns importing off.</summary>
    public long MaxFileBytes { get; set; } = 1024L * 1024 * 1024;

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(3);

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (MaxFileBytes is < 0 or > 10L * 1024 * 1024 * 1024)
        {
            errors.Add("Imports:MaxFileBytes must be between 0 and 10 GB.");
        }

        if (PollInterval < TimeSpan.FromMilliseconds(50) || PollInterval > TimeSpan.FromHours(1))
        {
            errors.Add("Imports:PollInterval must be between 50 milliseconds and 1 hour.");
        }

        return errors;
    }
}

/// <summary>What the dry run found.</summary>
/// <param name="People">Different authors of the messages.</param>
/// <param name="Unmatched">Names of authors who are not members here (the first ones).</param>
/// <param name="DirectConversations">Direct and group messages in the file, which are never imported.</param>
/// <param name="Skipped">Records left out (the first ones; the counts per channel are complete).</param>
public sealed record ImportReport(
    int People, int MatchedPeople, IReadOnlyList<string> Unmatched, int DirectConversations, IReadOnlyList<ImportReportChannel> Channels,
    IReadOnlyList<ImportReportSkip> Skipped);

public sealed record ImportReportChannel(
    string Id, string Name, bool Private, bool Archived, int Messages, DateTimeOffset? From, DateTimeOffset? To, int Reactions, IReadOnlyDictionary<string, int> Skipped);

public sealed record ImportReportSkip(string Channel, DateTimeOffset? At, string Reason, string? Detail);

public interface IWorkspaceImportStore
{
    void Add(WorkspaceImport import);

    void Add(ImportedChannel channel);

    void Add(ImportedPerson person);

    /// <summary>Tracked.</summary>
    Task<WorkspaceImport?> FindAsync(Guid importId, CancellationToken cancellationToken);

    Task<IReadOnlyList<WorkspaceImport>> ListAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Whether the organization, or this person in any organization, has an import that is not completed.</summary>
    Task<bool> HasUnfinishedAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken);

    Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Forgets what was loaded and saved, so that a long import does not fill the memory.</summary>
    void Clear();

    Task<WorkspaceImport?> ClaimAsync(long nowTicks, long leaseUntilTicks, Guid leaseToken, CancellationToken cancellationToken);

    /// <summary>False when the import was deleted or another worker took it.</summary>
    Task<bool> RenewAsync(Guid importId, Guid leaseToken, long leaseUntilTicks, CancellationToken cancellationToken);

    Task<bool> SaveReportAsync(Guid importId, Guid leaseToken, string report, CancellationToken cancellationToken);

    Task SaveProgressAsync(Guid importId, Guid leaseToken, int doneMessages, CancellationToken cancellationToken);

    Task<bool> CompleteAsync(Guid importId, Guid leaseToken, long nowTicks, CancellationToken cancellationToken);

    /// <summary>After an error: tries again at <paramref name="retryTicks"/>, or stops with <paramref name="errorCode"/> when it is null.</summary>
    Task ReleaseAsync(Guid importId, Guid leaseToken, long? retryTicks, string? errorCode, CancellationToken cancellationToken);

    /// <summary>Finished imports whose file is still there, and unfinished ones uploaded before <paramref name="uploadedBeforeTicks"/>.</summary>
    Task<IReadOnlyList<WorkspaceImport>> ListPurgeableAsync(long uploadedBeforeTicks, int limit, CancellationToken cancellationToken);

    Task ForgetFileAsync(Guid importId, CancellationToken cancellationToken);

    /// <summary>Removes the import and the channels it did not finish. Finished channels stay.</summary>
    Task RemoveAsync(Guid importId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ImportedChannel>> ListChannelsAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Tracked.</summary>
    Task<ImportedChannel?> FindChannelAsync(Guid organizationId, string sourceKey, CancellationToken cancellationToken);

    /// <summary>Stand-ins of the organization by source key.</summary>
    Task<Dictionary<string, Guid>> ListPeopleAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Active members of the organization with one of these confirmed email addresses (upper case).</summary>
    Task<Dictionary<string, Guid>> MatchMembersAsync(Guid organizationId, IReadOnlyCollection<string> normalizedEmails, CancellationToken cancellationToken);

    /// <summary>Messages of the conversation by client message id. Tracked.</summary>
    Task<Dictionary<string, ConversationEvent>> FindMessagesAsync(Guid conversationId, IReadOnlyCollection<string> clientMessageIds, CancellationToken cancellationToken);

    Task<bool> ChannelNameExistsAsync(string channelKey, CancellationToken cancellationToken);
}

public sealed record ImportView(WorkspaceImport Import, ImportReport? Report, IReadOnlyList<string> Selection, IReadOnlyList<ImportedChannel> Channels);

/// <summary>
/// What organization owners do with imports (Phase 80, ADR-044): upload the file, read the report,
/// choose channels, start, try again, delete. <see cref="WorkspaceImporter"/> does the work.
/// </summary>
public sealed class WorkspaceImportService(
    IWorkspaceImportStore store,
    IOrganizationStore organizations,
    IAttachmentStorageProviderRegistry storage,
    IStorageMigrationGate migrationGate,
    AuditService audit,
    IOptionsSnapshot<ImportSettings> settings,
    TimeProvider time)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string NotFound = "import_not_found";

    public async Task<IReadOnlyList<ImportView>> ListAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var channels = await store.ListChannelsAsync(organizationId, cancellationToken).ConfigureAwait(false);
        return (await store.ListAsync(organizationId, cancellationToken).ConfigureAwait(false)).Select(i => View(i, channels)).ToList();
    }

    public async Task<ImportView> GetAsync(Guid userId, Guid organizationId, Guid importId, CancellationToken cancellationToken)
    {
        var import = await RequireAsync(userId, organizationId, importId, cancellationToken).ConfigureAwait(false);
        return View(import, await store.ListChannelsAsync(organizationId, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Checked before reading the upload, so that others cannot fill the disk.</summary>
    public async Task RequireUploadAllowedAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        if (settings.Value.MaxFileBytes == 0)
        {
            throw new FeatureDisabledException("imports_disabled");
        }

        if ((await store.ListAsync(organizationId, cancellationToken).ConfigureAwait(false)).Any(i => i.IsRunning))
        {
            throw new ConflictException("import_in_progress");
        }

        // One stored file at a time, so that uploads cannot fill the disk.
        if (await store.HasUnfinishedAsync(organizationId, userId, cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("import_unfinished");
        }

        if (await migrationGate.IsClosedAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("storage_migration_cutover_in_progress");
        }
    }

    public async Task<ImportView> UploadAsync(Guid userId, Guid organizationId, string fileName, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        await RequireUploadAllowedAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var file = await WorkspaceImporter.BufferAsync(content, settings.Value.MaxFileBytes, cancellationToken).ConfigureAwait(false);
        await using var _ = file.ConfigureAwait(false);
        try
        {
            // Not an export at all: say so now instead of after the queue.
            (await SlackExport.OpenAsync(file, cancellationToken).ConfigureAwait(false)).Dispose();
        }
        catch (ImportFileException ex)
        {
            throw new RequestValidationException("file", ex.Code);
        }

        file.Position = 0;
        var now = time.GetUtcNow();
        var name = Path.GetFileName(fileName.Replace('\\', '/'));
        var import = WorkspaceImport.Upload(Guid.CreateVersion7(now), organizationId, userId, name.Length == 0 ? "export.zip" : name,
            string.Create(CultureInfo.InvariantCulture, $"imports/{now:yyyy}/{now:MM}/{Guid.NewGuid():N}"), storage.DefaultProvider, file.Length, now);
        var target = storage.Resolve(import.StorageProvider);
        await target.PutAsync(import.StorageKey!, file, file.Length, "application/zip", cancellationToken).ConfigureAwait(false);
        store.Add(import);
        if (!await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            await target.DeleteAsync(import.StorageKey!, CancellationToken.None).ConfigureAwait(false);
            throw new ConflictException("conflict");
        }

        return View(import, []);
    }

    public async Task<ImportView> StartAsync(
        Guid userId, Guid organizationId, Guid importId, Guid workspaceId, IReadOnlyCollection<string>? channelIds, CancellationToken cancellationToken)
    {
        var import = await RequireAsync(userId, organizationId, importId, cancellationToken).ConfigureAwait(false);
        if (await organizations.FindWorkspaceAsync(organizationId, workspaceId, cancellationToken).ConfigureAwait(false) is null)
        {
            throw new ResourceNotFoundException("workspace_not_found");
        }

        if (await organizations.FindWorkspaceMemberAsync(workspaceId, userId, cancellationToken).ConfigureAwait(false) is not { IsActive: true })
        {
            throw new ForbiddenException("not_workspace_member");
        }

        if ((await store.ListAsync(organizationId, cancellationToken).ConfigureAwait(false)).Any(i => i.IsRunning && i.Id != importId))
        {
            throw new ConflictException("import_in_progress");
        }

        var channels = await store.ListChannelsAsync(organizationId, cancellationToken).ConfigureAwait(false);
        var done = channels.Where(c => c.Completed).Select(c => c.SourceKey).ToHashSet(StringComparer.Ordinal);
        var wanted = (channelIds ?? []).ToHashSet(StringComparer.Ordinal);
        var chosen = (ReadReport(import)?.Channels ?? []).Where(c => wanted.Contains(c.Id) && !done.Contains(WorkspaceImporter.Key(c.Id))).ToList();
        if (chosen.Count == 0 || chosen.Count != wanted.Count)
        {
            throw new RequestValidationException("channelIds", "import_channels_invalid");
        }

        import.Start(userId, workspaceId, JsonSerializer.Serialize(chosen.Select(c => c.Id), Json), chosen.Sum(c => c.Messages), time.GetUtcNow());
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.ImportStarted, userId, import, new() { ["channels"] = chosen.Count, ["messages"] = import.TotalMessages }, cancellationToken).ConfigureAwait(false);
        return View(import, channels);
    }

    public async Task<ImportView> RetryAsync(Guid userId, Guid organizationId, Guid importId, CancellationToken cancellationToken)
    {
        var import = await RequireAsync(userId, organizationId, importId, cancellationToken).ConfigureAwait(false);
        if ((await store.ListAsync(organizationId, cancellationToken).ConfigureAwait(false)).Any(i => i.IsRunning && i.Id != importId))
        {
            throw new ConflictException("import_in_progress");
        }

        import.Retry(time.GetUtcNow());
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        return View(import, await store.ListChannelsAsync(organizationId, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Stops and removes an import in any state. Channels it finished stay; an unfinished one goes.</summary>
    public async Task DeleteAsync(Guid userId, Guid organizationId, Guid importId, CancellationToken cancellationToken)
    {
        var import = await RequireAsync(userId, organizationId, importId, cancellationToken).ConfigureAwait(false);
        await EraseAsync(import, cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.ImportDeleted, userId, import, new() { ["status"] = import.Status.ToString() }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Erases files that are no longer needed, and unfinished imports whose time is over.</summary>
    public async Task<int> PurgeAsync(int limit, CancellationToken cancellationToken)
    {
        var erased = 0;
        var cutoff = (time.GetUtcNow() - ImportSettings.FileLifetime).UtcTicks;
        foreach (var import in await store.ListPurgeableAsync(cutoff, limit, cancellationToken).ConfigureAwait(false))
        {
            try
            {
                if (import.Status == WorkspaceImportStatus.Completed)
                {
                    await EraseFileAsync(import, cancellationToken).ConfigureAwait(false);
                    await store.ForgetFileAsync(import.Id, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await EraseAsync(import, cancellationToken).ConfigureAwait(false);
                }

                erased++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Storage away: the next run tries again.
            }
        }

        return erased;
    }

    internal static ImportReport? ReadReport(WorkspaceImport import) =>
        import.Report is { } report ? JsonSerializer.Deserialize<ImportReport>(report, Json) : null;

    internal static IReadOnlyList<string> ReadSelection(WorkspaceImport import) =>
        import.Selection is { } selection ? JsonSerializer.Deserialize<List<string>>(selection, Json) ?? [] : [];

    private async Task EraseAsync(WorkspaceImport import, CancellationToken cancellationToken)
    {
        await EraseFileAsync(import, cancellationToken).ConfigureAwait(false);
        await store.RemoveAsync(import.Id, cancellationToken).ConfigureAwait(false);
    }

    private async Task EraseFileAsync(WorkspaceImport import, CancellationToken cancellationToken)
    {
        if (import.StorageKey is { } key)
        {
            await storage.Resolve(import.StorageProvider).DeleteAsync(key, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (!await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("conflict");
        }
    }

    private Task RecordAsync(string action, Guid userId, WorkspaceImport import, Dictionary<string, object?> details, CancellationToken cancellationToken)
    {
        details["source"] = WorkspaceImport.Slack;
        return audit.RecordAsync(action, userId, "organization", import.OrganizationId.ToString(), details, cancellationToken: cancellationToken);
    }

    private static ImportView View(WorkspaceImport import, IReadOnlyList<ImportedChannel> channels) => new(import, ReadReport(import), ReadSelection(import), channels);

    private async Task<WorkspaceImport> RequireAsync(Guid userId, Guid organizationId, Guid importId, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        return await store.FindAsync(importId, cancellationToken).ConfigureAwait(false) is { } import && import.OrganizationId == organizationId
            ? import
            : throw new ResourceNotFoundException(NotFound);
    }

    private async Task RequireOwnerAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var membership = await organizations.FindMemberAsync(organizationId, userId, cancellationToken).ConfigureAwait(false);
        if (membership is not { IsActive: true })
        {
            throw new ResourceNotFoundException("organization_not_found");
        }

        if (membership.Role != OrganizationRole.Owner)
        {
            throw new ForbiddenException();
        }
    }
}
