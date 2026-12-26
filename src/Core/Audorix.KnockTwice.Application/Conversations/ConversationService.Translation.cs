using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Domain.Conversations;

namespace Audorix.KnockTwice.Application.Conversations;

/// <summary>Phase 90: what translated support cases need from the case itself. For the team only.</summary>
public sealed partial class ConversationService
{
    private const int OriginalsShown = 500;

    /// <summary>The case, for somebody of the team who takes part in it. Customers and other chats: not found.</summary>
    public async Task<Conversation> RequireSupportCaseAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken)
    {
        var (conversation, me) = await RequireAccessAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        return conversation is { Type: ConversationType.Website, OrganizationId: not null } && !me.IsVisitor ? conversation : throw new ResourceNotFoundException(NotFound);
    }

    /// <summary>A recognized language never replaces one that is known.</summary>
    public async Task<string?> SetCustomerLanguageAsync(Guid userId, Guid conversationId, string language, bool recognized, CancellationToken cancellationToken)
    {
        await RequireSupportCaseAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        Conversation? updated = null;
        var changed = false;
        await MutateAsync(async () =>
        {
            updated = await store.FindAsync(conversationId, cancellationToken).ConfigureAwait(false) ?? throw new ResourceNotFoundException(NotFound);
            changed = !(recognized && updated.CustomerLanguage is not null) && updated.SetCustomerLanguage(language);
        }, cancellationToken).ConfigureAwait(false);
        if (changed)
        {
            await NotifyStaffAsync(updated!, cancellationToken).ConfigureAwait(false);
        }

        return updated!.CustomerLanguage;
    }

    /// <summary>What agents wrote before their replies were translated: the newest ones.</summary>
    public async Task<IReadOnlyList<(Guid MessageId, string Text)>> ListOriginalRepliesAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken)
    {
        await RequireSupportCaseAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        return await store.ListOriginalRepliesAsync(conversationId, OriginalsShown, cancellationToken).ConfigureAwait(false);
    }
}
