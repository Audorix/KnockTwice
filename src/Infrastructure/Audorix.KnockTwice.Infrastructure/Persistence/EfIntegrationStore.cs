using System.Text.Json;
using System.Text.Json.Serialization;
using Audorix.KnockTwice.Application.Integrations;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Domain.Integrations;
using Audorix.KnockTwice.Domain.Organizations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.KnockTwice.Infrastructure.Persistence;

/// <summary>Service accounts, webhooks and their deliveries (Phase 85).</summary>
internal sealed class EfIntegrationStore(ChatXDbContext db, TimeProvider time) : IIntegrationStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public async Task<IReadOnlyList<ServiceAccount>> ListAccountsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await db.ServiceAccounts.Where(a => a.OrganizationId == organizationId).OrderBy(a => a.CreatedAtTicks).ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task<ServiceAccount?> FindAccountByKeyAsync(string keyHash, CancellationToken cancellationToken) =>
        db.ServiceAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.KeyHash == keyHash, cancellationToken);

    public Task TouchAccountAsync(Guid accountId, long nowTicks, long ifBeforeTicks, CancellationToken cancellationToken) =>
        db.ServiceAccounts.Where(a => a.Id == accountId && (a.LastUsedAtTicks == null || a.LastUsedAtTicks < ifBeforeTicks))
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.LastUsedAtTicks, nowTicks), cancellationToken);

    public void Add(ServiceAccount account) => db.ServiceAccounts.Add(account);

    public void Remove(ServiceAccount account) => db.ServiceAccounts.Remove(account);

    public async Task<IReadOnlyList<Webhook>> ListWebhooksAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await db.Webhooks.Where(w => w.OrganizationId == organizationId).OrderBy(w => w.CreatedAtTicks).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyDictionary<Guid, WebhookCounts>> CountDeliveriesAsync(IReadOnlyCollection<Guid> webhookIds, CancellationToken cancellationToken)
    {
        var rows = await db.WebhookDeliveries.AsNoTracking().Where(d => webhookIds.Contains(d.WebhookId)).GroupBy(d => new { d.WebhookId, d.State })
            .Select(g => new { g.Key.WebhookId, g.Key.State, Count = g.Count(), Last = g.Max(d => d.LastAttemptTicks) }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.GroupBy(r => r.WebhookId).ToDictionary(g => g.Key, g => new WebhookCounts(
            g.Where(r => r.State == WebhookDeliveryState.Pending).Sum(r => r.Count), g.Where(r => r.State == WebhookDeliveryState.Failed).Sum(r => r.Count),
            g.FirstOrDefault(r => r.State == WebhookDeliveryState.Delivered)?.Last));
    }

    public void Add(Webhook webhook) => db.Webhooks.Add(webhook);

    public void Add(WebhookDelivery delivery) => db.WebhookDeliveries.Add(delivery);

    public void Remove(Webhook webhook) => db.Webhooks.Remove(webhook);

    public Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken) => db.TrySaveChangesAsync(cancellationToken);

    public async Task<DeliveryPage> ListDeliveriesAsync(Guid webhookId, WebhookDeliveryState? state, int skip, int take, CancellationToken cancellationToken)
    {
        var all = db.WebhookDeliveries.AsNoTracking().Where(d => d.WebhookId == webhookId && (state == null || d.State == state));
        return new DeliveryPage(
            await all.OrderByDescending(d => d.CreatedAtTicks).ThenByDescending(d => d.Id).Skip(skip).Take(take).ToListAsync(cancellationToken).ConfigureAwait(false),
            await all.CountAsync(cancellationToken).ConfigureAwait(false));
    }

    public async Task<int> ReplayAsync(Guid webhookId, Guid? deliveryId, long nowTicks, long giveUpAtTicks, CancellationToken cancellationToken)
    {
        var count = await db.WebhookDeliveries.Where(d => d.WebhookId == webhookId && (deliveryId == null ? d.State == WebhookDeliveryState.Failed : d.Id == deliveryId))
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.State, WebhookDeliveryState.Pending).SetProperty(d => d.Attempts, 0)
                .SetProperty(d => d.NextAttemptTicks, nowTicks).SetProperty(d => d.GiveUpAtTicks, giveUpAtTicks), cancellationToken).ConfigureAwait(false);
        if (count > 0)
        {
            // By hand means now: end a pause after failures, but not another worker's lease.
            await db.Webhooks.Where(w => w.Id == webhookId && w.LeaseToken == null && w.NotBeforeTicks > nowTicks)
                .ExecuteUpdateAsync(s => s.SetProperty(w => w.NotBeforeTicks, nowTicks), cancellationToken).ConfigureAwait(false);
        }

        return count;
    }

    public async Task<IReadOnlyList<Conversation>> ListCasesAsync(Guid organizationId, SupportStatus? status, long beforeNumber, int take, CancellationToken cancellationToken) =>
        await Cases(organizationId).Where(c => c.CaseNumber < beforeNumber && (status == null || c.SupportStatus == status))
            .OrderByDescending(c => c.CaseNumber).Take(take).ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task<Conversation?> FindCaseAsync(Guid organizationId, Guid conversationId, CancellationToken cancellationToken) =>
        Cases(organizationId).FirstOrDefaultAsync(c => c.Id == conversationId, cancellationToken);

    public async Task<int> DistributeEventsAsync(int limit, TimeSpan window, CancellationToken cancellationToken)
    {
        // Most organizations have no webhook.
        var dropped = await db.SupportEvents.Where(e => !db.Webhooks.Any(w => w.OrganizationId == e.OrganizationId && w.IsActive)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var events = await db.SupportEvents.AsNoTracking().OrderBy(e => e.OccurredAtTicks).ThenBy(e => e.Id).Take(limit).ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var item in events)
        {
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                if (await db.SupportEvents.Where(e => e.Id == item.Id).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) != 1)
                {
                    return; // Another node has it.
                }

                if (await db.Conversations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == item.ConversationId && !c.IsDemo, cancellationToken).ConfigureAwait(false) is { } conversation)
                {
                    var payload = Payload(item, conversation);
                    var now = time.GetUtcNow();
                    foreach (var webhook in await db.Webhooks.AsNoTracking().Where(w => w.OrganizationId == item.OrganizationId && w.IsActive).ToListAsync(cancellationToken).ConfigureAwait(false))
                    {
                        if (webhook.EventList.Contains(item.Type))
                        {
                            db.WebhookDeliveries.Add(WebhookDelivery.Create(webhook.Id, item.Id, item.Type, payload, now, window));
                        }
                    }

                    await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }

        db.ChangeTracker.Clear();
        return dropped + events.Count;
    }

    public async Task<Webhook?> ClaimAsync(long nowTicks, long untilTicks, Guid token, CancellationToken cancellationToken)
    {
        var due = db.Webhooks.Where(w => w.IsActive && w.NotBeforeTicks <= nowTicks
            && db.WebhookDeliveries.Any(d => d.WebhookId == w.Id && d.State == WebhookDeliveryState.Pending && d.NextAttemptTicks <= nowTicks));
        var id = await due.OrderBy(w => w.NotBeforeTicks).Select(w => (Guid?)w.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return id is not null
            && await db.Webhooks.Where(w => w.Id == id && w.IsActive && w.NotBeforeTicks <= nowTicks)
                .ExecuteUpdateAsync(s => s.SetProperty(w => w.LeaseToken, token).SetProperty(w => w.NotBeforeTicks, untilTicks), cancellationToken).ConfigureAwait(false) == 1
            ? await db.Webhooks.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id && w.LeaseToken == token, cancellationToken).ConfigureAwait(false)
            : null;
    }

    public Task<bool> IsMineAsync(Guid webhookId, Guid token, CancellationToken cancellationToken) =>
        db.Webhooks.AnyAsync(w => w.Id == webhookId && w.IsActive && w.LeaseToken == token, cancellationToken);

    public async Task<IReadOnlyList<WebhookDelivery>> ListDueAsync(Guid webhookId, long nowTicks, int take, CancellationToken cancellationToken) =>
        await db.WebhookDeliveries.AsNoTracking().Where(d => d.WebhookId == webhookId && d.State == WebhookDeliveryState.Pending && d.NextAttemptTicks <= nowTicks)
            .OrderBy(d => d.CreatedAtTicks).ThenBy(d => d.Id).Take(take).ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task RecordAttemptAsync(Guid deliveryId, WebhookDeliveryState state, WebhookResult result, long nowTicks, long nextAttemptTicks, CancellationToken cancellationToken) =>
        db.WebhookDeliveries.Where(d => d.Id == deliveryId).ExecuteUpdateAsync(s => s.SetProperty(d => d.State, state).SetProperty(d => d.Attempts, d => d.Attempts + 1)
            .SetProperty(d => d.LastAttemptTicks, nowTicks).SetProperty(d => d.LastStatus, result.Status).SetProperty(d => d.LastError, result.Error)
            .SetProperty(d => d.NextAttemptTicks, nextAttemptTicks), cancellationToken);

    public Task ReleaseAsync(Guid webhookId, Guid token, int failures, long notBeforeTicks, CancellationToken cancellationToken) =>
        db.Webhooks.Where(w => w.Id == webhookId && w.LeaseToken == token).ExecuteUpdateAsync(s => s.SetProperty(w => w.LeaseToken, (Guid?)null)
            .SetProperty(w => w.Failures, failures).SetProperty(w => w.NotBeforeTicks, notBeforeTicks), cancellationToken);

    public Task<int> ForgetDeliveriesAsync(long createdBeforeTicks, CancellationToken cancellationToken) =>
        db.WebhookDeliveries.Where(d => d.CreatedAtTicks < createdBeforeTicks && d.State != WebhookDeliveryState.Pending).ExecuteDeleteAsync(cancellationToken);

    /// <summary>For a bulk change that unassigns a person's cases, before it and inside its transaction.</summary>
    internal static async Task RecordUnassignedAsync(ChatXDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var cases = await db.Conversations.AsNoTracking().Where(c => c.AssignedToUserId == userId && c.OrganizationId != null).ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var conversation in cases)
        {
            conversation.Assign(null);
            db.SupportEvents.Add(SupportEventItem.Record(WebhookEvents.CaseAssigned, conversation, now));
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>IDs and states only (owner decision): no text, no names, no email addresses.</summary>
    private static string Payload(SupportEventItem item, Conversation conversation) => JsonSerializer.Serialize(new
    {
        type = item.Type,
        timestamp = new DateTimeOffset(item.OccurredAtTicks, TimeSpan.Zero),
        data = new
        {
            organizationId = item.OrganizationId,
            caseId = item.ConversationId,
            caseNumber = conversation.CaseNumber,
            status = Name(item.Status),
            priority = Name(item.Priority),
            tags = item.Tags.Split('\n', StringSplitOptions.RemoveEmptyEntries),
            assigneeId = item.AssigneeId,
            widgetId = conversation.WidgetId,
            test = conversation.IsTest,
            createdAt = conversation.CreatedAtUtc,
            messageId = item.MessageId,
            from = item.MessageId is null ? null : item.FromCustomer ? "customer" : "team",
        },
    }, Json);

#pragma warning disable CA1308 // Names in the API are lower case.
    private static string Name<T>(T value)
        where T : struct, Enum => value.ToString().ToLowerInvariant();
#pragma warning restore CA1308

    private IQueryable<Conversation> Cases(Guid organizationId) =>
        db.Conversations.AsNoTracking().Where(c => c.OrganizationId == organizationId && c.Type == ConversationType.Website && !c.IsDemo && c.CaseNumber != null);
}

internal sealed class ServiceAccountConfiguration : IEntityTypeConfiguration<ServiceAccount>
{
    public void Configure(EntityTypeBuilder<ServiceAccount> builder)
    {
        builder.ToTable("service_accounts");
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Name).HasMaxLength(ServiceAccount.NameMaxLength);
        builder.Property(a => a.KeyHash).HasMaxLength(64);
        builder.Property(a => a.KeyEnding).HasMaxLength(8);
        builder.HasIndex(a => a.KeyHash).IsUnique();
        builder.HasOne<Organization>().WithMany().HasForeignKey(a => a.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class WebhookConfiguration : IEntityTypeConfiguration<Webhook>
{
    public void Configure(EntityTypeBuilder<Webhook> builder)
    {
        builder.ToTable("webhooks");
        builder.Property(w => w.Id).ValueGeneratedNever();
        builder.Property(w => w.Name).HasMaxLength(Webhook.NameMaxLength);
        builder.Property(w => w.Address).HasMaxLength(Webhook.AddressMaxLength);
        builder.Property(w => w.Events).HasMaxLength(500);
        builder.Ignore(w => w.EventList);
        builder.HasOne<Organization>().WithMany().HasForeignKey(w => w.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class WebhookDeliveryConfiguration : IEntityTypeConfiguration<WebhookDelivery>
{
    public void Configure(EntityTypeBuilder<WebhookDelivery> builder)
    {
        builder.ToTable("webhook_deliveries");
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.EventType).HasMaxLength(64);
        builder.Property(d => d.State).HasConversion<string>().HasMaxLength(16);
        builder.Property(d => d.LastError).HasMaxLength(WebhookDelivery.ErrorMaxLength);
        builder.HasIndex(d => new { d.WebhookId, d.EventId }).IsUnique();
        builder.HasIndex(d => new { d.WebhookId, d.State, d.NextAttemptTicks });
        builder.HasIndex(d => d.CreatedAtTicks);
        builder.HasOne<Webhook>().WithMany().HasForeignKey(d => d.WebhookId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SupportEventConfiguration : IEntityTypeConfiguration<SupportEventItem>
{
    public void Configure(EntityTypeBuilder<SupportEventItem> builder)
    {
        // No reference to the conversation: an event of a deleted one is dropped when it is distributed.
        builder.ToTable("support_events");
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Type).HasMaxLength(64);
        builder.Property(e => e.Tags).HasMaxLength(400);
        builder.HasIndex(e => e.OccurredAtTicks);
    }
}
