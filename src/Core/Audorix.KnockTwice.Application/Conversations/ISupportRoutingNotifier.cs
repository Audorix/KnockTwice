namespace Audorix.KnockTwice.Application.Conversations;

/// <summary>Replays a committed support case change to the staff inbox.</summary>
public interface ISupportRoutingNotifier
{
    Task NotifySupportRoutingAsync(Guid conversationId, CancellationToken cancellationToken);

    /// <summary>Routes every organization's waiting conversations (Phase 55 periodic sweep).</summary>
    Task RouteQueuedSupportAsync(CancellationToken cancellationToken);
}
