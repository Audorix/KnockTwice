using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Domain;
using Audorix.KnockTwice.Domain.Conversations;

namespace Audorix.KnockTwice.Application.Conversations;

/// <summary>A tag used on an organization's support cases and on how many (Phase 58).</summary>
public sealed record SupportTagUse(string Tag, int Cases);

/// <summary>
/// Phase 58, case management: priority and tags on support cases, and the organization's saved
/// replies. Changing a case needs the same right as changing its subject; saved replies are read by
/// everyone in the support area and kept by the people who manage support cases.
/// </summary>
public sealed partial class ConversationService
{
    /// <summary>Sets how urgent the case is. Internal: the customer does not see it.</summary>
    public async Task<SupportItemView> SetSupportPriorityAsync(Guid userId, Guid conversationId, SupportPriority priority, CancellationToken cancellationToken)
    {
        await RequireSupportConversationAsync(userId, conversationId, cancellationToken, requireManage: true).ConfigureAwait(false);
        Conversation? updated = null;
        var changed = false;
        await MutateAsync(async () =>
        {
            var tracked = await store.FindAsync(conversationId, cancellationToken).ConfigureAwait(false) ?? throw new ResourceNotFoundException(NotFound);
            changed = tracked.SetSupportPriority(priority);
            updated = tracked;
        }, cancellationToken).ConfigureAwait(false);

        if (changed)
        {
            await NotifyStaffAsync(updated!, cancellationToken).ConfigureAwait(false);
        }

        return await SupportItemAsync(userId, updated!, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Replaces the case's tags. Internal: the customer does not see them.</summary>
    public async Task<SupportItemView> SetSupportTagsAsync(Guid userId, Guid conversationId, IReadOnlyList<string?>? tags, CancellationToken cancellationToken)
    {
        await RequireSupportConversationAsync(userId, conversationId, cancellationToken, requireManage: true).ConfigureAwait(false);
        Conversation? updated = null;
        var changed = false;
        await MutateAsync(async () =>
        {
            var tracked = await store.FindAsync(conversationId, cancellationToken).ConfigureAwait(false) ?? throw new ResourceNotFoundException(NotFound);
            changed = tracked.SetSupportTags(tags);
            updated = tracked;
        }, cancellationToken).ConfigureAwait(false);

        if (changed)
        {
            await NotifyStaffAsync(updated!, cancellationToken).ConfigureAwait(false);
        }

        return await SupportItemAsync(userId, updated!, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The tags in use on the support cases the caller can see, most used first (for suggestions and filters).</summary>
    public async Task<IReadOnlyList<SupportTagUse>> ListSupportTagsAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var access = await RequireSupportAreaAsync(userId, organizationId, manage: false, cancellationToken).ConfigureAwait(false);
        var all = await store.ListWebsiteConversationsAsync(organizationId, null, int.MaxValue, cancellationToken).ConfigureAwait(false);
        var mine = access.CanReadAll ? null : await store.ListParticipationsAsync(userId, all.Select(c => c.Id).ToList(), cancellationToken).ConfigureAwait(false);
        return all
            .Where(c => mine is null || (access.CanReadParticipating && mine.GetValueOrDefault(c.Id) is { IsActive: true }))
            .SelectMany(c => c.Tags)
            .GroupBy(t => t, StringComparer.Ordinal)
            .Select(g => new SupportTagUse(g.Key, g.Count()))
            .OrderByDescending(t => t.Cases).ThenBy(t => t.Tag, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The organization's saved replies by title (everyone in the support area).</summary>
    public async Task<IReadOnlyList<SavedReply>> ListSavedRepliesAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireSupportAreaAsync(userId, organizationId, manage: false, cancellationToken).ConfigureAwait(false);
        return (await store.ListSavedRepliesAsync(organizationId, cancellationToken).ConfigureAwait(false))
            .OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Id).ToList();
    }

    public async Task<SavedReply> CreateSavedReplyAsync(Guid userId, Guid organizationId, string? title, string? body, CancellationToken cancellationToken)
    {
        await RequireSupportAreaAsync(userId, organizationId, manage: true, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        var reply = SavedReply.Create(Guid.CreateVersion7(now), organizationId, title, body, userId, now);
        if (await store.CountSavedRepliesAsync(organizationId, cancellationToken).ConfigureAwait(false) >= SavedReply.MaxPerOrganization)
        {
            throw new DomainRuleException("saved_replies_too_many", $"An organization may keep at most {SavedReply.MaxPerOrganization} saved replies.");
        }

        store.Add(reply);
        await SaveOrConflictAsync(cancellationToken).ConfigureAwait(false);
        return reply;
    }

    public async Task<SavedReply> UpdateSavedReplyAsync(Guid userId, Guid organizationId, Guid replyId, string? title, string? body, CancellationToken cancellationToken)
    {
        await RequireSupportAreaAsync(userId, organizationId, manage: true, cancellationToken).ConfigureAwait(false);
        var reply = await RequireSavedReplyAsync(organizationId, replyId, cancellationToken).ConfigureAwait(false);
        reply.Update(title, body, userId, time.GetUtcNow());
        await SaveOrConflictAsync(cancellationToken).ConfigureAwait(false);
        return reply;
    }

    public async Task DeleteSavedReplyAsync(Guid userId, Guid organizationId, Guid replyId, CancellationToken cancellationToken)
    {
        await RequireSupportAreaAsync(userId, organizationId, manage: true, cancellationToken).ConfigureAwait(false);
        store.Remove(await RequireSavedReplyAsync(organizationId, replyId, cancellationToken).ConfigureAwait(false));
        await SaveOrConflictAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<SavedReply> RequireSavedReplyAsync(Guid organizationId, Guid replyId, CancellationToken cancellationToken) =>
        await store.FindSavedReplyAsync(replyId, cancellationToken).ConfigureAwait(false) is { } reply && reply.OrganizationId == organizationId
            ? reply
            : throw new ResourceNotFoundException("saved_reply_not_found");

    /// <summary>
    /// The caller is in the organization's support area; with <paramref name="manage"/> they also
    /// manage all support cases (support agents and administrators, or the support.cases.manage permission).
    /// </summary>
    private async Task<SupportAccess> RequireSupportAreaAsync(Guid userId, Guid organizationId, bool manage, CancellationToken cancellationToken)
    {
        var membership = await organizations.FindMemberAsync(organizationId, userId, cancellationToken).ConfigureAwait(false);
        if (membership is not { IsActive: true })
        {
            throw new ResourceNotFoundException("organization_not_found");
        }

        var access = await GetSupportAccessAsync(userId, organizationId, membership, cancellationToken).ConfigureAwait(false);
        if (!access.CanEnter || (manage && !access.CanManageAll))
        {
            throw new ForbiddenException();
        }

        return access;
    }
}
