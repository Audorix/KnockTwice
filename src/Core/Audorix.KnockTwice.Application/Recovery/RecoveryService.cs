using System.Text.Json;
using Audorix.KnockTwice.Application.Abstractions;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Email;
using Audorix.KnockTwice.Application.Identity;
using Audorix.KnockTwice.Application.Installations;
using Audorix.KnockTwice.Domain.Recovery;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Application.Recovery;

public enum BackupState
{
    /// <summary>Nothing was ever reported.</summary>
    Unknown = 1,
    Good = 2,

    /// <summary>The last good one is older than allowed.</summary>
    Overdue = 3,

    /// <summary>The last one failed.</summary>
    Failed = 4,
}

public sealed record BackupStatus(BackupState State, RecoveryReport? Last, RecoveryReport? LastGood);

public sealed record RecoveryStatus(BackupStatus Database, BackupStatus Files, RecoveryReport? LastRestoreCheck, IReadOnlyList<RecoveryReport> Recent);

/// <summary>
/// Backup status and restore checks (Phase 87, ADR-051). The operator's own tools make backups and report
/// how it went; administrators see it and are warned once when backups fail or stop coming.
/// </summary>
public sealed class RecoveryService(
    IRecoveryStore store,
    InstallationService installations,
    AccountEmailComposer composer,
    IEmailSender emails,
    IOptions<PublicUrlSettings> urls,
    IOptions<BackupSettings> settings,
    TimeProvider time)
{
    private static readonly TimeSpan HistoryRetention = TimeSpan.FromDays(400);

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public async Task ReportBackupAsync(bool succeeded, bool database, bool files, string? note, CancellationToken cancellationToken)
    {
        if (database)
        {
            await AddAsync(RecoveryReportKind.DatabaseBackup, succeeded, note, null, cancellationToken).ConfigureAwait(false);
        }

        if (files)
        {
            await AddAsync(RecoveryReportKind.FilesBackup, succeeded, note, null, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Records what <c>verify-restore</c> wrote for a copy of this installation. Returns null when it is not such a result.</summary>
    public async Task<RestoreResult?> ReportRestoreAsync(string json, CancellationToken cancellationToken)
    {
        RestoreResult? result;
        try
        {
            result = JsonSerializer.Deserialize<RestoreResult>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }

        if (result is not { Format: RestoreResult.CurrentFormat, Problems: not null }
            || result.InstallationId != (await installations.FindAsync(cancellationToken).ConfigureAwait(false))?.Id)
        {
            return null;
        }

        await AddAsync(RecoveryReportKind.RestoreCheck, result.Succeeded, null, JsonSerializer.Serialize(result, Json), cancellationToken).ConfigureAwait(false);
        return result;
    }

    public async Task<RecoveryStatus> GetAsync(CancellationToken cancellationToken) => new(
        await StatusAsync(RecoveryReportKind.DatabaseBackup, cancellationToken).ConfigureAwait(false),
        await StatusAsync(RecoveryReportKind.FilesBackup, cancellationToken).ConfigureAwait(false),
        await store.FindLastAsync(RecoveryReportKind.RestoreCheck, succeededOnly: false, cancellationToken).ConfigureAwait(false),
        await store.ListAsync(20, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Sends one email to each installation administrator when backups have failed or stopped, and none
    /// again until a good one came. Returns what was warned about, and how many emails were sent.
    /// </summary>
    public async Task<IReadOnlyList<(RecoveryReportKind Kind, BackupState State, int Sent)>> WarnAsync(CancellationToken cancellationToken)
    {
        var warnings = new List<(RecoveryReportKind, BackupState, int)>();
        foreach (var kind in new[] { RecoveryReportKind.DatabaseBackup, RecoveryReportKind.FilesBackup })
        {
            var status = await StatusAsync(kind, cancellationToken).ConfigureAwait(false);
            if (status.State is not (BackupState.Overdue or BackupState.Failed))
            {
                continue;
            }

            var anchor = status.LastGood ?? await store.FindFirstAsync(kind, cancellationToken).ConfigureAwait(false);
            if (anchor is null || !await store.ClaimWarningAsync(anchor.Id, time.GetUtcNow().UtcTicks, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            var administrators = await store.ListAdministratorsAsync(cancellationToken).ConfigureAwait(false);
            var sent = 0;
            foreach (var administrator in administrators)
            {
                try
                {
                    await emails.SendAsync(composer.BackupWarning(administrator.Email, administrator.DisplayName, administrator.Language, kind, status.State,
                        status.LastGood is { } good ? new DateTimeOffset(good.ReportedAtTicks, TimeSpan.Zero) : null, new Uri(urls.Value.BaseUri, "admin?tab=overview")), cancellationToken).ConfigureAwait(false);
                    sent++;
                }
                catch (EmailDeliveryException)
                {
                    // The others still get theirs.
                }
            }

            if (sent == 0 && administrators.Count > 0)
            {
                // Email does not work at the moment: tried again next time.
                await store.ReleaseWarningAsync(anchor.Id, cancellationToken).ConfigureAwait(false);
            }

            warnings.Add((kind, status.State, sent));
        }

        return warnings;
    }

    private async Task<BackupStatus> StatusAsync(RecoveryReportKind kind, CancellationToken cancellationToken)
    {
        var last = await store.FindLastAsync(kind, succeededOnly: false, cancellationToken).ConfigureAwait(false);
        var good = last is null or { Succeeded: true } ? last : await store.FindLastAsync(kind, succeededOnly: true, cancellationToken).ConfigureAwait(false);
        var state = last is null ? BackupState.Unknown
            : !last.Succeeded ? BackupState.Failed
            : time.GetUtcNow().UtcTicks - last.ReportedAtTicks > settings.Value.MaxAge.Ticks ? BackupState.Overdue
            : BackupState.Good;
        return new BackupStatus(state, last, good);
    }

    private async Task AddAsync(RecoveryReportKind kind, bool succeeded, string? note, string? details, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        store.Add(RecoveryReport.Create(Guid.CreateVersion7(now), kind, succeeded, now, note, details));
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (succeeded)
        {
            // Never before a good one, so the last good backup stays known.
            await store.DeleteBeforeAsync(kind, (now - HistoryRetention).UtcTicks, cancellationToken).ConfigureAwait(false);
        }
    }
}
