using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Users;
using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.Application.Conversations;

/// <summary>How many conversations an agent has: open (counts towards capacity) and pending (waiting for the customer).</summary>
public sealed record SupportLoad(int Open, int Pending);

public sealed record SupportAgentView(UserSummary User, SupportAvailability Availability, int Capacity, SupportLoad Load);

/// <param name="CanManage">The caller may change capacities.</param>
public sealed record SupportAgentsView(IReadOnlyList<SupportAgentView> Agents, bool CanManage);

/// <summary>
/// Phase 54: agent availability and capacity. Availability is set by each agent for themselves;
/// capacity (most open conversations at once) by people who manage support. Load is counted from
/// the assigned open and pending website conversations. Automatic routing (Phase 55) uses all three;
/// becoming available or getting more capacity routes waiting conversations straight away.
/// </summary>
public sealed partial class ConversationService
{
    /// <summary>The organization's support agents with availability, capacity and load (support staff).</summary>
    public async Task<SupportAgentsView> ListSupportAgentsAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var access = await RequireSupportStaffAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var staffIds = await ListSupportStaffIdsAsync(organizationId, cancellationToken).ConfigureAwait(false);
        var members = (await organizations.ListActiveMembersAsync(organizationId, cancellationToken).ConfigureAwait(false))
            .Where(m => staffIds.Contains(m.UserId)).ToList();
        var load = await store.CountSupportLoadAsync(organizationId, cancellationToken).ConfigureAwait(false);
        var users = await directory.GetSummariesAsync(members.Select(m => m.UserId).ToList(), cancellationToken).ConfigureAwait(false);
        var agents = members
            .Where(m => users.ContainsKey(m.UserId))
            .Select(m => new SupportAgentView(users[m.UserId], m.SupportAvailability, m.SupportCapacity, load.GetValueOrDefault(m.UserId) ?? new SupportLoad(0, 0)))
            .OrderBy(a => a.Availability switch { SupportAvailability.Available => 0, SupportAvailability.Away => 1, _ => 2 })
            .ThenBy(a => a.User.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return new SupportAgentsView(agents, access.CanManageAll);
    }

    /// <summary>A support agent sets whether they take new conversations in this organization.</summary>
    public async Task<SupportAgentView> SetSupportAvailabilityAsync(Guid userId, Guid organizationId, SupportAvailability availability, CancellationToken cancellationToken)
    {
        await RequireSupportStaffAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var member = await organizations.FindMemberAsync(organizationId, userId, cancellationToken).ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("organization_not_found");
        if (member.SetSupportAvailability(availability))
        {
            await SaveOrConflictAsync(cancellationToken).ConfigureAwait(false);
            if (availability == SupportAvailability.Available)
            {
                await RouteAfterAgentChangeAsync(organizationId, cancellationToken).ConfigureAwait(false);
            }
        }

        return await AgentViewAsync(member, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sets an agent's capacity (people who manage support in the organization).</summary>
    public async Task<SupportAgentView> SetSupportCapacityAsync(Guid userId, Guid organizationId, Guid agentUserId, int capacity, CancellationToken cancellationToken)
    {
        var access = await RequireSupportStaffAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        if (!access.CanManageAll)
        {
            throw new ForbiddenException();
        }

        var member = await organizations.FindMemberAsync(organizationId, agentUserId, cancellationToken).ConfigureAwait(false);
        if (member is not { IsActive: true } || !await IsSupportAgentAsync(organizationId, agentUserId, member, cancellationToken).ConfigureAwait(false))
        {
            throw new ResourceNotFoundException("support_agent_not_found");
        }

        member.SetSupportCapacity(capacity);
        await SaveOrConflictAsync(cancellationToken).ConfigureAwait(false);
        await RouteAfterAgentChangeAsync(organizationId, cancellationToken).ConfigureAwait(false);
        return await AgentViewAsync(member, cancellationToken).ConfigureAwait(false);
    }

    private async Task<SupportAccess> RequireSupportStaffAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var membership = await organizations.FindMemberAsync(organizationId, userId, cancellationToken).ConfigureAwait(false);
        if (membership is not { IsActive: true })
        {
            throw new ResourceNotFoundException("organization_not_found");
        }

        var access = await GetSupportAccessAsync(userId, organizationId, membership, cancellationToken).ConfigureAwait(false);
        if (!access.CanEnter || !(access.CanManageAll || access.CanReadAll))
        {
            throw new ForbiddenException();
        }

        return access;
    }

    private async Task<SupportAgentView> AgentViewAsync(OrganizationMember member, CancellationToken cancellationToken)
    {
        var load = await store.CountSupportLoadAsync(member.OrganizationId, cancellationToken).ConfigureAwait(false);
        var user = (await directory.GetSummariesAsync([member.UserId], cancellationToken).ConfigureAwait(false))[member.UserId];
        return new SupportAgentView(user, member.SupportAvailability, member.SupportCapacity, load.GetValueOrDefault(member.UserId) ?? new SupportLoad(0, 0));
    }
}
