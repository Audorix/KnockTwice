using Audorix.KnockTwice.Domain.Tickets;

namespace Audorix.KnockTwice.Application.Tickets;

public sealed record TicketAccess(string Account, string ClientId, string Secret);

/// <param name="Status">Lower case, as the ticketing system names it.</param>
public sealed record TicketState(string Id, string Status);

/// <param name="Priority">Null when it may not be sent; the same for the customer's name and address.</param>
public sealed record TicketContent(Guid RequestId, string Subject, string Text, string? Priority, IReadOnlyList<string> Tags, string? CustomerName, string? CustomerEmail);

public static class TicketErrors
{
    /// <summary>The connection's credentials or rights are not enough.</summary>
    public const string SignIn = "ticket_system_sign_in";

    /// <summary>The ticketing system does not accept this content.</summary>
    public const string Rejected = "ticket_rejected";
    public const string Busy = "ticket_system_busy";
    public const string Unavailable = "ticket_system_unavailable";

    /// <summary>The connection was removed, or leads to another account now.</summary>
    public const string Changed = "ticket_system_changed";
}

/// <param name="code">One of <see cref="TicketErrors"/>. Only after <see cref="TicketErrors.Unavailable"/> it is unknown whether a ticket was created.</param>
public sealed class TicketException(string code) : Exception(code)
{
    public string Code { get; } = code;

    public bool IsTemporary => Code is TicketErrors.Busy or TicketErrors.Unavailable;
}

/// <summary>A ticketing system. Failures are <see cref="TicketException"/>s.</summary>
public interface ITicketProvider
{
    string Name { get; }

    /// <summary>The account as it is stored, from what a person entered; null when it cannot be one.</summary>
    string? ReadAccount(string? text);

    /// <summary>The ticket a person means by a number or an address; null when it cannot be one of this account.</summary>
    string? ReadTicketId(string account, string? text);

    Uri UrlOf(string account, string ticketId);

    /// <summary>The request's content, stored and repeated unchanged.</summary>
    string Write(TicketContent content);

    /// <summary>Signs in and reads something.</summary>
    Task CheckAsync(TicketAccess access, CancellationToken cancellationToken);

    /// <summary>Repeated with the same id within a short time, it returns the same ticket.</summary>
    Task<TicketState> CreateAsync(TicketAccess access, Guid requestId, string payload, CancellationToken cancellationToken);

    /// <summary>The ticket an earlier request created, if there is one.</summary>
    Task<TicketState?> FindAsync(TicketAccess access, Guid requestId, CancellationToken cancellationToken);

    Task<TicketState?> GetAsync(TicketAccess access, string ticketId, CancellationToken cancellationToken);

    /// <summary>At most <see cref="MaxListed"/>; those that are gone are left out.</summary>
    Task<IReadOnlyList<TicketState>> ListAsync(TicketAccess access, IReadOnlyCollection<string> ticketIds, CancellationToken cancellationToken);

    int MaxListed { get; }
}

public interface ITicketSecretProtector
{
    string Protect(string value);

    string? Unprotect(string value);
}

public interface ITicketStore
{
    Task<TicketConnection?> FindConnectionAsync(Guid organizationId, CancellationToken cancellationToken);

    void Add(TicketConnection connection);

    void Remove(TicketConnection connection);

    /// <summary>Not tracked.</summary>
    Task<ExternalTicket?> FindTicketAsync(Guid conversationId, CancellationToken cancellationToken);

    void Add(ExternalTicket ticket);

    /// <summary>False when it is not there (any more), or another request took its place.</summary>
    Task<bool> RemoveTicketAsync(Guid conversationId, Guid requestId, CancellationToken cancellationToken);

    Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken);

    Task<bool> ConfirmAsync(Guid conversationId, Guid requestId, TicketState state, long nowTicks, CancellationToken cancellationToken);

    Task FailAsync(Guid conversationId, Guid requestId, string errorCode, long nextAttemptTicks, CancellationToken cancellationToken);

    /// <summary>Starts another attempt. By hand it does not wait for its time, but for the end of a running one.</summary>
    Task<bool> ClaimAsync(Guid conversationId, bool byHand, long nowTicks, long untilTicks, CancellationToken cancellationToken);

    Task<Guid?> FindDueAsync(long nowTicks, CancellationToken cancellationToken);

    /// <summary>A connection whose tickets are to be read again, for this worker only.</summary>
    Task<TicketConnection?> ClaimConnectionAsync(long nowTicks, long nextTicks, CancellationToken cancellationToken);

    /// <summary>Tickets that can still change and were last read before a time, the longest unread first. Not tracked.</summary>
    Task<IReadOnlyList<ExternalTicket>> ListOpenAsync(TicketConnection connection, long checkedBeforeTicks, int take, CancellationToken cancellationToken);

    Task SetStatusAsync(ExternalTicket ticket, string status, long nowTicks, CancellationToken cancellationToken);

    Task SetConnectionErrorAsync(Guid organizationId, string? errorCode, CancellationToken cancellationToken);
}
