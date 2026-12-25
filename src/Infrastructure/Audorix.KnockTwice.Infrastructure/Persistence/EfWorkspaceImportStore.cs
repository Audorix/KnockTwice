using Audorix.KnockTwice.Application.Importing;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Domain.Organizations;
using Microsoft.EntityFrameworkCore;

namespace Audorix.KnockTwice.Infrastructure.Persistence;

/// <summary>Imports (Phase 80). The worker's steps are conditional updates with its lease token, as for exports.</summary>
internal sealed class EfWorkspaceImportStore(ChatXDbContext db) : IWorkspaceImportStore
{
    public void Add(WorkspaceImport import) => db.WorkspaceImports.Add(import);

    public void Add(ImportedChannel channel) => db.ImportedChannels.Add(channel);

    public void Add(ImportedPerson person) => db.ImportedPeople.Add(person);

    public Task<WorkspaceImport?> FindAsync(Guid importId, CancellationToken cancellationToken) =>
        db.WorkspaceImports.FirstOrDefaultAsync(i => i.Id == importId, cancellationToken);

    public async Task<IReadOnlyList<WorkspaceImport>> ListAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await db.WorkspaceImports.AsNoTracking().Where(i => i.OrganizationId == organizationId).OrderByDescending(i => i.CreatedTicks)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task<bool> HasUnfinishedAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken) =>
        db.WorkspaceImports.AnyAsync(i => (i.OrganizationId == organizationId || i.UserId == userId) && i.Status != WorkspaceImportStatus.Completed, cancellationToken);

    public Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken) => db.TrySaveChangesAsync(cancellationToken);

    public void Clear() => db.ChangeTracker.Clear();

    public async Task<WorkspaceImport?> ClaimAsync(long nowTicks, long leaseUntilTicks, Guid leaseToken, CancellationToken cancellationToken)
    {
        var due = db.WorkspaceImports.Where(i =>
            (i.Status == WorkspaceImportStatus.Checking || i.Status == WorkspaceImportStatus.Importing) && i.AvailableTicks <= nowTicks);
        var id = await due.OrderBy(i => i.AvailableTicks).Select(i => (Guid?)i.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (id is null || await due.Where(i => i.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(i => i.LeaseToken, leaseToken)
                .SetProperty(i => i.AvailableTicks, leaseUntilTicks)
                .SetProperty(i => i.Attempts, i => i.Attempts + 1), cancellationToken).ConfigureAwait(false) == 0)
        {
            return null;
        }

        return await db.WorkspaceImports.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> RenewAsync(Guid importId, Guid leaseToken, long leaseUntilTicks, CancellationToken cancellationToken) =>
        await Held(importId, leaseToken).ExecuteUpdateAsync(s => s.SetProperty(i => i.AvailableTicks, leaseUntilTicks), cancellationToken).ConfigureAwait(false) == 1;

    public async Task<bool> SaveReportAsync(Guid importId, Guid leaseToken, string report, CancellationToken cancellationToken) =>
        await Held(importId, leaseToken).ExecuteUpdateAsync(s => s
            .SetProperty(i => i.Report, report)
            .SetProperty(i => i.Status, WorkspaceImportStatus.Checked)
            .SetProperty(i => i.LeaseToken, (Guid?)null), cancellationToken).ConfigureAwait(false) == 1;

    public Task SaveProgressAsync(Guid importId, Guid leaseToken, int doneMessages, CancellationToken cancellationToken) =>
        // Progress means this try works: only tries without any progress count towards giving up.
        Held(importId, leaseToken).ExecuteUpdateAsync(s => s.SetProperty(i => i.DoneMessages, doneMessages).SetProperty(i => i.Attempts, 1), cancellationToken);

    public async Task<bool> CompleteAsync(Guid importId, Guid leaseToken, long nowTicks, CancellationToken cancellationToken) =>
        await Held(importId, leaseToken).ExecuteUpdateAsync(s => s
            .SetProperty(i => i.Status, WorkspaceImportStatus.Completed)
            .SetProperty(i => i.LeaseToken, (Guid?)null)
            .SetProperty(i => i.CompletedTicks, nowTicks), cancellationToken).ConfigureAwait(false) == 1;

    public Task ReleaseAsync(Guid importId, Guid leaseToken, long? retryTicks, string? errorCode, CancellationToken cancellationToken) =>
        retryTicks is { } at
            ? Held(importId, leaseToken).ExecuteUpdateAsync(s => s
                .SetProperty(i => i.LeaseToken, (Guid?)null).SetProperty(i => i.AvailableTicks, at), cancellationToken)
            : Held(importId, leaseToken).ExecuteUpdateAsync(s => s
                .SetProperty(i => i.LeaseToken, (Guid?)null)
                .SetProperty(i => i.Status, WorkspaceImportStatus.Failed)
                .SetProperty(i => i.ErrorCode, errorCode), cancellationToken);

    public async Task<IReadOnlyList<WorkspaceImport>> ListPurgeableAsync(long uploadedBeforeTicks, int limit, CancellationToken cancellationToken) =>
        await db.WorkspaceImports.AsNoTracking()
            .Where(i => i.StorageKey != null && (i.Status == WorkspaceImportStatus.Completed
                || (i.CreatedTicks <= uploadedBeforeTicks && (i.Status == WorkspaceImportStatus.Checked || i.Status == WorkspaceImportStatus.Failed))))
            .OrderBy(i => i.CreatedTicks).Take(limit).ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task ForgetFileAsync(Guid importId, CancellationToken cancellationToken) =>
        db.WorkspaceImports.Where(i => i.Id == importId).ExecuteUpdateAsync(s => s.SetProperty(i => i.StorageKey, (string?)null), cancellationToken);

    public async Task RemoveAsync(Guid importId, CancellationToken cancellationToken)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            // Taking the rows first makes a worker that is still writing fail instead of adding to them.
            var channels = await db.ImportedChannels.Where(c => c.ImportId == importId && !c.Completed).Select(c => c.ConversationId)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            await db.ImportedChannels.Where(c => channels.Contains(c.ConversationId)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            await db.WorkspaceImports.Where(i => i.Id == importId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            var entries = db.ConversationEvents.Where(e => channels.Contains(e.ConversationId));
            await EfMessageRetentionStore.QueueSearchRemovalsAsync(db, entries, cancellationToken).ConfigureAwait(false);
            await entries.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            await db.Conversations.Where(c => channels.Contains(c.Id)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);
        db.ChangeTracker.Clear();
    }

    public async Task<IReadOnlyList<ImportedChannel>> ListChannelsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await db.ImportedChannels.AsNoTracking().Where(c => c.OrganizationId == organizationId).ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task<ImportedChannel?> FindChannelAsync(Guid organizationId, string sourceKey, CancellationToken cancellationToken) =>
        db.ImportedChannels.FirstOrDefaultAsync(c => c.OrganizationId == organizationId && c.SourceKey == sourceKey, cancellationToken);

    public async Task<Dictionary<string, Guid>> ListPeopleAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await db.ImportedPeople.AsNoTracking().Where(p => p.OrganizationId == organizationId)
            .ToDictionaryAsync(p => p.SourceKey, p => p.UserId, StringComparer.Ordinal, cancellationToken).ConfigureAwait(false);

    public async Task<Dictionary<string, Guid>> MatchMembersAsync(Guid organizationId, IReadOnlyCollection<string> normalizedEmails, CancellationToken cancellationToken)
    {
        var matched = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var part in normalizedEmails.Chunk(500))
        {
            var rows = await (from u in db.Users.AsNoTracking()
                              join m in db.OrganizationMembers.AsNoTracking() on u.Id equals m.UserId
                              where m.OrganizationId == organizationId && m.Status == MembershipStatus.Active && u.EmailConfirmed && u.DeletedAtUtc == null
                                  && !u.IsVisitor && part.Contains(u.NormalizedEmail)
                              select new { u.NormalizedEmail, u.Id }).ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var row in rows)
            {
                matched[row.NormalizedEmail!] = row.Id;
            }
        }

        return matched;
    }

    public async Task<Dictionary<string, ConversationEvent>> FindMessagesAsync(Guid conversationId, IReadOnlyCollection<string> clientMessageIds, CancellationToken cancellationToken) =>
        clientMessageIds.Count == 0
            ? new Dictionary<string, ConversationEvent>(StringComparer.Ordinal)
            : await db.ConversationEvents.Where(e => e.ConversationId == conversationId && clientMessageIds.Contains(e.ClientMessageId))
                .ToDictionaryAsync(e => e.ClientMessageId!, StringComparer.Ordinal, cancellationToken).ConfigureAwait(false);

    public Task<bool> ChannelNameExistsAsync(string channelKey, CancellationToken cancellationToken) =>
        db.Conversations.AnyAsync(c => c.ChannelKey == channelKey, cancellationToken);

    private IQueryable<WorkspaceImport> Held(Guid importId, Guid leaseToken) => db.WorkspaceImports.Where(i => i.Id == importId && i.LeaseToken == leaseToken);
}
