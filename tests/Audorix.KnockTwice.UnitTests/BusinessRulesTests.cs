using Audorix.KnockTwice.Domain;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.UnitTests;

/// <summary>Domain rules of Phase 11: channels, guests, teams, support state and organization settings.</summary>
public sealed class BusinessRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Org = Guid.NewGuid();
    private static readonly Guid Ws = Guid.NewGuid();
    private static readonly Guid Ana = Guid.NewGuid();

    [Fact]
    public void Channel_names_are_unique_per_workspace_ignoring_case_and_follow_renames()
    {
        var channel = Conversation.CreateChannel(Guid.NewGuid(), Org, Ws, "  Sales  ", ChannelVisibility.Public, Ana, Now);
        Assert.Equal(("Sales", Conversation.ChannelKeyFor(Ws, "SALES")), (channel.Title, channel.ChannelKey));
        Assert.NotEqual(channel.ChannelKey, Conversation.ChannelKeyFor(Guid.NewGuid(), "Sales"));

        channel.Rename("Sales EMEA");
        Assert.Equal(Conversation.ChannelKeyFor(Ws, "sales emea"), channel.ChannelKey);
        Assert.Equal("channel_name_too_long", Assert.Throws<DomainRuleException>(() => channel.Rename(new string('x', 81))).Code);
        Assert.Equal("not_a_group", Assert.Throws<DomainRuleException>(channel.RequireGroup).Code);
    }

    [Fact]
    public void Visibility_and_support_state_belong_to_their_conversation_types()
    {
        var group = Conversation.CreateGroup(Guid.NewGuid(), ConversationScope.Organization, Org, "Team", Ana, Now);
        Assert.Equal("not_a_channel", Assert.Throws<DomainRuleException>(() => group.SetVisibility(ChannelVisibility.Private)).Code);
        Assert.Equal("not_a_support_conversation", Assert.Throws<DomainRuleException>(() => group.Assign(Ana)).Code);

        var website = Conversation.CreateWebsite(Guid.NewGuid(), Org, Guid.NewGuid(), "Visitor", Guid.NewGuid(), Now);
        Assert.Equal(SupportStatus.Open, website.SupportStatus);
        Assert.True(website.Assign(Ana));
        Assert.False(website.Assign(Ana));
        Assert.True(website.SetSupportStatus(SupportStatus.Closed));
        Assert.False(website.SetSupportStatus(SupportStatus.Closed));
    }

    [Fact]
    public void Guests_are_plain_members_of_a_channel_and_can_come_back_as_members()
    {
        var guest = ConversationParticipant.JoinGuest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3, Now);
        Assert.True(guest.IsGuest);
        Assert.False(guest.Can(ConversationPermission.ManageMembers));
        Assert.Equal("guest_role_fixed", Assert.Throws<DomainRuleException>(() => guest.ChangeRole(ParticipantRole.Administrator)).Code);

        guest.Leave(Now);
        guest.Rejoin(ParticipantRole.Member, 9, Now);
        Assert.False(guest.IsGuest);
        guest.Leave(Now);
        Assert.Throws<DomainRuleException>(() => guest.Rejoin(ParticipantRole.Administrator, 12, Now, asGuest: true));
    }

    [Fact]
    public void Team_members_must_be_active_members_of_the_teams_workspace()
    {
        var workspace = Workspace.Create(Ws, Org, "General", Now);
        var team = Team.Create(Guid.NewGuid(), workspace, "Support", "First line", Now);
        var membership = OrganizationMember.Join(Guid.NewGuid(), Org, Ana, OrganizationRole.Member, Now);
        var inWorkspace = WorkspaceMember.Join(Guid.NewGuid(), workspace, membership, WorkspaceRole.Member, Now);
        Assert.Equal(TeamRole.Manager, TeamMember.Join(Guid.NewGuid(), team, inWorkspace, TeamRole.Manager, Now).Role);

        var other = WorkspaceMember.Join(Guid.NewGuid(), Workspace.Create(Guid.NewGuid(), Org, "Other", Now), membership, WorkspaceRole.Member, Now);
        Assert.Equal("not_workspace_member", Assert.Throws<DomainRuleException>(() => TeamMember.Join(Guid.NewGuid(), team, other, TeamRole.Member, Now)).Code);
        inWorkspace.Revoke(Now);
        Assert.Equal("not_workspace_member", Assert.Throws<DomainRuleException>(() => TeamMember.Join(Guid.NewGuid(), team, inWorkspace, TeamRole.Member, Now)).Code);
    }

    [Fact]
    public void Organization_settings_and_support_agents()
    {
        var organization = Organization.Create(Org, "Acme", Ana, Now);
        Assert.Equal((true, ChannelCreationPolicy.Members), (organization.GuestsEnabled, organization.ChannelCreation));
        organization.Configure(false, null, null, Now);
        Assert.Equal((false, ChannelCreationPolicy.Members), (organization.GuestsEnabled, organization.ChannelCreation));
        organization.Configure(null, ChannelCreationPolicy.Administrators, null, Now);
        Assert.Equal((false, ChannelCreationPolicy.Administrators), (organization.GuestsEnabled, organization.ChannelCreation));

        var member = OrganizationMember.Join(Guid.NewGuid(), Org, Ana, OrganizationRole.Member, Now);
        member.SetSupportAgent(true);
        Assert.True(member.IsSupportAgent);
        member.Revoke(Now);
        Assert.False(member.IsSupportAgent);
        Assert.Throws<DomainRuleException>(() => member.SetSupportAgent(true));
    }

    [Fact]
    public void Support_availability_starts_offline_capacity_is_bounded_and_losing_the_role_goes_offline()
    {
        var member = OrganizationMember.Join(Guid.NewGuid(), Org, Ana, OrganizationRole.Member, Now);
        member.SetSupportAgent(true);
        Assert.Equal((SupportAvailability.Offline, OrganizationMember.DefaultSupportCapacity), (member.SupportAvailability, member.SupportCapacity));

        Assert.True(member.SetSupportAvailability(SupportAvailability.Available));
        Assert.False(member.SetSupportAvailability(SupportAvailability.Available));
        Assert.Throws<DomainRuleException>(() => member.SetSupportAvailability((SupportAvailability)42));

        member.SetSupportCapacity(1);
        member.SetSupportCapacity(OrganizationMember.MaxSupportCapacity);
        Assert.Equal("support_capacity_invalid", Assert.Throws<DomainRuleException>(() => member.SetSupportCapacity(0)).Code);
        Assert.Equal("support_capacity_invalid", Assert.Throws<DomainRuleException>(() => member.SetSupportCapacity(OrganizationMember.MaxSupportCapacity + 1)).Code);

        member.SetSupportAgent(false);
        Assert.Equal(SupportAvailability.Offline, member.SupportAvailability);
        member.SetSupportAgent(true);
        member.SetSupportAvailability(SupportAvailability.Away);
        member.Revoke(Now);
        Assert.Equal(SupportAvailability.Offline, member.SupportAvailability);
    }

    [Fact]
    public void Routing_takes_available_agents_below_capacity_and_records_each_routed_conversation()
    {
        var member = OrganizationMember.Join(Guid.NewGuid(), Org, Ana, OrganizationRole.Member, Now);
        member.SetSupportAgent(true);
        member.SetSupportCapacity(2);
        Assert.False(member.CanTakeRoutedConversation(0)); // offline until they opt in

        member.SetSupportAvailability(SupportAvailability.Available);
        Assert.True(member.CanTakeRoutedConversation(1));
        Assert.False(member.CanTakeRoutedConversation(2));
        member.SetSupportAvailability(SupportAvailability.Away);
        Assert.False(member.CanTakeRoutedConversation(0));

        // The last-routed marker only moves forward, even for two conversations in the same tick.
        Assert.Equal(0, member.SupportLastRoutedTicks);
        member.RecordRoutedConversation(Now);
        Assert.Equal(Now.UtcTicks, member.SupportLastRoutedTicks);
        member.RecordRoutedConversation(Now);
        Assert.Equal(Now.UtcTicks + 1, member.SupportLastRoutedTicks);

        member.SetSupportAvailability(SupportAvailability.Available);
        member.Revoke(Now);
        Assert.False(member.CanTakeRoutedConversation(0));
    }

    [Fact]
    public void A_personal_archive_and_a_pin_exclude_each_other_and_rejoining_starts_unarchived()
    {
        var me = ConversationParticipant.Join(Guid.NewGuid(), Guid.NewGuid(), Ana, ParticipantRole.Member, 1, Now);
        me.SetPinned(true, Now);
        me.SetArchived(true, Now);
        me.SetArchived(true, Now.AddDays(1));
        Assert.Equal((null, (DateTimeOffset?)Now), (me.PinnedAtUtc, me.ArchivedAtUtc));
        me.SetPinned(true, Now);
        Assert.Null(me.ArchivedAtUtc);

        me.SetArchived(true, Now);
        me.Leave(Now);
        me.Rejoin(ParticipantRole.Member, 5, Now);
        Assert.Null(me.ArchivedAtUtc);
    }

    [Fact]
    public void Guest_invitations_expire_and_answer_once()
    {
        var invitation = GuestInvitation.Create(Guid.NewGuid(), Org, Guid.NewGuid(), " Gina@Partner.example ", Ana, Now);
        Assert.Equal("GINA@PARTNER.EXAMPLE", invitation.NormalizedEmail);
        Assert.False(invitation.IsOpen(Now + GuestInvitation.Lifetime));
        invitation.Accept(Now);
        Assert.Equal("invitation_not_open", Assert.Throws<DomainRuleException>(() => invitation.Decline(Now)).Code);
        Assert.Equal("email_invalid", Assert.Throws<DomainRuleException>(() => GuestInvitation.Create(Guid.NewGuid(), Org, Guid.NewGuid(), "nope", Ana, Now)).Code);
    }

    [Fact]
    public void Guest_access_expires_after_ninety_days_and_reactivation_renews_the_window()
    {
        var guest = OrganizationGuest.Join(Guid.NewGuid(), Org, Guid.NewGuid(), Ana, Now);

        Assert.Equal(Now + OrganizationGuest.AccessLifetime, guest.AccessExpiresAtUtc);
        Assert.True(guest.IsActiveAt(guest.AccessExpiresAtUtc.AddTicks(-1)));
        Assert.False(guest.IsActiveAt(guest.AccessExpiresAtUtc));

        var renewedAt = Now.AddDays(30);
        guest.Reactivate(Guid.NewGuid(), renewedAt);
        Assert.True(guest.IsActiveAt(renewedAt));
        Assert.Equal(renewedAt + OrganizationGuest.AccessLifetime, guest.AccessExpiresAtUtc);

        // A shorter stay in another room does not cut the longer one (Phase 76).
        guest.Reactivate(Ana, renewedAt, renewedAt.AddDays(7));
        Assert.Equal(renewedAt + OrganizationGuest.AccessLifetime, guest.AccessExpiresAtUtc);
    }

    [Fact]
    public void Partner_rooms_are_private_with_a_host_and_guests_have_an_end_date_per_room()
    {
        var room = Conversation.CreateChannel(Guid.NewGuid(), Org, Ws, "Launch", ChannelVisibility.Public, Ana, Now, partnerRoom: true);
        Assert.Equal((ChannelVisibility.Private, true, (Guid?)Ana), (room.Visibility!.Value, room.IsPartnerRoom, room.HostUserId));
        Assert.Equal("partner_room_private", Assert.Throws<DomainRuleException>(() => room.SetVisibility(ChannelVisibility.Public)).Code);
        var channel = Conversation.CreateChannel(Guid.NewGuid(), Org, Ws, "General", ChannelVisibility.Public, Ana, Now);
        Assert.Equal("partner_room_required", Assert.Throws<DomainRuleException>(() => channel.SetHost(Ana)).Code);

        var guest = ConversationParticipant.JoinGuest(Guid.NewGuid(), room.Id, Guid.NewGuid(), 3, Now, Now.AddDays(7));
        Assert.True(guest.IsActiveAt(Now.AddDays(7).AddTicks(-1)));
        Assert.False(guest.IsActiveAt(Now.AddDays(7)));
        guest.Leave(Now);
        guest.Rejoin(ParticipantRole.Member, 9, Now);
        Assert.Null(guest.AccessExpiresAtUtc);
        Assert.Throws<DomainRuleException>(() => guest.SetGuestAccess(Now.AddDays(7)));

        Assert.Equal("access_days_invalid", Assert.Throws<DomainRuleException>(
            () => GuestInvitation.Create(Guid.NewGuid(), Org, room.Id, "gina@partner.example", Ana, Now, 8)).Code);
    }
}
