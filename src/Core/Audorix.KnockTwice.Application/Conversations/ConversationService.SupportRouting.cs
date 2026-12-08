using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.Application.Conversations;

/// <summary>
/// Phase 55: automatic routing. An open, unassigned website conversation goes to a support agent
/// of its organization who is available, connected and below capacity: the one with the fewest open
/// conversations, then the one who has waited longest since their last routed conversation. When
/// nobody qualifies the conversation stays in the queue (oldest first) and is assigned as soon as
/// someone does: a conversation is closed, set pending or unassigned, an agent becomes available or
/// gets more capacity, or (through the periodic sweep) an available agent connects.
/// </summary>
public sealed partial class ConversationService
{
    /// <summary>Text of an <see cref="ConversationEventKind.Assigned"/> entry recorded by routing, not by a person.</summary>
    public const string RoutedAssignmentText = "routed";

    /// <summary>Most conversations one routing pass assigns in an organization; the next pass continues.</summary>
    private const int RoutingBatch = 50;

    private enum RouteOutcome
    {
        Routed,
        Skipped,
        NoAgent,
    }

    /// <summary>
    /// Assigns queued conversations of the organization, oldest first, until the queue is empty or
    /// no agent can take more. Safe to run on several nodes at once: a conversation that someone
    /// else assigned is skipped, and an agent whose load changed meanwhile is re-checked.
    /// </summary>
    /// <returns>How many conversations were assigned.</returns>
    public async Task<int> RouteSupportQueueAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var routed = 0;
        var skipped = new HashSet<Guid>();
        IReadOnlyList<Guid>? staff = null;
        while (routed < RoutingBatch)
        {
            var queued = await store.ListQueuedSupportConversationsAsync(organizationId, RoutingBatch, cancellationToken).ConfigureAwait(false);
            var next = queued.FirstOrDefault(id => !skipped.Contains(id));
            if (next == Guid.Empty)
            {
                break;
            }

            staff ??= await ListAvailableSupportStaffIdsAsync(organizationId, cancellationToken).ConfigureAwait(false);
            if (staff.Count == 0)
            {
                break;
            }

            RouteOutcome outcome;
            try
            {
                outcome = await RouteOneAsync(organizationId, next, staff, cancellationToken).ConfigureAwait(false);
            }
            catch (ConflictException)
            {
                // Lost the race several times in a row: the next routing event or sweep tries again.
                break;
            }

            if (outcome == RouteOutcome.NoAgent)
            {
                break;
            }

            if (outcome == RouteOutcome.Routed)
            {
                routed++;
            }
            else
            {
                skipped.Add(next);
            }
        }

        return routed;
    }

    /// <summary>Routes every organization that has queued conversations (the periodic sweep).</summary>
    public async Task RouteQueuedSupportAsync(CancellationToken cancellationToken)
    {
        foreach (var organizationId in await store.ListOrganizationsWithQueuedSupportAsync(cancellationToken).ConfigureAwait(false))
        {
            await RouteSupportQueueAsync(organizationId, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<RouteOutcome> RouteOneAsync(Guid organizationId, Guid conversationId, IReadOnlyList<Guid> staff, CancellationToken cancellationToken)
    {
        var outcome = RouteOutcome.Skipped;
        Conversation? updated = null;
        await MutateAsync(async () =>
        {
            outcome = RouteOutcome.Skipped;
            updated = null;
            var tracked = await store.FindAsync(conversationId, cancellationToken).ConfigureAwait(false);
            if (tracked is not { Type: ConversationType.Website, SupportStatus: SupportStatus.Open, AssignedToUserId: null }
                || tracked.OrganizationId != organizationId)
            {
                return;
            }

            // Load is read inside the retried save: if another router gave an agent a conversation
            // meanwhile, that agent's concurrency token makes this save fail and the retry sees it.
            var load = await store.CountSupportLoadAsync(organizationId, cancellationToken).ConfigureAwait(false);
            int Open(OrganizationMember member) => load.GetValueOrDefault(member.UserId)?.Open ?? 0;
            var eligible = (await organizations.ListActiveMembersAsync(organizationId, cancellationToken).ConfigureAwait(false))
                .Where(m => staff.Contains(m.UserId) && m.CanTakeRoutedConversation(Open(m)))
                .ToList();
            if (eligible.Count > 0 && presence is not null)
            {
                var online = await presence.OnlineAmongAsync(eligible.Select(m => m.UserId).ToList(), cancellationToken).ConfigureAwait(false);
                eligible = eligible.Where(m => online.Contains(m.UserId)).ToList();
            }

            var agent = eligible.OrderBy(Open).ThenBy(m => m.SupportLastRoutedTicks).ThenBy(m => m.UserId).FirstOrDefault();
            if (agent is null)
            {
                outcome = RouteOutcome.NoAgent;
                return;
            }

            var now = time.GetUtcNow();
            var existing = await store.FindParticipantAsync(conversationId, agent.UserId, cancellationToken).ConfigureAwait(false);
            if (existing is not { IsActive: true })
            {
                // The agent joins with the whole history visible, like when assigned by a person.
                store.Add(ConversationEvent.Record(Guid.CreateVersion7(now), tracked, ConversationEventKind.MemberAdded, agent.UserId, agent.UserId, null, now));
                if (existing is not null)
                {
                    existing.Rejoin(ParticipantRole.Member, 1, now);
                }
                else
                {
                    store.Add(ConversationParticipant.Join(Guid.CreateVersion7(now), conversationId, agent.UserId, ParticipantRole.Member, 1, now));
                }
            }

            tracked.Assign(agent.UserId);
            store.Add(ConversationEvent.Record(Guid.CreateVersion7(now), tracked, ConversationEventKind.Assigned, agent.UserId, agent.UserId, RoutedAssignmentText, now));
            agent.RecordRoutedConversation(now);
            outcome = RouteOutcome.Routed;
            updated = tracked;
        }, cancellationToken).ConfigureAwait(false);

        if (updated is not null)
        {
            await NotifySupportAsync(updated, cancellationToken).ConfigureAwait(false);
            await AlertAssigneeAsync(updated.AssignedToUserId!.Value, updated, routed: true, cancellationToken).ConfigureAwait(false);
        }

        return outcome;
    }

    /// <summary>
    /// Available members who are support staff. Availability is checked first: it is one query,
    /// while staff access is checked per person, and usually few people (or none) are available.
    /// </summary>
    private async Task<IReadOnlyList<Guid>> ListAvailableSupportStaffIdsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var staff = new List<Guid>();
        foreach (var member in await organizations.ListActiveMembersAsync(organizationId, cancellationToken).ConfigureAwait(false))
        {
            if (member.SupportAvailability == SupportAvailability.Available
                && await IsSupportAgentAsync(organizationId, member.UserId, member, cancellationToken).ConfigureAwait(false))
            {
                staff.Add(member.UserId);
            }
        }

        return staff;
    }

    /// <summary>Runs routing after a change that may let an agent take more (best effort: the sweep catches up).</summary>
    private async Task RouteAfterAgentChangeAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        try
        {
            await RouteSupportQueueAsync(organizationId, cancellationToken).ConfigureAwait(false);
        }
        catch (ConflictException)
        {
        }
    }
}
