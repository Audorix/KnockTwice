using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.Application.Conversations;

/// <summary>
/// Partner rooms (Phase 76, ADR-040): private channels shared with guests. A host, always one of
/// the room's managers, is responsible for the room. Managers let guests in and out of their own
/// room; each guest has an end date per room. Access is refused from that moment, and a sweep then
/// ends the participation, so nothing that only looks at active participants keeps including them.
/// </summary>
public sealed partial class ConversationService
{
    /// <summary>History text of a guest whose access ran out.</summary>
    public const string AccessExpiredText = "access_expired";

    /// <summary>Whether the user manages the channel (false as well when they cannot see it).</summary>
    public async Task<bool> CanManageChannelAsync(Guid userId, Guid channelId, CancellationToken cancellationToken)
    {
        try
        {
            return (await RequireChannelAsync(userId, channelId, cancellationToken).ConfigureAwait(false)).CanManage;
        }
        catch (ResourceNotFoundException)
        {
            return false;
        }
    }

    /// <summary>The partner room, for someone who manages it.</summary>
    public async Task<Conversation> RequireManagedPartnerRoomAsync(Guid userId, Guid channelId, CancellationToken cancellationToken)
    {
        var channel = (await RequireManagedChannelAsync(userId, channelId, cancellationToken).ConfigureAwait(false)).Channel;
        RequirePartnerRoom(channel);
        return channel;
    }

    public static void RequirePartnerRoom(Conversation channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        if (!channel.IsPartnerRoom)
        {
            throw new ConflictException("partner_room_required");
        }
    }

    /// <summary>Makes someone in the room its host (managers). The host becomes a manager. Guests cannot be hosts.</summary>
    public async Task<ChannelDetailView> SetPartnerRoomHostAsync(Guid userId, Guid channelId, Guid hostUserId, CancellationToken cancellationToken)
    {
        await RequireManagedPartnerRoomAsync(userId, channelId, cancellationToken).ConfigureAwait(false);
        Conversation? updated = null;
        await MutateAsync(async () =>
        {
            updated = null;
            var room = await RequireChannelEntityAsync(channelId, cancellationToken).ConfigureAwait(false);
            var host = await RequireActiveParticipantAsync(channelId, hostUserId, cancellationToken).ConfigureAwait(false);
            if (host.IsGuest)
            {
                throw new ConflictException("guest_role_fixed");
            }

            if (room.HostUserId == hostUserId)
            {
                return;
            }

            MakeHost(room, host, userId);
            updated = room;
        }, cancellationToken).ConfigureAwait(false);

        if (updated is not null)
        {
            await NotifyParticipantsAsync(updated, "members", [], cancellationToken).ConfigureAwait(false);
        }

        return await GetChannelAsync(userId, channelId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Adds an accepted guest to the room (history from now), until the given date. A later date they already have is kept.</summary>
    public async Task AddGuestToChannelAsync(Guid inviterUserId, Guid channelId, Guid guestUserId, DateTimeOffset accessExpiresAtUtc, CancellationToken cancellationToken)
    {
        Conversation? updated = null;
        await MutateAsync(async () =>
        {
            var channel = await RequireChannelEntityAsync(channelId, cancellationToken).ConfigureAwait(false);
            var now = time.GetUtcNow();
            var previous = await store.FindParticipantAsync(channelId, guestUserId, cancellationToken).ConfigureAwait(false);
            if (previous is { IsActive: true, IsGuest: true } && !previous.IsActiveAt(now))
            {
                // Ran out and not swept yet: this is a new stay, with history from now.
                previous.Remove(now);
            }

            if (!await AddChannelParticipantAsync(channel, inviterUserId, guestUserId, accessExpiresAtUtc, cancellationToken).ConfigureAwait(false)
                && previous is { IsGuest: true, AccessExpiresAtUtc: { } end } && end < accessExpiresAtUtc)
            {
                previous.SetGuestAccess(accessExpiresAtUtc);
            }

            updated = channel;
        }, cancellationToken).ConfigureAwait(false);

        await NotifyParticipantsAsync(updated!, "members", [], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gives a guest a new access period in this room, counted from now (managers).</summary>
    public async Task<ChannelDetailView> SetGuestAccessAsync(Guid userId, Guid channelId, Guid guestUserId, int accessDays, CancellationToken cancellationToken)
    {
        var room = await RequireManagedPartnerRoomAsync(userId, channelId, cancellationToken).ConfigureAwait(false);
        if (!OrganizationGuest.AccessDayChoices.Contains(accessDays))
        {
            throw new RequestValidationException("accessDays", "access_days_invalid");
        }

        var now = time.GetUtcNow();
        var participant = await store.FindParticipantAsync(channelId, guestUserId, cancellationToken).ConfigureAwait(false);
        var guest = await organizations.FindGuestAsync(room.OrganizationId!.Value, guestUserId, cancellationToken).ConfigureAwait(false);
        if (participant is not { IsGuest: true } || !participant.IsActiveAt(now) || guest?.IsActiveAt(now) != true)
        {
            throw new ResourceNotFoundException("guest_not_found");
        }

        participant.SetGuestAccess(now.AddDays(accessDays));
        await SaveOrConflictAsync(cancellationToken).ConfigureAwait(false);
        await RefreshGuestAsync(room.OrganizationId!.Value, guestUserId, cancellationToken).ConfigureAwait(false);
        await NotifyParticipantsAsync(room, "members", [], cancellationToken).ConfigureAwait(false);
        return await GetChannelAsync(userId, channelId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Ends the participation of guests whose access to a room, or to the organization, is over.
    /// Returns how many were ended; call again while it returns <paramref name="limit"/>.
    /// </summary>
    public async Task<int> EndExpiredGuestAccessAsync(int limit, CancellationToken cancellationToken)
    {
        var expired = await store.ListExpiredGuestsAsync(limit, cancellationToken).ConfigureAwait(false);
        foreach (var (conversationId, guestUserId) in expired)
        {
            // Recorded as the guest leaving, with a text that says why.
            await RemoveFromConversationsAsync(guestUserId, [conversationId], guestUserId, cancellationToken, AccessExpiredText).ConfigureAwait(false);
        }

        return expired.Count;
    }

    /// <summary>
    /// The organization's guest record follows the guest's rooms: it lasts as long as the longest
    /// one and ends with the last.
    /// </summary>
    private async Task RefreshGuestAsync(Guid organizationId, Guid guestUserId, CancellationToken cancellationToken)
    {
        var guest = await organizations.FindGuestAsync(organizationId, guestUserId, cancellationToken).ConfigureAwait(false);
        if (guest is not { IsActive: true })
        {
            return;
        }

        var now = time.GetUtcNow();
        var latest = (await store.ListGuestRoomsAsync(organizationId, guestUserId, cancellationToken).ConfigureAwait(false))
            .Select(p => p.AccessExpiresAtUtc).Where(end => end > now).Max();
        if (latest is { } end)
        {
            guest.SetAccessExpiry(end);
        }
        else
        {
            guest.Revoke(now);
        }

        await SaveOrConflictAsync(cancellationToken).ConfigureAwait(false);
    }

    private void MakeHost(Conversation room, ConversationParticipant host, Guid actorUserId)
    {
        var now = time.GetUtcNow();
        if (host.Role < ParticipantRole.Administrator)
        {
            host.ChangeRole(ParticipantRole.Administrator);
        }

        room.SetHost(host.UserId);
        store.Add(ConversationEvent.Record(Guid.CreateVersion7(now), room, ConversationEventKind.HostChanged, actorUserId, host.UserId, null, now));
    }

    /// <summary>
    /// When the host leaves, the longest-standing manager takes over, or else the longest-standing
    /// member. With only guests left the room has no host until an administrator joins and takes it.
    /// </summary>
    private async Task ReplaceHostAsync(Conversation room, Guid leavingUserId, Guid actorUserId, CancellationToken cancellationToken)
    {
        if (!room.IsPartnerRoom || room.HostUserId != leavingUserId)
        {
            return;
        }

        var next = (await store.ListActiveParticipantsAsync(room.Id, cancellationToken).ConfigureAwait(false))
            .Where(p => p.UserId != leavingUserId && !p.IsGuest && p.IsActive)
            .OrderByDescending(p => p.Role).ThenBy(p => p.JoinedAtUtc).FirstOrDefault();
        if (next is null)
        {
            room.SetHost(null);
        }
        else
        {
            MakeHost(room, next, actorUserId);
        }
    }
}
