using Audorix.KnockTwice.Application.Tickets;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Domain.Organizations;
using Audorix.KnockTwice.Domain.Tickets;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.KnockTwice.Infrastructure.Persistence;

/// <summary>Ticketing system connections and the tickets of support cases (Phase 86).</summary>
internal sealed class EfTicketStore(ChatXDbContext db) : ITicketStore
{
    public Task<TicketConnection?> FindConnectionAsync(Guid organizationId, CancellationToken cancellationToken) =>
        db.TicketConnections.FirstOrDefaultAsync(c => c.OrganizationId == organizationId, cancellationToken);

    public void Add(TicketConnection connection) => db.TicketConnections.Add(connection);

    public void Remove(TicketConnection connection) => db.TicketConnections.Remove(connection);

    public Task<ExternalTicket?> FindTicketAsync(Guid conversationId, CancellationToken cancellationToken) =>
        db.ExternalTickets.AsNoTracking().FirstOrDefaultAsync(t => t.ConversationId == conversationId, cancellationToken);

    public void Add(ExternalTicket ticket) => db.ExternalTickets.Add(ticket);

    public async Task<bool> RemoveTicketAsync(Guid conversationId, Guid requestId, CancellationToken cancellationToken) =>
        await db.ExternalTickets.Where(t => t.ConversationId == conversationId && t.RequestId == requestId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) == 1;

    public Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken) => db.TrySaveChangesAsync(cancellationToken);

    public async Task<bool> ConfirmAsync(Guid conversationId, Guid requestId, TicketState state, long nowTicks, CancellationToken cancellationToken) =>
        await db.ExternalTickets.Where(t => t.ConversationId == conversationId && t.RequestId == requestId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.State, ExternalTicketState.Linked).SetProperty(t => t.TicketId, state.Id).SetProperty(t => t.Status, state.Status)
                .SetProperty(t => t.Payload, (string?)null).SetProperty(t => t.ErrorCode, (string?)null).SetProperty(t => t.CheckedAtTicks, nowTicks), cancellationToken).ConfigureAwait(false) == 1;

    public Task FailAsync(Guid conversationId, Guid requestId, string errorCode, long nextAttemptTicks, CancellationToken cancellationToken) =>
        db.ExternalTickets.Where(t => t.ConversationId == conversationId && t.RequestId == requestId && t.State == ExternalTicketState.Creating)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.ErrorCode, errorCode).SetProperty(t => t.NextAttemptTicks, nextAttemptTicks), cancellationToken);

    public async Task<bool> ClaimAsync(Guid conversationId, bool byHand, long nowTicks, long untilTicks, CancellationToken cancellationToken) =>
        // An error means that no attempt is running.
        await db.ExternalTickets.Where(t => t.ConversationId == conversationId && t.State == ExternalTicketState.Creating && (t.NextAttemptTicks <= nowTicks || (byHand && t.ErrorCode != null)))
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.NextAttemptTicks, untilTicks).SetProperty(t => t.Attempts, t => t.Attempts + 1).SetProperty(t => t.ErrorCode, (string?)null), cancellationToken)
            .ConfigureAwait(false) == 1;

    public Task<Guid?> FindDueAsync(long nowTicks, CancellationToken cancellationToken) =>
        db.ExternalTickets.Where(t => t.State == ExternalTicketState.Creating && t.NextAttemptTicks <= nowTicks).OrderBy(t => t.NextAttemptTicks)
            .Select(t => (Guid?)t.ConversationId).FirstOrDefaultAsync(cancellationToken);

    public async Task<TicketConnection?> ClaimConnectionAsync(long nowTicks, long nextTicks, CancellationToken cancellationToken)
    {
        var id = await db.TicketConnections.Where(c => c.NotBeforeTicks <= nowTicks && db.ExternalTickets.Any(t => t.OrganizationId == c.OrganizationId
                && t.State == ExternalTicketState.Linked && t.Account == c.Account && t.Status != ExternalTicket.Closed && t.Status != ExternalTicket.Missing))
            .OrderBy(c => c.NotBeforeTicks).Select(c => (Guid?)c.OrganizationId).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return id is not null && await db.TicketConnections.Where(c => c.OrganizationId == id && c.NotBeforeTicks <= nowTicks)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.NotBeforeTicks, nextTicks), cancellationToken).ConfigureAwait(false) == 1
            ? await db.TicketConnections.AsNoTracking().FirstOrDefaultAsync(c => c.OrganizationId == id, cancellationToken).ConfigureAwait(false)
            : null;
    }

    public async Task<IReadOnlyList<ExternalTicket>> ListOpenAsync(TicketConnection connection, long checkedBeforeTicks, int take, CancellationToken cancellationToken) =>
        await db.ExternalTickets.AsNoTracking().Where(t => t.OrganizationId == connection.OrganizationId && t.State == ExternalTicketState.Linked && t.Provider == connection.Provider
                && t.Account == connection.Account && t.Status != ExternalTicket.Closed && t.Status != ExternalTicket.Missing && t.CheckedAtTicks < checkedBeforeTicks)
            .OrderBy(t => t.CheckedAtTicks).Take(take).ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task SetStatusAsync(ExternalTicket ticket, string status, long nowTicks, CancellationToken cancellationToken) =>
        db.ExternalTickets.Where(t => t.ConversationId == ticket.ConversationId && t.RequestId == ticket.RequestId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, status).SetProperty(t => t.CheckedAtTicks, nowTicks), cancellationToken);

    public Task SetConnectionErrorAsync(Guid organizationId, string? errorCode, CancellationToken cancellationToken) =>
        db.TicketConnections.Where(c => c.OrganizationId == organizationId).ExecuteUpdateAsync(s => s.SetProperty(c => c.ErrorCode, errorCode), cancellationToken);
}

internal sealed class TicketConnectionConfiguration : IEntityTypeConfiguration<TicketConnection>
{
    public void Configure(EntityTypeBuilder<TicketConnection> builder)
    {
        builder.ToTable("ticket_connections");
        builder.HasKey(c => c.OrganizationId);
        builder.Property(c => c.Provider).HasMaxLength(16);
        builder.Property(c => c.Account).HasMaxLength(TicketConnection.AccountMaxLength);
        builder.Property(c => c.ClientId).HasMaxLength(TicketConnection.ClientIdMaxLength);
        builder.Property(c => c.ErrorCode).HasMaxLength(64);
        builder.HasOne<Organization>().WithMany().HasForeignKey(c => c.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ExternalTicketConfiguration : IEntityTypeConfiguration<ExternalTicket>
{
    public void Configure(EntityTypeBuilder<ExternalTicket> builder)
    {
        builder.ToTable("external_tickets");
        builder.HasKey(t => t.ConversationId);
        builder.Property(t => t.Provider).HasMaxLength(16);
        builder.Property(t => t.Account).HasMaxLength(TicketConnection.AccountMaxLength);
        builder.Property(t => t.State).HasConversion<string>().HasMaxLength(16);
        builder.Property(t => t.TicketId).HasMaxLength(32);
        builder.Property(t => t.Status).HasMaxLength(32);
        builder.Property(t => t.ErrorCode).HasMaxLength(64);
        builder.HasIndex(t => new { t.State, t.NextAttemptTicks });
        builder.HasIndex(t => new { t.OrganizationId, t.CheckedAtTicks });
        builder.HasOne<Conversation>().WithMany().HasForeignKey(t => t.ConversationId).OnDelete(DeleteBehavior.Cascade);
    }
}
