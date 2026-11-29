using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Domain;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.Application.Conversations;

/// <summary>An assignment entry of a support case (who it went to; null = unassigned).</summary>
public sealed record SupportAssignmentEntry(Guid ConversationId, long Sequence, Guid? AssigneeUserId, DateTimeOffset AtUtc);

/// <summary>First-response targets per priority, in minutes (Phase 59).</summary>
public sealed record SupportTargetsView(int LowMinutes, int NormalMinutes, int HighMinutes, int UrgentMinutes);

/// <summary>
/// Phase 59: the support numbers of an organization for a period (cases created in it), and the
/// queue right now. Test conversations (Phase 57) are left out.
/// </summary>
/// <param name="Responded">Cases the team answered.</param>
/// <param name="MedianFirstResponse">Median time from the case starting to the team's first reply.</param>
/// <param name="WithinTarget">Answered cases whose first reply came within their priority's target.</param>
/// <param name="Abandoned">Cases the team never answered that were resolved or quiet for <see cref="ConversationService.AbandonedAfter"/>.</param>
/// <param name="Handoffs">Transfers from one person to another in the period.</param>
/// <param name="Waiting">Open, unassigned cases now.</param>
/// <param name="Overdue">Open cases still waiting for a first reply past their target now.</param>
public sealed record SupportMetricsView(
    DateTimeOffset FromUtc,
    DateTimeOffset ToUtc,
    int Cases,
    int Responded,
    TimeSpan? MedianFirstResponse,
    int WithinTarget,
    int Abandoned,
    int Handoffs,
    int Waiting,
    DateTimeOffset? OldestWaitingSinceUtc,
    int Overdue,
    IReadOnlyDictionary<SupportPriority, int> WaitingByPriority,
    SupportTargetsView Targets);

public sealed partial class ConversationService
{
    /// <summary>An unanswered case with no activity for this long counts as abandoned.</summary>
    public static readonly TimeSpan AbandonedAfter = TimeSpan.FromMinutes(30);

    public const int MaxMetricsDays = 90;

    /// <summary>
    /// Phase 59, supervisor view: first response, abandonment and handoffs for cases created in the
    /// last <paramref name="days"/> days, and the queue now. For people who see the whole inbox.
    /// </summary>
    public async Task<SupportMetricsView> GetSupportMetricsAsync(Guid userId, Guid organizationId, int days, CancellationToken cancellationToken)
    {
        if (days is < 1 or > MaxMetricsDays)
        {
            throw new RequestValidationException("days", "limit_out_of_range");
        }

        var access = await RequireSupportAreaAsync(userId, organizationId, manage: false, cancellationToken).ConfigureAwait(false);
        if (!access.CanReadAll)
        {
            throw new ForbiddenException();
        }

        var organization = await organizations.FindOrganizationAsync(organizationId, cancellationToken).ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("organization_not_found");
        var now = time.GetUtcNow();
        var from = now.AddDays(-days);
        var all = (await store.ListWebsiteConversationsAsync(organizationId, null, int.MaxValue, cancellationToken).ConfigureAwait(false))
            .Where(c => !c.IsTest).ToList();

        var period = all.Where(c => c.CreatedAtUtc >= from).ToList();
        var answered = period.Where(c => c.FirstResponseAtUtc is not null).ToList();
        var times = answered.Select(c => c.FirstResponseAtUtc!.Value - c.CreatedAtUtc).Order().ToList();
        TimeSpan? median = times.Count == 0 ? null
            : times.Count % 2 == 1 ? times[times.Count / 2]
            : (times[(times.Count / 2) - 1] + times[times.Count / 2]) / 2;
        var withinTarget = answered.Count(c => c.FirstResponseAtUtc!.Value - c.CreatedAtUtc <= organization.SupportTargetFor(c.SupportPriority));
        var abandoned = period.Count(c => c.FirstResponseAtUtc is null
            && (c.SupportStatus == SupportStatus.Closed || now - c.LastActivityAtUtc >= AbandonedAfter));

        // Handoffs: an assignment that moves a case from one person to another.
        var active = all.Where(c => c.LastActivityAtUtc >= from).Select(c => c.Id).ToList();
        var assignments = await store.ListSupportAssignmentsAsync(active, cancellationToken).ConfigureAwait(false);
        var handoffs = assignments.GroupBy(a => a.ConversationId).Sum(g =>
        {
            Guid? holder = null;
            var count = 0;
            foreach (var entry in g.OrderBy(a => a.Sequence))
            {
                if (holder is { } previous && entry.AssigneeUserId is { } next && next != previous && entry.AtUtc >= from)
                {
                    count++;
                }

                holder = entry.AssigneeUserId;
            }

            return count;
        });

        var waiting = all.Where(c => c.SupportStatus == SupportStatus.Open && c.AssignedToUserId is null).ToList();
        var overdue = all.Count(c => FirstResponseDue(c, organization) is { } due && due < now);
        return new SupportMetricsView(from, now, period.Count, answered.Count, median, withinTarget, abandoned, handoffs,
            waiting.Count, waiting.Count == 0 ? null : waiting.Min(c => c.CreatedAtUtc), overdue,
            Enum.GetValues<SupportPriority>().ToDictionary(p => p, p => waiting.Count(c => c.SupportPriority == p)),
            TargetsOf(organization));
    }

    /// <summary>The organization's first-response targets (everyone in the support area).</summary>
    public async Task<SupportTargetsView> GetSupportTargetsAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireSupportAreaAsync(userId, organizationId, manage: false, cancellationToken).ConfigureAwait(false);
        var organization = await organizations.FindOrganizationAsync(organizationId, cancellationToken).ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("organization_not_found");
        return TargetsOf(organization);
    }

    /// <summary>Changes the first-response targets (owners and administrators).</summary>
    public async Task<SupportTargetsView> SetSupportTargetsAsync(Guid userId, Guid organizationId, SupportTargetsView targets, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(targets);
        var membership = await organizations.FindMemberAsync(organizationId, userId, cancellationToken).ConfigureAwait(false);
        if (membership is not { IsActive: true })
        {
            throw new ResourceNotFoundException("organization_not_found");
        }

        if (!membership.Can(OrganizationPermission.Manage))
        {
            throw new ForbiddenException();
        }

        var organization = await organizations.FindOrganizationAsync(organizationId, cancellationToken).ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("organization_not_found");
        organization.SetSupportTargets(targets.LowMinutes, targets.NormalMinutes, targets.HighMinutes, targets.UrgentMinutes);
        await SaveOrConflictAsync(cancellationToken).ConfigureAwait(false);
        return TargetsOf(organization);
    }

    /// <summary>When the team's first reply is due: open or pending cases nobody answered yet; otherwise null.</summary>
    internal static DateTimeOffset? FirstResponseDue(Conversation conversation, Organization? organization) =>
        organization is not null && !conversation.IsTest && conversation.FirstResponseAtUtc is null
            && conversation.SupportStatus is SupportStatus.Open or SupportStatus.Pending
            ? conversation.CreatedAtUtc + organization.SupportTargetFor(conversation.SupportPriority)
            : null;

    private static SupportTargetsView TargetsOf(Organization organization) =>
        new(organization.SupportTargetLowMinutes, organization.SupportTargetNormalMinutes, organization.SupportTargetHighMinutes, organization.SupportTargetUrgentMinutes);
}
