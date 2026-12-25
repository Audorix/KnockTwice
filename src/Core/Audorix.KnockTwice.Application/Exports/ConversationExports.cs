using System.Globalization;
using Audorix.KnockTwice.Application.Administration;
using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Conversations;
using Audorix.KnockTwice.Domain.Conversations;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Application.Exports;

/// <summary>Export policy, bound from the <c>Exports</c> section.</summary>
public sealed class ExportSettings
{
    public const string SectionName = "Exports";

    /// <summary>A finished export can be downloaded for this many days, then it is erased.</summary>
    public int AvailableDays { get; set; } = 7;

    /// <summary>Total size of the attached files in one export; files beyond it are listed but left out.</summary>
    public long MaxFileBytes { get; set; } = 1024L * 1024 * 1024;

    /// <summary>How often the worker looks for requested exports.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(3);

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (AvailableDays is < 1 or > 90)
        {
            errors.Add("Exports:AvailableDays must be 1 to 90.");
        }

        if (MaxFileBytes is < 0 or > 4L * 1024 * 1024 * 1024)
        {
            errors.Add("Exports:MaxFileBytes must be between 0 and 4 GB.");
        }

        if (PollInterval < TimeSpan.FromMilliseconds(50) || PollInterval > TimeSpan.FromHours(1))
        {
            errors.Add("Exports:PollInterval must be between 50 milliseconds and 1 hour.");
        }

        return errors;
    }
}

/// <summary>What the worker reports for a finished export.</summary>
public sealed record ExportResult(long Size, int Messages, int Files, int SkippedFiles);

public interface IConversationExportStore
{
    void Add(ConversationExport request);

    Task<ConversationExport?> FindAsync(Guid exportId, CancellationToken cancellationToken);

    /// <summary>The person's exports that are not erased yet, newest first.</summary>
    Task<IReadOnlyList<ConversationExport>> ListForPersonAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Takes the next export that is due, for one worker; null when there is none.</summary>
    Task<ConversationExport?> ClaimAsync(string storageProvider, long nowTicks, long leaseUntilTicks, Guid leaseToken, CancellationToken cancellationToken);

    /// <summary>False when the export was deleted or another worker took it.</summary>
    Task<bool> RenewAsync(Guid exportId, Guid leaseToken, long leaseUntilTicks, CancellationToken cancellationToken);

    Task<bool> CompleteAsync(Guid exportId, Guid leaseToken, ExportResult result, long nowTicks, CancellationToken cancellationToken);

    /// <summary>After an error: tries again at <paramref name="retryTicks"/>, or gives up when it is null.</summary>
    Task ReleaseAsync(Guid exportId, Guid leaseToken, long? retryTicks, CancellationToken cancellationToken);

    /// <summary>Exports whose time is over.</summary>
    Task<IReadOnlyList<ConversationExport>> ListExpiredAsync(long untilTicks, int limit, CancellationToken cancellationToken);

    Task RemoveAsync(Guid exportId, CancellationToken cancellationToken);

    /// <summary>
    /// The conversation's entries after a position, oldest first, with thread replies.
    /// <paramref name="toTicks"/> is not included.
    /// </summary>
    Task<IReadOnlyList<ConversationEvent>> ListEntriesAsync(
        Guid conversationId, long afterSequence, long upToSequence, long? fromTicks, long? toTicks, int limit, CancellationToken cancellationToken);
}

public sealed record ExportView(ConversationExport Export, DateTimeOffset ExpiresAtUtc);

public sealed record ExportListView(bool CanExport, ExportSettings Settings, IReadOnlyList<ExportView> Items);

public sealed record ExportDownload(string FileName, long Size, Stream Content);

/// <summary>Requesting, listing, downloading and erasing exports. <see cref="ConversationExportBuilder"/> builds them.</summary>
public sealed class ConversationExportService(
    IConversationExportStore store,
    ConversationService conversations,
    IAttachmentStorageProviderRegistry storage,
    AuditService audit,
    IOptionsSnapshot<ExportSettings> settings,
    TimeProvider time)
{
    private const string NotFound = "export_not_found";

    public async Task<ExportListView> ListAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken)
    {
        var allowed = await conversations.CanExportAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        var items = (await ListCurrentAsync(userId, cancellationToken).ConfigureAwait(false)).Where(e => e.ConversationId == conversationId).Select(View).ToList();
        return new ExportListView(allowed, settings.Value, items);
    }

    public async Task<ExportView> RequestAsync(
        Guid userId, Guid conversationId, DateTimeOffset? from, DateTimeOffset? to, bool includeFiles, string? timeZone, string? language,
        CancellationToken cancellationToken)
    {
        var zone = string.IsNullOrWhiteSpace(timeZone) ? "UTC" : timeZone.Trim();
        if (zone.Length > ConversationExport.TimeZoneMaxLength || !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _))
        {
            throw new RequestValidationException("timeZone", "time_zone_invalid");
        }

        var mine = await ListCurrentAsync(userId, cancellationToken).ConfigureAwait(false);
        if (mine.Any(e => e.ConversationId == conversationId && e.IsUnfinished))
        {
            throw new ConflictException("export_in_progress");
        }

        if (mine.Count >= ConversationExport.MaxPerPerson)
        {
            throw new ConflictException("too_many_exports");
        }

        ConversationExport export = null!;
        var conversation = await conversations.RecordExportAsync(userId, conversationId, upTo =>
        {
            var now = time.GetUtcNow();
            export = ConversationExport.Request(Guid.CreateVersion7(now), conversationId, userId, NewKey(now), upTo, from, to, includeFiles, zone,
                language?.Trim().StartsWith("es", StringComparison.OrdinalIgnoreCase) == true ? "es" : "en", now);
            store.Add(export);
        }, cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.ConversationExported, userId, "conversation", conversationId.ToString(), new Dictionary<string, object?>
        {
            ["type"] = conversation.Type.ToString(),
            ["from"] = from?.UtcDateTime.ToString("u", CultureInfo.InvariantCulture),
            ["to"] = to?.UtcDateTime.ToString("u", CultureInfo.InvariantCulture),
            ["files"] = includeFiles,
        }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return View(export);
    }

    /// <summary>Only for the person who asked for it, and only while they still have access to the conversation.</summary>
    public async Task<ExportDownload> OpenAsync(Guid userId, Guid conversationId, Guid exportId, CancellationToken cancellationToken)
    {
        await conversations.RequireAccessAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        var export = await RequireOwnAsync(userId, conversationId, exportId, cancellationToken).ConfigureAwait(false);
        if (export.Status != ConversationExportStatus.Ready)
        {
            throw new ConflictException("export_not_ready");
        }

        var stream = await storage.Resolve(export.StorageProvider).OpenReadAsync(export.StorageKey, cancellationToken).ConfigureAwait(false)
            ?? throw new ResourceNotFoundException(NotFound);
        return new ExportDownload(
            string.Create(CultureInfo.InvariantCulture, $"conversation-export-{export.RequestedAtUtc:yyyy-MM-dd-HHmm}.zip"), export.Size, stream);
    }

    /// <summary>Erases an export early, also while it is being built or after losing access to the conversation.</summary>
    public async Task DeleteAsync(Guid userId, Guid conversationId, Guid exportId, CancellationToken cancellationToken) =>
        await EraseAsync(await RequireOwnAsync(userId, conversationId, exportId, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

    /// <summary>Erases exports whose time is over; the content first, so a failure is tried again.</summary>
    public async Task<int> PurgeAsync(int limit, CancellationToken cancellationToken)
    {
        var erased = 0;
        foreach (var export in await store.ListExpiredAsync(Cutoff(), limit, cancellationToken).ConfigureAwait(false))
        {
            try
            {
                await EraseAsync(export, cancellationToken).ConfigureAwait(false);
                erased++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One provider being away, or no longer configured, must not keep the others' exports. The next run tries again.
            }
        }

        return erased;
    }

    private async Task EraseAsync(ConversationExport export, CancellationToken cancellationToken)
    {
        if (export.StorageProvider is { } provider)
        {
            await storage.Resolve(provider).DeleteAsync(export.StorageKey, cancellationToken).ConfigureAwait(false);
        }

        await store.RemoveAsync(export.Id, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ConversationExport> RequireOwnAsync(Guid userId, Guid conversationId, Guid exportId, CancellationToken cancellationToken) =>
        await store.FindAsync(exportId, cancellationToken).ConfigureAwait(false) is { } export
        && export.UserId == userId && export.ConversationId == conversationId && export.KeptFromTicks > Cutoff()
            ? export
            : throw new ResourceNotFoundException(NotFound);

    private async Task<List<ConversationExport>> ListCurrentAsync(Guid userId, CancellationToken cancellationToken)
    {
        var cutoff = Cutoff();
        return (await store.ListForPersonAsync(userId, cancellationToken).ConfigureAwait(false)).Where(e => e.KeptFromTicks > cutoff).ToList();
    }

    /// <summary>The current setting counts, so a shorter time also applies to exports that already exist.</summary>
    private long Cutoff() => time.GetUtcNow().AddDays(-settings.Value.AvailableDays).UtcTicks;

    private ExportView View(ConversationExport export) =>
        new(export, new DateTimeOffset(export.KeptFromTicks, TimeSpan.Zero).AddDays(settings.Value.AvailableDays));

    private static string NewKey(DateTimeOffset now) => string.Create(CultureInfo.InvariantCulture, $"exports/{now:yyyy}/{now:MM}/{Guid.NewGuid():N}");
}
