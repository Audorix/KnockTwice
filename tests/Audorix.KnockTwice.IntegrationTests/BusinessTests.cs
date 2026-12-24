using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Audorix.KnockTwice.Application.Conversations;
using Audorix.KnockTwice.Application.Notifications;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Audorix.KnockTwice.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>
/// Business communication (Phase 11, owner decisions of 2026-11-23): public and private channels in
/// workspaces with history from the join; teams as member groups; channel-scoped guests; support
/// agents with an inbox of website conversations; organization-specific configuration.
/// </summary>
public sealed class BusinessTests
{
    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Channels_follow_workspace_membership_and_visibility(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, _) = await SignedInAsync(api, "carl@example.org", "Carl");
        var (dan, danId) = await SignedInAsync(api, "dan@example.org", "Dan");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = carl;
        using var _4 = dan;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"), (carl, "carl@example.org"), (dan, "dan@example.org"));
        var ws = await DefaultWorkspaceAsync(ana, org);
        await AddToWorkspaceAsync(ana, org, ws, benId, danId);
        var channels = $"/api/v1/organizations/{org}/workspaces/{ws}/channels";

        // A workspace member creates a public channel and posts before Dan joins.
        var sales = await CreateChannelAsync(ben, channels, new { name = "sales", visibility = "public" });
        var salesId = sales.GetProperty("channel").GetProperty("id").GetGuid();
        Assert.Equal(("manager", true), (sales.GetProperty("channel").GetProperty("myRole").GetString(), sales.GetProperty("channel").GetProperty("canManage").GetBoolean()));
        AssertStatus(HttpStatusCode.Created, await ben.PostAsync($"/api/v1/conversations/{salesId}/messages", new { clientMessageId = "b1", body = "Before Dan" }));
        Assert.Equal("channel_name_taken", await ErrorCodeAsync(await ben.PostAsync(channels, new { name = "Sales" })));

        // Carl is in the organization but not the workspace: no channels at all.
        Assert.Equal("workspace_not_found", await ErrorCodeAsync(await carl.GetAsync(channels)));
        Assert.Equal("channel_not_found", await ErrorCodeAsync(await carl.GetAsync($"/api/v1/channels/{salesId}")));
        Assert.Equal("channel_not_found", await ErrorCodeAsync(await carl.PostAsync($"/api/v1/channels/{salesId}/join")));

        // A private channel is invisible to workspace members outside it, but organization owners see it.
        var leads = await CreateChannelAsync(ana, channels, new { name = "leads", visibility = "private", userIds = new[] { benId } });
        var leadsId = leads.GetProperty("channel").GetProperty("id").GetGuid();
        Assert.Equal(["leads", "sales"], (await JsonAsync(await ana.GetAsync(channels))).EnumerateArray().Select(c => c.GetProperty("name").GetString()));
        Assert.Equal(["sales"], (await JsonAsync(await dan.GetAsync(channels))).EnumerateArray().Select(c => c.GetProperty("name").GetString()));
        Assert.Equal("channel_not_found", await ErrorCodeAsync(await dan.GetAsync($"/api/v1/channels/{leadsId}")));
        Assert.Equal("channel_not_found", await ErrorCodeAsync(await dan.PostAsync($"/api/v1/channels/{leadsId}/join")));

        // Dan joins the public channel; history starts at his join.
        var joined = await JsonAsync(await dan.PostAsync($"/api/v1/channels/{salesId}/join"));
        Assert.Equal(("member", 2), (joined.GetProperty("channel").GetProperty("myRole").GetString(), joined.GetProperty("channel").GetProperty("memberCount").GetInt32()));
        var history = await JsonAsync(await dan.GetAsync($"/api/v1/conversations/{salesId}/history"));
        Assert.DoesNotContain(history.GetProperty("items").EnumerateArray(), i => i.GetProperty("body").ValueKind == JsonValueKind.String && i.GetProperty("body").GetString() == "Before Dan");
        var summary = (await JsonAsync(await dan.GetAsync("/api/v1/conversations"))).EnumerateArray().Single();
        Assert.Equal(("channel", "public", ws), (summary.GetProperty("type").GetString(), summary.GetProperty("visibility").GetString(), summary.GetProperty("workspaceId").GetGuid()));

        // Members cannot manage; the channel manager moderates messages.
        Assert.Equal(HttpStatusCode.Forbidden, (await dan.SendAsync(HttpMethod.Put, $"/api/v1/channels/{salesId}", new { name = "mine" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await dan.PostAsync($"/api/v1/channels/{salesId}/members", new { userIds = new[] { benId } })).StatusCode);
        var danMessage = await JsonAsync(await dan.PostAsync($"/api/v1/conversations/{salesId}/messages", new { clientMessageId = "d1", body = "Spam" }));
        AssertStatus(HttpStatusCode.NoContent, await ben.SendAsync(HttpMethod.Delete, $"/api/v1/conversations/{salesId}/messages/{danMessage.GetProperty("id").GetGuid()}"));

        // Workspace administrators manage every channel, even private ones they are not in.
        var renamed = await JsonAsync(await ana.SendAsync(HttpMethod.Put, $"/api/v1/channels/{salesId}", new { name = "sales-emea", visibility = "private" }));
        Assert.Equal(("sales-emea", "private"), (renamed.GetProperty("channel").GetProperty("name").GetString(), renamed.GetProperty("channel").GetProperty("visibility").GetString()));

        // Leaving the workspace ends its channels.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/organizations/{org}/workspaces/{ws}/members/{danId}"));
        Assert.Equal("conversation_not_found", await ErrorCodeAsync(await dan.GetAsync($"/api/v1/conversations/{salesId}/history")));
        Assert.Empty((await JsonAsync(await dan.GetAsync("/api/v1/conversations"))).EnumerateArray());

        // Organization configuration applies to its own organization only.
        var settings = await JsonAsync(await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/settings", new { channelCreation = "administrators" }));
        Assert.Equal("administrators", settings.GetProperty("channelCreation").GetString());
        Assert.Equal("channel_creation_restricted", await ErrorCodeAsync(await ben.PostAsync(channels, new { name = "ideas" })));
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/settings", new { channelCreation = "members" })).StatusCode);
        var benOrg = (await JsonAsync(await ben.PostAsync("/api/v1/organizations", new { name = "Ben Co" }))).GetProperty("id").GetGuid();
        var benWs = await DefaultWorkspaceAsync(ben, benOrg);
        Assert.Equal("members", (await JsonAsync(await ben.GetAsync($"/api/v1/organizations/{benOrg}"))).GetProperty("channelCreation").GetString());
        await CreateChannelAsync(ben, $"/api/v1/organizations/{benOrg}/workspaces/{benWs}/channels", new { name = "ideas" });
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Workspace_channel_permissions_override_legacy_policy_and_channel_manager_roles(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (owner, _) = await SignedInAsync(api, "owner@example.org", "Owner");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (dana, danaId) = await SignedInAsync(api, "dana@example.org", "Dana");
        using var _1 = owner;
        using var _2 = ben;
        using var _3 = dana;
        var orgId = await CreateOrganizationAsync(owner, (ben, "ben@example.org"), (dana, "dana@example.org"));
        var workspaceId = await DefaultWorkspaceAsync(owner, orgId);
        await AddToWorkspaceAsync(owner, orgId, workspaceId, benId, danaId);
        var channels = $"/api/v1/organizations/{orgId}/workspaces/{workspaceId}/channels";
        var access = $"/api/v1/organizations/{orgId}/workspaces/{workspaceId}/access-control";
        AssertStatus(HttpStatusCode.OK, await owner.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{orgId}/settings", new { channelCreation = "administrators" }));
        Assert.Equal("channel_creation_restricted", await ErrorCodeAsync(await ben.PostAsync(channels, new { name = "blocked-before-config" })));

        async Task<(Guid Role, Guid Group)> CreateWorkspaceRole(string roleName, string effect, string permission)
        {
            var roleResponse = await owner.PostAsync($"{access}/roles", new { name = roleName, permissions = new[] { new { key = permission, effect } } });
            AssertStatus(HttpStatusCode.Created, roleResponse);
            var roleId = (await JsonAsync(roleResponse)).GetProperty("id").GetGuid();
            var groupResponse = await owner.PostAsync($"{access}/groups", new { name = $"{roleName} group", description = "" });
            AssertStatus(HttpStatusCode.Created, groupResponse);
            var groupId = (await JsonAsync(groupResponse)).GetProperty("id").GetGuid();
            AssertStatus(HttpStatusCode.OK, await owner.PostAsync($"{access}/roles/{roleId}/groups/{groupId}"));
            return (roleId, groupId);
        }

        var (_, createGroup) = await CreateWorkspaceRole("Channel creators", "allow", "channels.create");
        AssertStatus(HttpStatusCode.OK, await owner.PostAsync($"{access}/groups/{createGroup}/members/{benId}"));
        var created = await JsonAsync(await ben.PostAsync(channels, new { name = "permitted-by-group" }));
        var channelId = created.GetProperty("channel").GetProperty("id").GetGuid();

        var (_, manageGroup) = await CreateWorkspaceRole("Channel managers", "allow", "channels.manage");
        AssertStatus(HttpStatusCode.OK, await owner.PostAsync($"{access}/groups/{manageGroup}/members/{danaId}"));
        AssertStatus(HttpStatusCode.OK, await owner.PostAsync($"{access}/groups/{manageGroup}/members/{benId}"));
        var managed = await JsonAsync(await dana.SendAsync(HttpMethod.Put, $"/api/v1/channels/{channelId}", new { name = "managed-by-group" }));
        Assert.Equal("managed-by-group", managed.GetProperty("channel").GetProperty("name").GetString());

        var (denyRole, denyGroup) = await CreateWorkspaceRole("Channel manager restriction", "deny", "channels.manage");
        AssertStatus(HttpStatusCode.OK, await owner.PostAsync($"{access}/groups/{denyGroup}/members/{benId}"));
        AssertStatus(HttpStatusCode.OK, await owner.PostAsync($"{access}/roles/{denyRole}/groups/{denyGroup}"));
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.SendAsync(HttpMethod.Put, $"/api/v1/channels/{channelId}", new { name = "denied" })).StatusCode);

        // The workspace access boundary prevents policies from granting privileges in another workspace.
        var otherWorkspaceId = (await JsonAsync(await owner.PostAsync($"/api/v1/organizations/{orgId}/workspaces", new { name = "Other" }))).GetProperty("id").GetGuid();
        await AddToWorkspaceAsync(owner, orgId, otherWorkspaceId, benId);
        Assert.Equal("channel_creation_restricted", await ErrorCodeAsync(await ben.PostAsync($"/api/v1/organizations/{orgId}/workspaces/{otherWorkspaceId}/channels", new { name = "out-of-scope" })));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Managers_archive_a_channel_read_only_and_restore_it(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (dan, danId) = await SignedInAsync(api, "dan@example.org", "Dan");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = dan;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"), (dan, "dan@example.org"));
        var ws = await DefaultWorkspaceAsync(ana, org);
        await AddToWorkspaceAsync(ana, org, ws, benId, danId);
        var channels = $"/api/v1/organizations/{org}/workspaces/{ws}/channels";
        var id = (await CreateChannelAsync(ben, channels, new { name = "launch", visibility = "public" })).GetProperty("channel").GetProperty("id").GetGuid();
        var message = await JsonAsync(await ben.PostAsync($"/api/v1/conversations/{id}/messages", new { clientMessageId = "b1", body = "Done!" }));
        var messageId = message.GetProperty("id").GetGuid();

        // Only managers archive.
        Assert.Equal(HttpStatusCode.NotFound, (await dan.SendAsync(HttpMethod.Put, $"/api/v1/channels/{Guid.NewGuid()}/archived", new { archived = true })).StatusCode);
        AssertStatus(HttpStatusCode.OK, await dan.PostAsync($"/api/v1/channels/{id}/join"));
        Assert.Equal(HttpStatusCode.Forbidden, (await dan.SendAsync(HttpMethod.Put, $"/api/v1/channels/{id}/archived", new { archived = true })).StatusCode);
        var archived = await JsonAsync(await ben.SendAsync(HttpMethod.Put, $"/api/v1/channels/{id}/archived", new { archived = true }));
        Assert.Equal(JsonValueKind.String, archived.GetProperty("channel").GetProperty("archivedAtUtc").ValueKind);
        AssertStatus(HttpStatusCode.OK, await ben.SendAsync(HttpMethod.Put, $"/api/v1/channels/{id}/archived", new { archived = true })); // no change

        // Read-only: history stays, no posting, editing, reacting, joining or adding.
        var history = (await JsonAsync(await dan.GetAsync($"/api/v1/conversations/{id}/history"))).GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(history, i => i.GetProperty("kind").GetString() == "archived" && i.GetProperty("text").GetString() == "archived");
        Assert.Equal("channel_archived", await ErrorCodeAsync(await dan.PostAsync($"/api/v1/conversations/{id}/messages", new { clientMessageId = "d1", body = "Hi" })));
        Assert.Equal("channel_archived", await ErrorCodeAsync(await ben.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{id}/messages/{messageId}", new { body = "Edited" })));
        Assert.Equal("channel_archived", await ErrorCodeAsync(await dan.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{id}/messages/{messageId}/reactions", new { emoji = "👍", reacted = true })));
        AssertStatus(HttpStatusCode.NoContent, await dan.PostAsync($"/api/v1/channels/{id}/leave"));
        Assert.Equal("channel_archived", await ErrorCodeAsync(await dan.PostAsync($"/api/v1/channels/{id}/join")));
        Assert.Equal("channel_archived", await ErrorCodeAsync(await ben.PostAsync($"/api/v1/channels/{id}/members", new { userIds = new[] { danId } })));
        var listed = (await JsonAsync(await ana.GetAsync(channels))).EnumerateArray().Single();
        Assert.Equal(JsonValueKind.String, listed.GetProperty("archivedAtUtc").ValueKind);
        var summary = (await JsonAsync(await ben.GetAsync("/api/v1/conversations"))).EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == id);
        Assert.Equal(JsonValueKind.String, summary.GetProperty("archivedAtUtc").ValueKind);

        // Restored: everything works again.
        var restored = await JsonAsync(await ana.SendAsync(HttpMethod.Put, $"/api/v1/channels/{id}/archived", new { archived = false }));
        Assert.Equal(JsonValueKind.Null, restored.GetProperty("channel").GetProperty("archivedAtUtc").ValueKind);
        AssertStatus(HttpStatusCode.OK, await dan.PostAsync($"/api/v1/channels/{id}/join"));
        AssertStatus(HttpStatusCode.Created, await dan.PostAsync($"/api/v1/conversations/{id}/messages", new { clientMessageId = "d2", body = "Back" }));
    }

    [Fact]
    public async Task Teams_bring_their_members_into_linked_channels_but_grant_no_administration()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (dan, danId) = await SignedInAsync(api, "dan@example.org", "Dan");
        var (eve, eveId) = await SignedInAsync(api, "eve@example.org", "Eve");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = dan;
        using var _4 = eve;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"), (dan, "dan@example.org"), (eve, "eve@example.org"));
        var ws = await DefaultWorkspaceAsync(ana, org);
        await AddToWorkspaceAsync(ana, org, ws, benId, danId);
        var teams = $"/api/v1/organizations/{org}/workspaces/{ws}/teams";

        Assert.Equal(HttpStatusCode.Forbidden, (await ben.PostAsync(teams, new { name = "Support" })).StatusCode);
        var team = await JsonAsync(await ana.PostAsync(teams, new { name = "Support", description = "First line" }));
        var teamId = team.GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{teams}/{teamId}/members", new { userId = benId, role = "manager" }));

        // The team manager manages the team's members; only workspace members can join.
        AssertStatus(HttpStatusCode.OK, await ben.PostAsync($"{teams}/{teamId}/members", new { userId = danId }));
        Assert.Contains("not_workspace_member", await (await ben.PostAsync($"{teams}/{teamId}/members", new { userId = eveId })).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // A channel created with the team gets its members; later team members follow.
        var help = await CreateChannelAsync(ana, $"/api/v1/organizations/{org}/workspaces/{ws}/channels",
            new { name = "help", visibility = "private", teamIds = new[] { teamId } });
        var helpId = help.GetProperty("channel").GetProperty("id").GetGuid();
        Assert.Equal(["Support"], help.GetProperty("channel").GetProperty("teams").EnumerateArray().Select(t => t.GetProperty("name").GetString()));
        Assert.Equal(3, help.GetProperty("channel").GetProperty("memberCount").GetInt32());

        await AddToWorkspaceAsync(ana, org, ws, eveId);
        AssertStatus(HttpStatusCode.OK, await ben.PostAsync($"{teams}/{teamId}/members", new { userId = eveId }));
        var detail = await JsonAsync(await eve.GetAsync($"/api/v1/channels/{helpId}"));
        Assert.Equal("member", detail.GetProperty("channel").GetProperty("myRole").GetString());

        // Managing a team does not make Ben a channel manager.
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.SendAsync(HttpMethod.Put, $"/api/v1/channels/{helpId}", new { name = "ours" })).StatusCode);

        // Leaving the team keeps the channel; unlinking stops new members from joining.
        AssertStatus(HttpStatusCode.NoContent, await dan.SendAsync(HttpMethod.Delete, $"{teams}/{teamId}/members/{danId}"));
        AssertStatus(HttpStatusCode.OK, await dan.GetAsync($"/api/v1/conversations/{helpId}/history"));
        var unlinked = await JsonAsync(await ana.SendAsync(HttpMethod.Delete, $"/api/v1/channels/{helpId}/teams/{teamId}"));
        Assert.Empty(unlinked.GetProperty("channel").GetProperty("teams").EnumerateArray());
        AssertStatus(HttpStatusCode.OK, await ben.PostAsync($"{teams}/{teamId}/members", new { userId = danId }));
        Assert.Equal(4, (await JsonAsync(await ana.GetAsync($"/api/v1/channels/{helpId}"))).GetProperty("channel").GetProperty("memberCount").GetInt32());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Guests_see_only_the_channels_they_were_invited_to(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (gina, _) = await SignedInAsync(api, "gina@partner.example", "Gina");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = gina;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var ws = await DefaultWorkspaceAsync(ana, org);
        await AddToWorkspaceAsync(ana, org, ws, benId);
        var channels = $"/api/v1/organizations/{org}/workspaces/{ws}/channels";
        var partners = (await CreateChannelAsync(ana, channels, new { name = "partners", partnerRoom = true, userIds = new[] { benId } }))
            .GetProperty("channel").GetProperty("id").GetGuid();
        var general = (await CreateChannelAsync(ana, channels, new { name = "general", visibility = "public" })).GetProperty("channel").GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{partners}/messages", new { clientMessageId = "a0", body = "Internal note" }));

        // Only those who manage members invite; the invitee accepts.
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.PostAsync($"/api/v1/organizations/{org}/guests/invitations", new { channelId = partners, email = "gina@partner.example" })).StatusCode);
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/organizations/{org}/guests/invitations", new { channelId = partners, email = "gina@partner.example" }));
        var mine = (await JsonAsync(await gina.GetAsync("/api/v1/guest-invitations"))).EnumerateArray().Single();
        Assert.Equal(("Acme", "partners"), (mine.GetProperty("organizationName").GetString(), mine.GetProperty("channelName").GetString()));
        var invitationExpiresAt = mine.GetProperty("expiresAtUtc").GetDateTimeOffset();
        Assert.InRange(invitationExpiresAt, DateTimeOffset.UtcNow.AddDays(13), DateTimeOffset.UtcNow.AddDays(15));
        var accepted = await JsonAsync(await gina.PostAsync($"/api/v1/guest-invitations/{mine.GetProperty("id").GetGuid()}/accept"));
        Assert.Equal(partners, accepted.GetProperty("conversationId").GetGuid());

        // The guest takes part in that channel (history from the join) ...
        var list = (await JsonAsync(await gina.GetAsync("/api/v1/conversations"))).EnumerateArray().Single();
        Assert.Equal(("channel", "guest", "Acme"), (list.GetProperty("type").GetString(), list.GetProperty("myRole").GetString(), list.GetProperty("organizationName").GetString()));
        Assert.DoesNotContain("Internal note", await (await gina.GetAsync($"/api/v1/conversations/{partners}/history")).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        AssertStatus(HttpStatusCode.Created, await gina.PostAsync($"/api/v1/conversations/{partners}/messages", new { clientMessageId = "g1", body = "Hello from Partner" }));
        var members = await JsonAsync(await ana.GetAsync($"/api/v1/channels/{partners}"));
        Assert.Contains(members.GetProperty("members").EnumerateArray(), m => m.GetProperty("user").GetProperty("displayName").GetString() == "Gina" && m.GetProperty("role").GetString() == "guest");

        // ... and nothing else of the organization.
        Assert.Equal("organization_not_found", await ErrorCodeAsync(await gina.GetAsync($"/api/v1/organizations/{org}/members")));
        Assert.Equal("workspace_not_found", await ErrorCodeAsync(await gina.GetAsync(channels)));
        Assert.Equal("channel_not_found", await ErrorCodeAsync(await gina.GetAsync($"/api/v1/channels/{general}")));
        Assert.Equal("organization_not_found", await ErrorCodeAsync(await gina.PostAsync("/api/v1/conversations/direct", new { userId = anaId, organizationId = org })));
        Assert.Equal(HttpStatusCode.Forbidden, (await gina.PostAsync($"/api/v1/channels/{partners}/members", new { userIds = new[] { benId } })).StatusCode);
        Assert.DoesNotContain("Gina", await (await ana.GetAsync($"/api/v1/organizations/{org}/members")).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // Switching guests off suspends them; switching back restores access.
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/settings", new { guestsEnabled = false }));
        Assert.Equal("conversation_not_found", await ErrorCodeAsync(await gina.GetAsync($"/api/v1/conversations/{partners}/history")));
        Assert.Empty((await JsonAsync(await gina.GetAsync("/api/v1/conversations"))).EnumerateArray());
        Assert.Equal("guests_disabled", await ErrorCodeAsync(await ana.PostAsync($"/api/v1/organizations/{org}/guests/invitations", new { channelId = partners, email = "x@partner.example" })));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/settings", new { guestsEnabled = true }));
        AssertStatus(HttpStatusCode.OK, await gina.GetAsync($"/api/v1/conversations/{partners}/history"));

        // Guests are invited only to partner rooms (Phase 76). Members join as members, not guests.
        Assert.Equal("partner_room_required", await ErrorCodeAsync(await ana.PostAsync($"/api/v1/organizations/{org}/guests/invitations", new { channelId = general, email = "ben@example.org" })));
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/organizations/{org}/guests/invitations", new { channelId = partners, email = "ben@example.org" }));
        var benInvite = (await JsonAsync(await ben.GetAsync("/api/v1/guest-invitations"))).EnumerateArray().Single().GetProperty("id").GetGuid();
        Assert.Equal("already_member", await ErrorCodeAsync(await ben.PostAsync($"/api/v1/guest-invitations/{benInvite}/accept")));

        // Removing the guest ends their channels.
        var guests = (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}/guests"))).EnumerateArray().Single();
        Assert.InRange(guests.GetProperty("accessExpiresAtUtc").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddDays(89), DateTimeOffset.UtcNow.AddDays(91));
        Assert.Equal(["partners"], guests.GetProperty("channels").EnumerateArray().Select(c => c.GetProperty("name").GetString()));
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/organizations/{org}/guests/{guests.GetProperty("user").GetProperty("id").GetGuid()}"));
        Assert.Equal("conversation_not_found", await ErrorCodeAsync(await gina.GetAsync($"/api/v1/conversations/{partners}/history")));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Partner_rooms_have_a_host_who_lets_guests_in_until_a_date_per_room(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (cleo, cleoId) = await SignedInAsync(api, "cleo@example.org", "Cleo");
        var (gina, ginaId) = await SignedInAsync(api, "gina@partner.example", "Gina");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = cleo;
        using var _4 = gina;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"), (cleo, "cleo@example.org"));
        var ws = await DefaultWorkspaceAsync(ana, org);
        await AddToWorkspaceAsync(ana, org, ws, benId);
        await AddToWorkspaceAsync(ana, org, ws, cleoId);
        var channels = $"/api/v1/organizations/{org}/workspaces/{ws}/channels";

        // Ben, a plain member, creates two rooms: always private, with him as host.
        var created = (await CreateChannelAsync(ben, channels, new { name = "launch", visibility = "public", partnerRoom = true, userIds = new[] { cleoId } })).GetProperty("channel");
        Assert.Equal(("private", true, benId), (created.GetProperty("visibility").GetString(), created.GetProperty("partnerRoom").GetBoolean(), created.GetProperty("hostUserId").GetGuid()));
        var launch = created.GetProperty("id").GetGuid();
        var support = (await CreateChannelAsync(ben, channels, new { name = "support", partnerRoom = true })).GetProperty("channel").GetProperty("id").GetGuid();
        Assert.Equal("partner_room_private", await ErrorCodeAsync(await ben.SendAsync(HttpMethod.Put, $"/api/v1/channels/{launch}", new { visibility = "public" })));

        // The host invites and withdraws in his own room; other members cannot, nor see invitations.
        var invitations = $"/api/v1/organizations/{org}/guests/invitations";
        Assert.Equal(HttpStatusCode.Forbidden, (await cleo.PostAsync(invitations, new { channelId = launch, email = "gina@partner.example" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cleo.GetAsync($"/api/v1/channels/{launch}/guests/invitations")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.GetAsync($"/api/v1/organizations/{org}/guests")).StatusCode);
        Assert.Equal("access_days_invalid", (await JsonAsync(await ben.PostAsync(invitations, new { channelId = launch, email = "gina@partner.example", accessDays = 8 })))
            .GetProperty("errors").GetProperty("accessDays")[0].GetString());
        AssertStatus(HttpStatusCode.Created, await ben.PostAsync(invitations, new { channelId = launch, email = "typo@partner.example" }));
        var typo = (await JsonAsync(await ben.GetAsync($"/api/v1/channels/{launch}/guests/invitations"))).EnumerateArray().Single();
        Assert.Equal((90, "launch"), (typo.GetProperty("accessDays").GetInt32(), typo.GetProperty("channelName").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await cleo.SendAsync(HttpMethod.Delete, $"{invitations}/{typo.GetProperty("id").GetGuid()}")).StatusCode);
        AssertStatus(HttpStatusCode.NoContent, await ben.SendAsync(HttpMethod.Delete, $"{invitations}/{typo.GetProperty("id").GetGuid()}"));
        await InviteGuestAsync(ben, gina, invitations, launch, 7);
        await InviteGuestAsync(ben, gina, invitations, support, 365);

        // Each room has its own end date, shown to managers and to the guest herself.
        AssertDays(7, await GuestAccessAsync(ben, launch, ginaId));
        AssertDays(7, await GuestAccessAsync(gina, launch, ginaId));
        Assert.Null(await GuestAccessAsync(cleo, launch, ginaId));
        var guest = (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}/guests"))).EnumerateArray().Single();
        AssertDays(365, guest.GetProperty("accessExpiresAtUtc").GetDateTimeOffset());
        Assert.Equal(["launch", "support"], guest.GetProperty("channels").EnumerateArray().Select(c => c.GetProperty("name").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await cleo.SendAsync(HttpMethod.Put, $"/api/v1/channels/{launch}/guests/{ginaId}", new { accessDays = 30 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await gina.SendAsync(HttpMethod.Put, $"/api/v1/channels/{launch}/guests/{ginaId}", new { accessDays = 365 })).StatusCode);
        AssertStatus(HttpStatusCode.OK, await ben.SendAsync(HttpMethod.Put, $"/api/v1/channels/{launch}/guests/{ginaId}", new { accessDays = 30 }));
        AssertDays(30, await GuestAccessAsync(ben, launch, ginaId));

        // Access to one room runs out: refused at once, before the sweep, and the other room stays.
        AssertStatus(HttpStatusCode.Created, await ben.PostAsync($"/api/v1/conversations/{launch}/messages", new { clientMessageId = "b0", body = "While she is here" }));
        Assert.True(await HasPendingEmailAsync(api, ginaId));
        await ExpireAsync(api, launch, ginaId);
        Assert.False(await HasPendingEmailAsync(api, ginaId));
        Assert.Equal("conversation_not_found", await ErrorCodeAsync(await gina.GetAsync($"/api/v1/conversations/{launch}/history")));
        Assert.Equal(HttpStatusCode.NotFound, (await gina.PostAsync($"/api/v1/conversations/{launch}/messages", new { clientMessageId = "late", body = "Still here?" })).StatusCode);
        Assert.Equal(["support"], await TitlesAsync(gina));
        AssertStatus(HttpStatusCode.OK, await gina.GetAsync($"/api/v1/conversations/{support}/history"));
        Assert.Equal("guest_not_found", await ErrorCodeAsync(await ben.SendAsync(HttpMethod.Put, $"/api/v1/channels/{launch}/guests/{ginaId}", new { accessDays = 30 })));

        // The sweep ends it for good and says so in the room; nothing is left to end afterwards.
        Assert.Equal(1, await SweepAsync(api));
        Assert.Equal(0, await SweepAsync(api));
        var last = (await JsonAsync(await ben.GetAsync($"/api/v1/conversations/{launch}/history"))).GetProperty("items").EnumerateArray()
            .OrderBy(e => e.GetProperty("sequence").GetInt64()).Last();
        Assert.Equal(("member_left", "access_expired", ginaId), (last.GetProperty("kind").GetString(), last.GetProperty("text").GetString(), last.GetProperty("actor").GetProperty("id").GetGuid()));

        // A new invitation is a new stay: history from now.
        AssertStatus(HttpStatusCode.Created, await ben.PostAsync($"/api/v1/conversations/{launch}/messages", new { clientMessageId = "b1", body = "Between stays" }));
        await InviteGuestAsync(ben, gina, invitations, launch, 30);
        Assert.DoesNotContain("Between stays", await (await gina.GetAsync($"/api/v1/conversations/{launch}/history")).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // A removed guest who is invited to one room again does not get the others back.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/organizations/{org}/guests/{ginaId}"));
        Assert.Empty(await TitlesAsync(gina));
        await InviteGuestAsync(ben, gina, invitations, support, 7);
        Assert.Equal(["support"], await TitlesAsync(gina));

        // Removed from her last room by the host: no longer a guest of the organization.
        AssertStatus(HttpStatusCode.NoContent, await ben.SendAsync(HttpMethod.Delete, $"/api/v1/channels/{support}/members/{ginaId}"));
        Assert.Empty((await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}/guests"))).EnumerateArray());

        // The host stays a manager, can hand over to a member (not a guest), and is replaced when leaving.
        await InviteGuestAsync(ben, gina, invitations, launch, 7);
        Assert.Equal("partner_room_host", await ErrorCodeAsync(await ben.SendAsync(HttpMethod.Put, $"/api/v1/channels/{launch}/members/{benId}", new { manager = false })));
        Assert.Equal("guest_role_fixed", await ErrorCodeAsync(await ben.SendAsync(HttpMethod.Put, $"/api/v1/channels/{launch}/host", new { userId = ginaId })));
        Assert.Equal(cleoId, (await JsonAsync(await ben.SendAsync(HttpMethod.Put, $"/api/v1/channels/{launch}/host", new { userId = cleoId }))).GetProperty("channel").GetProperty("hostUserId").GetGuid());
        AssertStatus(HttpStatusCode.NoContent, await cleo.PostAsync($"/api/v1/channels/{launch}/leave"));
        Assert.Equal(benId, (await JsonAsync(await ben.GetAsync($"/api/v1/channels/{launch}"))).GetProperty("channel").GetProperty("hostUserId").GetGuid());
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync($"/api/v1/channels/{launch}/leave"));
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(await ana.GetAsync($"/api/v1/channels/{launch}"))).GetProperty("channel").GetProperty("hostUserId").ValueKind);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Upgrading_turns_channels_with_guests_into_partner_rooms_and_keeps_their_access(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (gina, ginaId) = await SignedInAsync(api, "gina@partner.example", "Gina");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = gina;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var ws = await DefaultWorkspaceAsync(ana, org);
        await AddToWorkspaceAsync(ana, org, ws, benId);
        var channels = $"/api/v1/organizations/{org}/workspaces/{ws}/channels";
        var invitations = $"/api/v1/organizations/{org}/guests/invitations";
        async Task<Guid> RoomAsync(ApiSession creator, string name, bool partnerRoom) =>
            (await CreateChannelAsync(creator, channels, new { name, visibility = "private", partnerRoom })).GetProperty("channel").GetProperty("id").GetGuid();
        var shared = await RoomAsync(ben, "shared", true);
        var invited = await RoomAsync(ana, "invited", true);
        var plain = await RoomAsync(ana, "plain", false);
        await InviteGuestAsync(ben, gina, invitations, shared, 90);
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync(invitations, new { channelId = invited, email = "later@partner.example" }));

        // Back to the version before partner rooms, when a guest could be in a public channel, and forward again.
        await using var scope = api.Services.CreateAsyncScope();
        var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
        await data.Conversations.Where(c => c.Id == shared).ExecuteUpdateAsync(s => s.SetProperty(c => c.Visibility, ChannelVisibility.Public), Ct);
        var all = data.Database.GetMigrations().ToList();
        var migrator = data.GetService<IMigrator>();
        await migrator.MigrateAsync(all[all.FindIndex(m => m.EndsWith("_AddPartnerRooms", StringComparison.Ordinal)) - 1], cancellationToken: Ct);
        await migrator.MigrateAsync(cancellationToken: Ct);

        var rooms = await data.Conversations.AsNoTracking().Where(c => c.WorkspaceId == ws).ToDictionaryAsync(c => c.Id, Ct);
        Assert.Equal((true, ChannelVisibility.Private, benId), (rooms[shared].IsPartnerRoom, rooms[shared].Visibility!.Value, rooms[shared].HostUserId!.Value));
        Assert.Equal((true, anaId), (rooms[invited].IsPartnerRoom, rooms[invited].HostUserId!.Value));
        Assert.Equal((false, (Guid?)null), (rooms[plain].IsPartnerRoom, rooms[plain].HostUserId));
        AssertDays(90, await GuestAccessAsync(ben, shared, ginaId));
        Assert.Null(await GuestAccessAsync(ben, shared, benId));
        AssertStatus(HttpStatusCode.OK, await gina.GetAsync($"/api/v1/conversations/{shared}/history"));
        Assert.Equal(0, await SweepAsync(api));
    }

    private static async Task<bool> HasPendingEmailAsync(ChatXApiFactory api, Guid userId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<INotificationStore>()
            .ListPendingEmailAsync(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddMinutes(1), 100, Ct)).Any(n => n.UserId == userId);
    }

    private static async Task InviteGuestAsync(ApiSession host, ApiSession guest, string invitations, Guid room, int days)
    {
        AssertStatus(HttpStatusCode.Created, await host.PostAsync(invitations, new { channelId = room, email = "gina@partner.example", accessDays = days }));
        var mine = (await JsonAsync(await guest.GetAsync("/api/v1/guest-invitations"))).EnumerateArray().Single();
        Assert.Equal(days, mine.GetProperty("accessDays").GetInt32());
        AssertStatus(HttpStatusCode.OK, await guest.PostAsync($"/api/v1/guest-invitations/{mine.GetProperty("id").GetGuid()}/accept"));
    }

    private static async Task<DateTimeOffset?> GuestAccessAsync(ApiSession viewer, Guid room, Guid guestId)
    {
        var member = (await JsonAsync(await viewer.GetAsync($"/api/v1/channels/{room}"))).GetProperty("members").EnumerateArray()
            .Single(m => m.GetProperty("user").GetProperty("id").GetGuid() == guestId);
        return member.TryGetProperty("accessExpiresAtUtc", out var end) && end.ValueKind != JsonValueKind.Null ? end.GetDateTimeOffset() : null;
    }

    private static void AssertDays(int days, DateTimeOffset? end) =>
        Assert.InRange(end!.Value, DateTimeOffset.UtcNow.AddDays(days).AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(days).AddMinutes(5));

    private static async Task<List<string?>> TitlesAsync(ApiSession session) =>
        (await JsonAsync(await session.GetAsync("/api/v1/conversations"))).EnumerateArray().Select(c => c.GetProperty("title").GetString()).ToList();

    private static async Task ExpireAsync(ChatXApiFactory api, Guid room, Guid guestId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var ended = DateTimeOffset.UtcNow.AddMinutes(-1);
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().ConversationParticipants
            .Where(p => p.ConversationId == room && p.UserId == guestId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.AccessExpiresAtUtc, ended), Ct));
    }

    private static async Task<int> SweepAsync(ChatXApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ConversationService>().EndExpiredGuestAccessAsync(100, Ct);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Support_agents_work_the_website_inbox(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, carlId) = await SignedInAsync(api, "carl@example.org", "Carl");
        var (dan, danId) = await SignedInAsync(api, "dan@example.org", "Dan");
        var (zed, _) = await SignedInAsync(api, "zed@example.org", "Zed");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = carl;
        using var _4 = dan;
        using var _5 = zed;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"), (carl, "carl@example.org"), (dan, "dan@example.org"));

        // A widget answered by Ben; a visitor writes.
        var widget = (await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{org}/widgets", new { name = "Shop" }))).GetProperty("widget").GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/widgets/{widget}",
            new { allowedOrigins = new[] { "https://shop.example.org" }, responderIds = new[] { benId }, enabled = true }));
        using var visitor = api.CreateHttpsClient();
        var session = await JsonAsync(await visitor.PostAsJsonAsync($"/api/v1/widget/{widget}/sessions", new { parentOrigin = "https://shop.example.org" }, Ct));
        visitor.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
        AssertStatus(HttpStatusCode.Created, await visitor.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = "v1", body = "Where is my order?" }, Ct));

        var inbox = $"/api/v1/organizations/{org}/support";
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/members/{carlId}/support-agent", new { supportAgent = true }));
        var item = (await JsonAsync(await carl.GetAsync(inbox))).EnumerateArray().Single();
        var conversationId = item.GetProperty("conversationId").GetGuid();
        Assert.Equal(("open", false, "Shop"), (item.GetProperty("status").GetString(), item.GetProperty("participating").GetBoolean(), item.GetProperty("widgetName").GetString()));
        Assert.True((await JsonAsync(await carl.GetAsync($"/api/v1/organizations/{org}"))).GetProperty("supportAgent").GetBoolean());

        // Responders see their own conversations; other members see none; outsiders nothing.
        Assert.Single((await JsonAsync(await ben.GetAsync(inbox))).EnumerateArray());
        Assert.Empty((await JsonAsync(await dan.GetAsync(inbox))).EnumerateArray());
        Assert.Equal("organization_not_found", await ErrorCodeAsync(await zed.GetAsync(inbox)));

        // Claiming joins with the whole history.
        var claimed = await JsonAsync(await carl.PostAsync($"/api/v1/support/conversations/{conversationId}/claim"));
        Assert.Equal(("Carl", true), (claimed.GetProperty("assignedTo").GetProperty("displayName").GetString(), claimed.GetProperty("participating").GetBoolean()));
        Assert.Contains("Where is my order?", await (await carl.GetAsync($"/api/v1/conversations/{conversationId}/history")).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Single((await JsonAsync(await carl.GetAsync($"{inbox}?mine=true"))).EnumerateArray());

        // Responders cannot assign others; nobody can assign to someone who is not support staff.
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.SendAsync(HttpMethod.Put, $"/api/v1/support/conversations/{conversationId}/assignee", new { assigneeId = carlId })).StatusCode);
        Assert.Contains("assignee_not_agent",
            await (await carl.SendAsync(HttpMethod.Put, $"/api/v1/support/conversations/{conversationId}/assignee", new { assigneeId = danId })).Content.ReadAsStringAsync(Ct),
            StringComparison.Ordinal);

        // Closing hides it from the open inbox; the visitor writing again reopens it.
        var closed = await JsonAsync(await ben.SendAsync(HttpMethod.Put, $"/api/v1/support/conversations/{conversationId}/status", new { status = "closed" }));
        Assert.Equal("closed", closed.GetProperty("status").GetString());
        Assert.Empty((await JsonAsync(await carl.GetAsync($"{inbox}?status=open"))).EnumerateArray());
        Assert.Equal("closed", (await JsonAsync(await ben.GetAsync("/api/v1/conversations"))).EnumerateArray().Single().GetProperty("supportStatus").GetString());
        AssertStatus(HttpStatusCode.Created, await visitor.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = "v2", body = "Hello again" }, Ct));
        Assert.Single((await JsonAsync(await carl.GetAsync($"{inbox}?status=open"))).EnumerateArray());

        // Status and assignment are recorded in the history the team sees, not in the visitor's.
        var kinds = (await JsonAsync(await carl.GetAsync($"/api/v1/conversations/{conversationId}/history"))).GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("kind").GetString()).ToList();
        Assert.Contains("assigned", kinds);
        Assert.Equal(2, kinds.Count(k => k == "status_changed"));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Support_claims_never_take_over_and_transfers_carry_a_private_handoff_note(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        // Many visitors from one test address: lift the anonymous-session limit for this test only.
        await using var api = await StartAsync(db, new() { ["Widgets:AnonymousSessionsPerHourPerAddress"] = "100" });
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, carlId) = await SignedInAsync(api, "carl@example.org", "Carl");
        var (dan, danId) = await SignedInAsync(api, "dan@example.org", "Dan");
        using var _1 = ana; using var _2 = ben; using var _3 = carl; using var _4 = dan;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"), (carl, "carl@example.org"), (dan, "dan@example.org"));
        foreach (var agent in new[] { carlId, danId })
            AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/members/{agent}/support-agent", new { supportAgent = true }));

        // Ben answers the widget; a visitor opens a case.
        var widget = (await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{org}/widgets", new { name = "Shop" }))).GetProperty("widget").GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/widgets/{widget}",
            new { allowedOrigins = new[] { "https://shop.example.org" }, responderIds = new[] { benId }, enabled = true }));
        using var visitor = api.CreateHttpsClient();
        var session = await JsonAsync(await visitor.PostAsJsonAsync($"/api/v1/widget/{widget}/sessions", new { parentOrigin = "https://shop.example.org" }, Ct));
        visitor.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
        AssertStatus(HttpStatusCode.Created, await visitor.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = "v1", body = "My parcel never arrived." }, Ct));
        var conversationId = (await JsonAsync(await carl.GetAsync($"/api/v1/organizations/{org}/support"))).EnumerateArray().Single().GetProperty("conversationId").GetGuid();
        var claim = $"/api/v1/support/conversations/{conversationId}/claim";
        var assignee = $"/api/v1/support/conversations/{conversationId}/assignee";

        // Two agents pick it up at the same moment: exactly one gets it, the other is told.
        var both = await Task.WhenAll(carl.PostAsync(claim), dan.PostAsync(claim));
        Assert.Equal(1, both.Count(r => r.StatusCode == HttpStatusCode.OK));
        var lost = both.Single(r => r.StatusCode != HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.Conflict, lost.StatusCode);
        Assert.Equal("support_case_already_claimed", await ErrorCodeAsync(lost));
        var winnerName = (await JsonAsync(both.Single(r => r.StatusCode == HttpStatusCode.OK))).GetProperty("assignedTo").GetProperty("displayName").GetString();
        var (winner, winnerId, loser, loserId) = winnerName == "Carl" ? (carl, carlId, dan, danId) : (dan, danId, carl, carlId);
        AssertStatus(HttpStatusCode.OK, await winner.PostAsync(claim)); // claiming your own case again changes nothing

        // Many races at once (on PostgreSQL concurrent writers can also deadlock; the loser must
        // still get a clean "already claimed", never a server error).
        var more = new List<Guid>();
        for (var i = 0; i < 8; i++)
        {
            using var another = api.CreateHttpsClient();
            var other = await JsonAsync(await another.PostAsJsonAsync($"/api/v1/widget/{widget}/sessions", new { parentOrigin = "https://shop.example.org" }, Ct));
            another.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", other.GetProperty("token").GetString());
            AssertStatus(HttpStatusCode.Created, await another.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = $"race-{i}", body = $"Race {i}" }, Ct));
        }
        more.AddRange((await JsonAsync(await carl.GetAsync($"/api/v1/organizations/{org}/support"))).EnumerateArray()
            .Select(item => item.GetProperty("conversationId").GetGuid()).Where(id => id != conversationId));
        Assert.Equal(8, more.Count);
        var races = await Task.WhenAll(more.SelectMany(id => new[] { carl, dan }.Select(async agent => (id, response: await agent.PostAsync($"/api/v1/support/conversations/{id}/claim")))));
        foreach (var race in races.GroupBy(r => r.id))
        {
            Assert.Equal(1, race.Count(r => r.response.StatusCode == HttpStatusCode.OK));
            Assert.Equal(1, race.Count(r => r.response.StatusCode == HttpStatusCode.Conflict));
        }
        Assert.Equal("support_case_already_claimed", await ErrorCodeAsync(await loser.PostAsync(claim)));
        Assert.Equal(winnerName, (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}/support"))).EnumerateArray()
            .Single(i => i.GetProperty("conversationId").GetGuid() == conversationId).GetProperty("assignedTo").GetProperty("displayName").GetString());

        // A change decided on an outdated assignee is refused.
        Assert.Equal("support_case_assignment_changed", await ErrorCodeAsync(
            await loser.SendAsync(HttpMethod.Put, assignee, new { assigneeId = loserId, expectUnassigned = true })));
        // An invalid handoff note fails before anything changes.
        Assert.Equal(HttpStatusCode.BadRequest, (await winner.SendAsync(HttpMethod.Put, assignee,
            new { assigneeId = benId, expectedAssigneeId = winnerId, note = new string('x', 4001) })).StatusCode);

        // The winner hands the case to Ben (a responder). Ben, now owning it, transfers it on with a note.
        AssertStatus(HttpStatusCode.OK, await winner.SendAsync(HttpMethod.Put, assignee, new { assigneeId = benId, expectedAssigneeId = winnerId }));
        var transferred = await JsonAsync(await ben.SendAsync(HttpMethod.Put, assignee,
            new { assigneeId = loserId, expectedAssigneeId = benId, note = "Refund approved, waiting for the bank details." }));
        Assert.Equal(loserId, transferred.GetProperty("assignedTo").GetProperty("id").GetGuid());
        // Ben no longer owns it, so he cannot hand it to someone else (taking it himself stays possible).
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.SendAsync(HttpMethod.Put, assignee, new { assigneeId = winnerId })).StatusCode);

        // The handoff note is internal: staff see it, the customer never does.
        var notes = (await JsonAsync(await loser.GetAsync($"/api/v1/support/conversations/{conversationId}/notes"))).EnumerateArray().ToList();
        Assert.Contains(notes, n => n.GetProperty("body").GetString() == "Refund approved, waiting for the bank details."
            && n.GetProperty("author").GetProperty("id").GetGuid() == benId);
        Assert.DoesNotContain(notes, n => n.GetProperty("body").GetString()!.StartsWith("xxx", StringComparison.Ordinal));
        var visitorView = await (await visitor.GetAsync("/api/v1/widget/visitor/conversation", Ct)).Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain("Refund approved", visitorView, StringComparison.Ordinal);
        var assignedEvents = (await JsonAsync(await loser.GetAsync($"/api/v1/support/conversations/{conversationId}/history"))).GetProperty("items").EnumerateArray()
            .Count(i => i.GetProperty("kind").GetString() == "assigned");
        Assert.Equal(3, assignedEvents); // claimed, handed to Ben, transferred on
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Support_agents_set_their_availability_managers_set_capacity_and_load_is_counted(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, carlId) = await SignedInAsync(api, "carl@example.org", "Carl");
        var (dan, danId) = await SignedInAsync(api, "dan@example.org", "Dan");
        var (zed, _) = await SignedInAsync(api, "zed@example.org", "Zed");
        using var _1 = ana; using var _2 = ben; using var _3 = carl; using var _4 = dan; using var _5 = zed;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"), (carl, "carl@example.org"), (dan, "dan@example.org"));
        foreach (var agent in new[] { carlId, danId })
            AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/members/{agent}/support-agent", new { supportAgent = true }));
        var agents = $"/api/v1/organizations/{org}/support/agents";
        var myAvailability = $"/api/v1/organizations/{org}/support/me/availability";

        // Agents (and the owner, who manages support) start offline with the default capacity and no load.
        var list = await JsonAsync(await carl.GetAsync(agents));
        var rows = list.GetProperty("agents").EnumerateArray().ToDictionary(a => a.GetProperty("user").GetProperty("id").GetGuid());
        Assert.Equal(new[] { anaId, carlId, danId }.OrderBy(x => x), rows.Keys.OrderBy(x => x));
        Assert.All(rows.Values, a => Assert.Equal(("offline", 5, 0, 0),
            (a.GetProperty("availability").GetString(), a.GetProperty("capacity").GetInt32(), a.GetProperty("openCases").GetInt32(), a.GetProperty("pendingCases").GetInt32())));

        // People outside support cannot see or change any of it; outsiders do not learn the organization exists.
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.GetAsync(agents)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.SendAsync(HttpMethod.Put, myAvailability, new { availability = "available" })).StatusCode);
        Assert.Equal("organization_not_found", await ErrorCodeAsync(await zed.GetAsync(agents)));

        // Each agent sets their own availability.
        Assert.Equal("available", (await JsonAsync(await carl.SendAsync(HttpMethod.Put, myAvailability, new { availability = "available" }))).GetProperty("availability").GetString());
        Assert.Equal("away", (await JsonAsync(await dan.SendAsync(HttpMethod.Put, myAvailability, new { availability = "Away" }))).GetProperty("availability").GetString());
        Assert.Contains("support_availability_invalid", await (await carl.SendAsync(HttpMethod.Put, myAvailability, new { availability = "busy" })).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // Capacity: set by people who manage support, 1-50, only for support agents.
        Assert.Equal(3, (await JsonAsync(await ana.SendAsync(HttpMethod.Put, $"{agents}/{danId}", new { capacity = 3 }))).GetProperty("capacity").GetInt32());
        Assert.Equal("support_capacity_invalid", await ErrorCodeAsync(await ana.SendAsync(HttpMethod.Put, $"{agents}/{danId}", new { capacity = 0 })));
        Assert.Equal("support_capacity_invalid", await ErrorCodeAsync(await ana.SendAsync(HttpMethod.Put, $"{agents}/{danId}", new { capacity = 51 })));
        Assert.Equal("support_agent_not_found", await ErrorCodeAsync(await ana.SendAsync(HttpMethod.Put, $"{agents}/{benId}", new { capacity = 3 })));
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.SendAsync(HttpMethod.Put, $"{agents}/{danId}", new { capacity = 9 })).StatusCode);

        // Load: open conversations count towards capacity; pending ones are shown apart.
        var widget = (await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{org}/widgets", new { name = "Shop" }))).GetProperty("widget").GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/widgets/{widget}",
            new { allowedOrigins = new[] { "https://shop.example.org" }, responderIds = new[] { benId }, enabled = true }));
        var conversations = new List<Guid>();
        foreach (var name in new[] { "first", "second" })
        {
            using var visitor = api.CreateHttpsClient();
            var session = await JsonAsync(await visitor.PostAsJsonAsync($"/api/v1/widget/{widget}/sessions", new { parentOrigin = "https://shop.example.org" }, Ct));
            visitor.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
            AssertStatus(HttpStatusCode.Created, await visitor.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = name, body = $"Question {name}" }, Ct));
        }
        conversations.AddRange((await JsonAsync(await carl.GetAsync($"/api/v1/organizations/{org}/support"))).EnumerateArray().Select(i => i.GetProperty("conversationId").GetGuid()));
        Assert.Equal(2, conversations.Count);
        foreach (var conversationId in conversations)
            AssertStatus(HttpStatusCode.OK, await carl.PostAsync($"/api/v1/support/conversations/{conversationId}/claim"));
        AssertStatus(HttpStatusCode.OK, await carl.SendAsync(HttpMethod.Put, $"/api/v1/support/conversations/{conversations[1]}/status", new { status = "pending" }));
        var carlRow = (await JsonAsync(await ana.GetAsync(agents))).GetProperty("agents").EnumerateArray().Single(a => a.GetProperty("user").GetProperty("id").GetGuid() == carlId);
        Assert.Equal(("available", 1, 1), (carlRow.GetProperty("availability").GetString(), carlRow.GetProperty("openCases").GetInt32(), carlRow.GetProperty("pendingCases").GetInt32()));
        Assert.True((await JsonAsync(await ana.GetAsync(agents))).GetProperty("canManage").GetBoolean());

        // Taking away the agent role also takes them out of rotation: back to offline when it returns.
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/members/{carlId}/support-agent", new { supportAgent = false }));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/members/{carlId}/support-agent", new { supportAgent = true }));
        Assert.Equal("offline", (await JsonAsync(await ana.GetAsync(agents))).GetProperty("agents").EnumerateArray()
            .Single(a => a.GetProperty("user").GetProperty("id").GetGuid() == carlId).GetProperty("availability").GetString());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task New_support_conversations_are_routed_to_available_connected_agents_within_capacity(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, new()
        {
            ["Widgets:AnonymousSessionsPerHourPerAddress"] = "100",
            ["SupportQueue:PollInterval"] = "00:00:00.100",
            ["SupportQueue:RoutingSweepInterval"] = "00:00:01",
        });
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, carlId) = await SignedInAsync(api, "carl@example.org", "Carl");
        var (dan, danId) = await SignedInAsync(api, "dan@example.org", "Dan");
        using var _1 = ana; using var _2 = ben; using var _3 = carl; using var _4 = dan;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"), (carl, "carl@example.org"), (dan, "dan@example.org"));
        foreach (var agent in new[] { carlId, danId })
        {
            AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/members/{agent}/support-agent", new { supportAgent = true }));
            AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/support/agents/{agent}", new { capacity = 1 }));
        }

        var widget = (await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{org}/widgets", new { name = "Shop" }))).GetProperty("widget").GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/widgets/{widget}",
            new { allowedOrigins = new[] { "https://shop.example.org" }, responderIds = new[] { benId }, enabled = true }));
        var known = new HashSet<Guid>();
        async Task<Guid> VisitorWritesAsync(string name)
        {
            using var visitor = api.CreateHttpsClient();
            var session = await JsonAsync(await visitor.PostAsJsonAsync($"/api/v1/widget/{widget}/sessions", new { parentOrigin = "https://shop.example.org" }, Ct));
            visitor.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
            AssertStatus(HttpStatusCode.Created, await visitor.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = name, body = $"Question {name}" }, Ct));
            var id = (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}/support"))).EnumerateArray()
                .Select(i => i.GetProperty("conversationId").GetGuid()).Single(i => !known.Contains(i));
            known.Add(id);
            return id;
        }

        async Task<Guid?> AssigneeAsync(Guid conversationId) =>
            (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}/support"))).EnumerateArray()
                .Single(i => i.GetProperty("conversationId").GetGuid() == conversationId)
                .GetProperty("assignedTo") is { ValueKind: JsonValueKind.Object } who ? who.GetProperty("id").GetGuid() : null;

        async Task<Guid> RoutedAsync(Guid conversationId)
        {
            for (var i = 0; i < 100; i++)
            {
                if (await AssigneeAsync(conversationId) is { } assignee) return assignee;
                await Task.Delay(100, Ct);
            }

            throw new Xunit.Sdk.XunitException($"Conversation {conversationId} was not routed.");
        }

        // Nobody is available yet (agents start offline): the first conversation waits in the queue.
        var first = await VisitorWritesAsync("first");
        await Task.Delay(1500, Ct);
        Assert.Null(await AssigneeAsync(first));

        // Available but not connected is not enough: Carl opts in without a connection.
        AssertStatus(HttpStatusCode.OK, await carl.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/support/me/availability", new { availability = "available" }));
        await Task.Delay(1500, Ct);
        Assert.Null(await AssigneeAsync(first));

        // Once Carl connects, the sweep gives him the waiting conversation, recorded as automatic.
        await using var carlDevice = await HubDevice.ConnectAsync(api, "carl@example.org");
        await using var danDevice = await HubDevice.ConnectAsync(api, "dan@example.org");
        Assert.Equal(carlId, await RoutedAsync(first));
        var history = (await JsonAsync(await carl.GetAsync($"/api/v1/support/conversations/{first}/history"))).GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(history, e => e.GetProperty("kind").GetString() == "assigned" && e.GetProperty("text").GetString() == "routed"
            && e.GetProperty("subject").GetProperty("id").GetGuid() == carlId);

        // Dan becoming available takes the next one; Carl is at capacity (1).
        AssertStatus(HttpStatusCode.OK, await dan.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/support/me/availability", new { availability = "available" }));
        var second = await VisitorWritesAsync("second");
        Assert.Equal(danId, await RoutedAsync(second));

        // Both full: the third waits, even across sweeps.
        var third = await VisitorWritesAsync("third");
        await Task.Delay(1500, Ct);
        Assert.Null(await AssigneeAsync(third));

        // Carl resolves his conversation: the freed capacity goes to the waiting one.
        AssertStatus(HttpStatusCode.OK, await carl.SendAsync(HttpMethod.Put, $"/api/v1/support/conversations/{first}/status", new { status = "closed" }));
        Assert.Equal(carlId, await RoutedAsync(third));

        // Away agents keep their conversations but receive no new ones.
        AssertStatus(HttpStatusCode.OK, await dan.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/support/me/availability", new { availability = "away" }));
        AssertStatus(HttpStatusCode.OK, await dan.SendAsync(HttpMethod.Put, $"/api/v1/support/conversations/{second}/status", new { status = "pending" }));
        var fourth = await VisitorWritesAsync("fourth");
        await Task.Delay(1500, Ct);
        Assert.Null(await AssigneeAsync(fourth));
        Assert.Equal(danId, await AssigneeAsync(second));

        // More capacity routes straight away, without waiting for a sweep.
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/support/agents/{carlId}", new { capacity = 2 }));
        Assert.Equal(carlId, await AssigneeAsync(fourth));
        var carlRow = (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}/support/agents"))).GetProperty("agents").EnumerateArray()
            .Single(a => a.GetProperty("user").GetProperty("id").GetGuid() == carlId);
        Assert.Equal((2, 2), (carlRow.GetProperty("openCases").GetInt32(), carlRow.GetProperty("capacity").GetInt32()));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Widgets_keep_business_hours_and_visitors_see_their_case_reference_queue_place_and_agent(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, new() { ["Widgets:AnonymousSessionsPerHourPerAddress"] = "100" });
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana; using var _2 = ben;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/members/{benId}/support-agent", new { supportAgent = true }));
        var widget = (await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{org}/widgets", new { name = "Shop" }))).GetProperty("widget").GetProperty("id").GetGuid();
        var widgetPath = $"/api/v1/organizations/{org}/widgets/{widget}";
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, widgetPath,
            new { allowedOrigins = new[] { "https://shop.example.org" }, responderIds = new[] { benId }, enabled = true }));
        using var anonymous = api.CreateHttpsClient();

        // Without business hours the team answers at any time.
        var config = await JsonAsync(await anonymous.GetAsync($"/api/v1/widget/{widget}/config", Ct));
        Assert.True(config.GetProperty("open").GetBoolean());

        // Only open the day after tomorrow (UTC): closed now, with the next opening.
        var openDay = DateTimeOffset.UtcNow.AddDays(2).DayOfWeek.ToString().ToLowerInvariant();
        var updated = await JsonAsync(await ana.SendAsync(HttpMethod.Put, widgetPath, new
        {
            businessHours = new { enabled = true, timeZone = "UTC", days = new[] { new { day = openDay, opens = "09:00", closes = "17:00" } } },
        }));
        var hours = updated.GetProperty("businessHours");
        Assert.True(hours.GetProperty("enabled").GetBoolean());
        Assert.Equal(("UTC", openDay, "09:00", "17:00"), (hours.GetProperty("timeZone").GetString(), hours.GetProperty("days")[0].GetProperty("day").GetString(),
            hours.GetProperty("days")[0].GetProperty("opens").GetString(), hours.GetProperty("days")[0].GetProperty("closes").GetString()));
        config = await JsonAsync(await anonymous.GetAsync($"/api/v1/widget/{widget}/config", Ct));
        Assert.False(config.GetProperty("open").GetBoolean());
        Assert.True(config.GetProperty("opensAtUtc").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddDays(1));

        Assert.Equal("widget_business_hours_invalid", await ErrorCodeAsync(await ana.SendAsync(HttpMethod.Put, widgetPath,
            new { businessHours = new { enabled = true, days = new[] { new { day = "monday", opens = "17:00", closes = "09:00" } } } })));
        Assert.Equal("widget_business_hours_invalid", await ErrorCodeAsync(await ana.SendAsync(HttpMethod.Put, widgetPath,
            new { businessHours = new { enabled = true, days = new[] { new { day = "someday", opens = "09:00", closes = "17:00" } } } })));
        Assert.Equal("widget_time_zone_invalid", await ErrorCodeAsync(await ana.SendAsync(HttpMethod.Put, widgetPath,
            new { businessHours = new { enabled = false, timeZone = "Mars/Olympus" } })));

        // Visitors write while closed: each case gets the next number and a place in the queue.
        async Task<HttpClient> VisitorAsync(string name)
        {
            var visitor = api.CreateHttpsClient();
            var session = await JsonAsync(await visitor.PostAsJsonAsync($"/api/v1/widget/{widget}/sessions", new { parentOrigin = "https://shop.example.org" }, Ct));
            visitor.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
            if (name.Length > 0)
            {
                AssertStatus(HttpStatusCode.Created, await visitor.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = name, body = $"Question {name}" }, Ct));
            }

            return visitor;
        }

        async Task<JsonElement> CaseAsync(HttpClient visitor) =>
            (await JsonAsync(await visitor.GetAsync("/api/v1/widget/visitor/conversation", Ct))).GetProperty("case");

        using var first = await VisitorAsync("first");
        using var second = await VisitorAsync("second");
        var firstCase = await CaseAsync(first);
        Assert.Equal((1L, "open", 1, JsonValueKind.Null), (firstCase.GetProperty("caseNumber").GetInt64(), firstCase.GetProperty("status").GetString(),
            firstCase.GetProperty("queuePosition").GetInt32(), firstCase.GetProperty("assignedTo").ValueKind));
        var secondCase = await CaseAsync(second);
        Assert.Equal((2L, 2), (secondCase.GetProperty("caseNumber").GetInt64(), secondCase.GetProperty("queuePosition").GetInt32()));

        // Offline intake: the visitor leaves a reply address; staff see it with the case number.
        Assert.Equal("reply_email_invalid", await ErrorCodeAsync(await first.PutAsJsonAsync("/api/v1/widget/visitor/reply-address", new { email = "dora@" }, Ct)));
        var withEmail = await JsonAsync(await first.PutAsJsonAsync("/api/v1/widget/visitor/reply-address", new { email = " dora@example.org " }, Ct));
        Assert.Equal("dora@example.org", withEmail.GetProperty("replyEmail").GetString());
        using (var nobody = await VisitorAsync(string.Empty))
        {
            Assert.Equal("conversation_not_found", await ErrorCodeAsync(await nobody.PutAsJsonAsync("/api/v1/widget/visitor/reply-address", new { email = "x@example.org" }, Ct)));
        }

        var inbox = (await JsonAsync(await ben.GetAsync($"/api/v1/organizations/{org}/support"))).EnumerateArray()
            .ToDictionary(i => i.GetProperty("caseNumber").GetInt64());
        Assert.Equal("dora@example.org", inbox[1].GetProperty("replyEmail").GetString());
        Assert.Equal(JsonValueKind.Null, inbox[2].GetProperty("replyEmail").ValueKind);

        // Staff find a case by its reference; a bare number also matches names that contain it.
        async Task<List<long>> SearchAsync(string text) =>
            (await JsonAsync(await ben.GetAsync($"/api/v1/organizations/{org}/support/inbox?q={Uri.EscapeDataString(text)}&take=20"))).GetProperty("items")
                .EnumerateArray().Select(i => i.GetProperty("conversation").GetProperty("caseNumber").GetInt64()).ToList();
        Assert.Equal([2L], await SearchAsync("#2"));
        Assert.Contains(2L, await SearchAsync("2"));
        Assert.Empty(await SearchAsync("#3"));

        // Once Ben takes the first case its visitor sees who answers, and the second moves up.
        AssertStatus(HttpStatusCode.OK, await ben.PostAsync($"/api/v1/support/conversations/{inbox[1].GetProperty("conversationId").GetGuid()}/claim"));
        firstCase = await CaseAsync(first);
        Assert.Equal((benId, JsonValueKind.Null), (firstCase.GetProperty("assignedTo").GetProperty("id").GetGuid(), firstCase.GetProperty("queuePosition").ValueKind));
        Assert.Equal(1, (await CaseAsync(second)).GetProperty("queuePosition").GetInt32());

        // Removing the hours opens the widget again.
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, widgetPath, new { businessHours = new { enabled = false } }));
        config = await JsonAsync(await anonymous.GetAsync($"/api/v1/widget/{widget}/config", Ct));
        Assert.Equal((true, JsonValueKind.Null), (config.GetProperty("open").GetBoolean(), config.GetProperty("opensAtUtc").ValueKind));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Widgets_report_the_sites_they_load_on_and_owners_follow_a_test_conversation_to_the_inbox(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, new() { ["Widgets:AnonymousSessionsPerHourPerAddress"] = "100" });
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana; using var _2 = ben;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/members/{benId}/support-agent", new { supportAgent = true }));
        var widget = (await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{org}/widgets", new { name = "Shop" }))).GetProperty("widget").GetProperty("id").GetGuid();
        var widgetPath = $"/api/v1/organizations/{org}/widgets/{widget}";
        using var anonymous = api.CreateHttpsClient();

        // A switched-off widget cannot be tried; only managers may start a test.
        Assert.Equal("widget_test_needs_enabled", await ErrorCodeAsync(await ana.PostAsync($"{widgetPath}/test-session", new { language = "en" })));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, widgetPath,
            new { allowedOrigins = new[] { "https://shop.example.org", "https://www.shop.example.org" }, responderIds = new[] { benId }, enabled = true }));
        Assert.False((await ben.PostAsync($"{widgetPath}/test-session", new { language = "en" })).IsSuccessStatusCode);

        // The installation's own pages may frame the chat for the test.
        var policy = await anonymous.GetAsync($"/api/v1/widget/{widget}/frame-policy", Ct);
        Assert.Equal("'self' https://shop.example.org https://www.shop.example.org", Assert.Single(policy.Headers.GetValues("X-ChatX-Frame-Ancestors")));

        // Install check: a page view on an allowed site marks it; other sites are ignored, repeats are throttled.
        async Task<List<(string Origin, DateTimeOffset Last)>> SeenAsync() =>
            (await JsonAsync(await ana.GetAsync(widgetPath))).GetProperty("installations").EnumerateArray()
                .Select(i => (i.GetProperty("origin").GetString()!, i.GetProperty("lastSeenAtUtc").GetDateTimeOffset())).ToList();
        Assert.Empty(await SeenAsync());
        AssertStatus(HttpStatusCode.OK, await anonymous.GetAsync($"/api/v1/widget/{widget}/config?origin={Uri.EscapeDataString("https://SHOP.example.org")}", Ct));
        AssertStatus(HttpStatusCode.OK, await anonymous.GetAsync($"/api/v1/widget/{widget}/config?origin={Uri.EscapeDataString("https://evil.example")}", Ct));
        AssertStatus(HttpStatusCode.OK, await anonymous.GetAsync($"/api/v1/widget/{widget}/config", Ct));
        var seen = Assert.Single(await SeenAsync());
        Assert.Equal("https://shop.example.org", seen.Origin);
        AssertStatus(HttpStatusCode.OK, await anonymous.GetAsync($"/api/v1/widget/{widget}/config?origin={Uri.EscapeDataString("https://shop.example.org")}", Ct));
        Assert.Equal(seen, Assert.Single(await SeenAsync()));

        // The owner chats as a test visitor; the case reaches the inbox marked as a test.
        var started = await JsonAsync(await ana.PostAsync($"{widgetPath}/test-session", new { language = "en" }));
        Assert.Equal(("Test visitor", false), (started.GetProperty("displayName").GetString(), started.GetProperty("identified").GetBoolean()));
        using var tester = api.CreateHttpsClient();
        tester.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", started.GetProperty("token").GetString());
        AssertStatus(HttpStatusCode.Created, await tester.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = "t1", body = "Testing the chat" }, Ct));
        var testCase = (await JsonAsync(await tester.GetAsync("/api/v1/widget/visitor/conversation", Ct))).GetProperty("case");
        Assert.Equal(1L, testCase.GetProperty("caseNumber").GetInt64());

        using var real = api.CreateHttpsClient();
        var session = await JsonAsync(await real.PostAsJsonAsync($"/api/v1/widget/{widget}/sessions", new { parentOrigin = "https://www.shop.example.org" }, Ct));
        real.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
        AssertStatus(HttpStatusCode.Created, await real.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = "r1", body = "A real question" }, Ct));

        var inbox = (await JsonAsync(await ben.GetAsync($"/api/v1/organizations/{org}/support"))).EnumerateArray()
            .ToDictionary(i => i.GetProperty("caseNumber").GetInt64());
        Assert.Equal((true, "Test visitor"), (inbox[1].GetProperty("isTest").GetBoolean(), inbox[1].GetProperty("visitorName").GetString()));
        Assert.False(inbox[2].GetProperty("isTest").GetBoolean());

        // Tests work for widgets that only serve signed-in customers, and end with their session.
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, widgetPath, new { allowAnonymous = false }));
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{widgetPath}/test-session", new { language = "es" }));
        AssertStatus(HttpStatusCode.NoContent, await tester.DeleteAsync("/api/v1/widget/visitor/session", Ct));
        AssertStatus(HttpStatusCode.Unauthorized, await tester.GetAsync("/api/v1/widget/visitor/conversation", Ct));

        // Sites no longer allowed drop out of the check.
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, widgetPath, new { allowedOrigins = new[] { "https://www.shop.example.org" } }));
        Assert.Empty(await SeenAsync());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Support_cases_take_priorities_and_tags_and_the_team_keeps_saved_replies(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, new() { ["Widgets:AnonymousSessionsPerHourPerAddress"] = "100" });
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, _) = await SignedInAsync(api, "carl@example.org", "Carl");
        using var _1 = ana; using var _2 = ben; using var _3 = carl;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"), (carl, "carl@example.org"));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/members/{benId}/support-agent", new { supportAgent = true }));
        var widget = (await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{org}/widgets", new { name = "Shop" }))).GetProperty("widget").GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/widgets/{widget}",
            new { allowedOrigins = new[] { "https://shop.example.org" }, responderIds = new[] { benId }, enabled = true }));
        for (var i = 1; i <= 3; i++)
        {
            using var visitor = api.CreateHttpsClient();
            var session = await JsonAsync(await visitor.PostAsJsonAsync($"/api/v1/widget/{widget}/sessions", new { parentOrigin = "https://shop.example.org" }, Ct));
            visitor.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
            AssertStatus(HttpStatusCode.Created, await visitor.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = $"m{i}", body = $"Question {i}" }, Ct));
        }

        var support = $"/api/v1/organizations/{org}/support";
        var cases = (await JsonAsync(await ben.GetAsync(support))).EnumerateArray()
            .ToDictionary(i => i.GetProperty("caseNumber").GetInt64(), i => i.GetProperty("conversationId").GetGuid());
        string CasePath(long number) => $"/api/v1/support/conversations/{cases[number]}";
        var first = await JsonAsync(await ben.GetAsync(support));
        Assert.All(first.EnumerateArray(), i => Assert.Equal(("normal", 0), (i.GetProperty("priority").GetString(), i.GetProperty("tags").GetArrayLength())));

        // Priority: internal, one of four.
        var urgent = await JsonAsync(await ben.SendAsync(HttpMethod.Put, $"{CasePath(3)}/priority", new { priority = "urgent" }));
        Assert.Equal("urgent", urgent.GetProperty("priority").GetString());
        AssertStatus(HttpStatusCode.OK, await ben.SendAsync(HttpMethod.Put, $"{CasePath(2)}/priority", new { priority = "high" }));
        Assert.Equal("support_priority_invalid", await ErrorCodeAsync(await ben.SendAsync(HttpMethod.Put, $"{CasePath(1)}/priority", new { priority = "asap" })));

        // Tags: normalized, limited, suggested by use.
        var tagged = await JsonAsync(await ben.SendAsync(HttpMethod.Put, $"{CasePath(1)}/tags", new { tags = new[] { "Billing", " late  delivery ", "billing" } }));
        Assert.Equal(["billing", "late delivery"], tagged.GetProperty("tags").EnumerateArray().Select(t => t.GetString()));
        AssertStatus(HttpStatusCode.OK, await ben.SendAsync(HttpMethod.Put, $"{CasePath(3)}/tags", new { tags = new[] { "billing" } }));
        Assert.Equal("support_tag_invalid", await ErrorCodeAsync(await ben.SendAsync(HttpMethod.Put, $"{CasePath(2)}/tags", new { tags = new[] { "#2" } })));
        Assert.Equal("support_tags_too_many", await ErrorCodeAsync(await ben.SendAsync(HttpMethod.Put, $"{CasePath(2)}/tags",
            new { tags = Enumerable.Range(1, 11).Select(i => $"t{i}").ToArray() })));
        var tags = (await JsonAsync(await ben.GetAsync($"{support}/tags"))).EnumerateArray()
            .Select(t => (t.GetProperty("tag").GetString(), t.GetProperty("cases").GetInt32())).ToList();
        Assert.Equal([("billing", 2), ("late delivery", 1)], tags);

        // The inbox filters by tag and priority, searches tags and sorts the most urgent first.
        async Task<List<long>> InboxAsync(string query) =>
            (await JsonAsync(await ben.GetAsync($"{support}/inbox?status=open&take=20&{query}"))).GetProperty("items").EnumerateArray()
                .Select(i => i.GetProperty("conversation").GetProperty("caseNumber").GetInt64()).ToList();
        Assert.Equal([1L, 3L], (await InboxAsync("tag=Billing")).Order());
        Assert.Equal([3L], await InboxAsync("priority=urgent"));
        Assert.Equal([1L], await InboxAsync("q=delivery"));
        Assert.Equal([3L, 2L, 1L], await InboxAsync("sort=priority"));
        Assert.Equal("support_priority_invalid", await ErrorCodeAsync(await ben.GetAsync($"{support}/inbox?priority=soon")));

        // A member outside support cannot change cases.
        Assert.False((await carl.SendAsync(HttpMethod.Put, $"{CasePath(1)}/priority", new { priority = "low" })).IsSuccessStatusCode);
        Assert.False((await carl.SendAsync(HttpMethod.Put, $"{CasePath(1)}/tags", new { tags = new[] { "x" } })).IsSuccessStatusCode);

        // Saved replies: kept by the people who manage support, read by the support area.
        var created = await ben.PostAsync($"{support}/saved-replies", new { title = "  Password   reset ", body = "Hi {{customer}}, use the reset link." });
        AssertStatus(HttpStatusCode.Created, created);
        var reply = await JsonAsync(created);
        var replyPath = $"{support}/saved-replies/{reply.GetProperty("id").GetGuid()}";
        Assert.Equal("Password reset", reply.GetProperty("title").GetString());
        Assert.Equal("saved_reply_title_required", await ErrorCodeAsync(await ben.PostAsync($"{support}/saved-replies", new { title = " ", body = "x" })));
        Assert.Equal("saved_reply_body_required", await ErrorCodeAsync(await ben.PostAsync($"{support}/saved-replies", new { title = "Empty", body = " " })));
        AssertStatus(HttpStatusCode.Forbidden, await carl.PostAsync($"{support}/saved-replies", new { title = "Mine", body = "Text" }));
        AssertStatus(HttpStatusCode.Forbidden, await carl.SendAsync(HttpMethod.Delete, replyPath));

        var updated = await JsonAsync(await ana.SendAsync(HttpMethod.Put, replyPath, new { title = "Reset your password", body = "Hi {{customer}}, here is the link." }));
        Assert.Equal("Reset your password", updated.GetProperty("title").GetString());
        var listed = Assert.Single((await JsonAsync(await ben.GetAsync($"{support}/saved-replies"))).EnumerateArray());
        Assert.Equal("Hi {{customer}}, here is the link.", listed.GetProperty("body").GetString());

        AssertStatus(HttpStatusCode.NoContent, await ben.SendAsync(HttpMethod.Delete, replyPath));
        Assert.Empty((await JsonAsync(await ben.GetAsync($"{support}/saved-replies"))).EnumerateArray());
        Assert.Equal("saved_reply_not_found", await ErrorCodeAsync(await ben.SendAsync(HttpMethod.Delete, replyPath)));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Supervisors_see_first_replies_abandonment_handoffs_and_the_queue_against_targets(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, new() { ["Widgets:AnonymousSessionsPerHourPerAddress"] = "100" });
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, _) = await SignedInAsync(api, "carl@example.org", "Carl");
        using var _1 = ana; using var _2 = ben; using var _3 = carl;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"), (carl, "carl@example.org"));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/members/{benId}/support-agent", new { supportAgent = true }));
        var widget = (await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{org}/widgets", new { name = "Shop" }))).GetProperty("widget").GetProperty("id").GetGuid();
        var widgetPath = $"/api/v1/organizations/{org}/widgets/{widget}";
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, widgetPath,
            new { allowedOrigins = new[] { "https://shop.example.org" }, responderIds = new[] { benId }, enabled = true }));
        for (var i = 1; i <= 3; i++)
        {
            using var visitor = api.CreateHttpsClient();
            var session = await JsonAsync(await visitor.PostAsJsonAsync($"/api/v1/widget/{widget}/sessions", new { parentOrigin = "https://shop.example.org" }, Ct));
            visitor.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
            AssertStatus(HttpStatusCode.Created, await visitor.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = $"m{i}", body = $"Question {i}" }, Ct));
        }

        // A test conversation is left out of the numbers.
        using (var tester = api.CreateHttpsClient())
        {
            var started = await JsonAsync(await ana.PostAsync($"{widgetPath}/test-session", new { language = "en" }));
            tester.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", started.GetProperty("token").GetString());
            AssertStatus(HttpStatusCode.Created, await tester.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = "t", body = "Testing" }, Ct));
        }

        var support = $"/api/v1/organizations/{org}/support";
        async Task<Dictionary<long, JsonElement>> CasesAsync() =>
            (await JsonAsync(await ben.GetAsync(support))).EnumerateArray().Where(c => !c.GetProperty("isTest").GetBoolean())
                .ToDictionary(c => c.GetProperty("caseNumber").GetInt64());
        var cases = await CasesAsync();
        string CasePath(long number) => $"/api/v1/support/conversations/{cases[number].GetProperty("conversationId").GetGuid()}";

        // Unanswered cases show when the first reply is due: the case start plus its priority's target.
        var due = cases[1].GetProperty("firstResponseDueAtUtc").GetDateTimeOffset() - cases[1].GetProperty("createdAtUtc").GetDateTimeOffset();
        Assert.Equal(TimeSpan.FromHours(4), due);
        AssertStatus(HttpStatusCode.OK, await ben.SendAsync(HttpMethod.Put, $"{CasePath(2)}/priority", new { priority = "urgent" }));

        // Case 1: Ben takes it, answers and hands it to Ana. Case 3: resolved without a reply.
        AssertStatus(HttpStatusCode.OK, await ben.PostAsync($"{CasePath(1)}/claim"));
        AssertStatus(HttpStatusCode.Created, await ben.PostAsync($"/api/v1/conversations/{cases[1].GetProperty("conversationId").GetGuid()}/messages",
            new { clientMessageId = "r1", body = "Happy to help." }));
        AssertStatus(HttpStatusCode.OK, await ben.SendAsync(HttpMethod.Put, $"{CasePath(1)}/assignee", new { assigneeId = anaId, note = "Ana knows billing." }));
        AssertStatus(HttpStatusCode.OK, await ben.SendAsync(HttpMethod.Put, $"{CasePath(3)}/status", new { status = "closed" }));

        cases = await CasesAsync();
        Assert.NotEqual(JsonValueKind.Null, cases[1].GetProperty("firstResponseAtUtc").ValueKind);
        Assert.Equal(JsonValueKind.Null, cases[1].GetProperty("firstResponseDueAtUtc").ValueKind);
        var urgentDue = cases[2].GetProperty("firstResponseDueAtUtc").GetDateTimeOffset() - cases[2].GetProperty("createdAtUtc").GetDateTimeOffset();
        Assert.Equal(TimeSpan.FromMinutes(15), urgentDue);

        var metrics = await JsonAsync(await ana.GetAsync($"{support}/metrics?days=7"));
        Assert.Equal((3, 1, 1, 1, 1), (metrics.GetProperty("cases").GetInt32(), metrics.GetProperty("responded").GetInt32(),
            metrics.GetProperty("withinTarget").GetInt32(), metrics.GetProperty("abandoned").GetInt32(), metrics.GetProperty("handoffs").GetInt32()));
        Assert.True(metrics.GetProperty("medianFirstResponseSeconds").GetDouble() >= 0);
        var queue = metrics.GetProperty("queue");
        Assert.Equal((1, 0, 1), (queue.GetProperty("waiting").GetInt32(), queue.GetProperty("overdue").GetInt32(),
            queue.GetProperty("byPriority").GetProperty("urgent").GetInt32()));
        Assert.Equal(cases[2].GetProperty("createdAtUtc").GetDateTimeOffset(), queue.GetProperty("oldestWaitingSinceUtc").GetDateTimeOffset());
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync($"{support}/metrics"));
        AssertStatus(HttpStatusCode.Forbidden, await carl.GetAsync($"{support}/metrics"));
        AssertStatus(HttpStatusCode.BadRequest, await ana.GetAsync($"{support}/metrics?days=0"));

        // Targets: everyone in support reads them; owners and administrators change them.
        var targets = await JsonAsync(await ben.GetAsync($"{support}/targets"));
        Assert.Equal((1440, 240, 60, 15), (targets.GetProperty("low").GetInt32(), targets.GetProperty("normal").GetInt32(),
            targets.GetProperty("high").GetInt32(), targets.GetProperty("urgent").GetInt32()));
        AssertStatus(HttpStatusCode.Forbidden, await ben.SendAsync(HttpMethod.Put, $"{support}/targets", new { urgent = 5 }));
        Assert.Equal("support_target_invalid", await ErrorCodeAsync(await ana.SendAsync(HttpMethod.Put, $"{support}/targets", new { urgent = 0 })));
        targets = await JsonAsync(await ana.SendAsync(HttpMethod.Put, $"{support}/targets", new { urgent = 5 }));
        Assert.Equal((240, 5), (targets.GetProperty("normal").GetInt32(), targets.GetProperty("urgent").GetInt32()));
        cases = await CasesAsync();
        Assert.Equal(TimeSpan.FromMinutes(5),
            cases[2].GetProperty("firstResponseDueAtUtc").GetDateTimeOffset() - cases[2].GetProperty("createdAtUtc").GetDateTimeOffset());
    }

    [Fact]
    public async Task Organization_support_permissions_come_from_group_roles_and_deny_overrides_allow()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (carl, carlId) = await SignedInAsync(api, "carl@example.org", "Carl");
        using var _1 = ana;
        using var _2 = carl;
        var organizationId = await CreateOrganizationAsync(ana, (carl, "carl@example.org"));
        var widget = (await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{organizationId}/widgets", new { name = "Support" })))
            .GetProperty("widget").GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{organizationId}/widgets/{widget}",
            new { allowedOrigins = new[] { "https://shop.example.org" }, responderIds = new[] { anaId }, enabled = true }));
        using var visitor = api.CreateHttpsClient();
        var session = await JsonAsync(await visitor.PostAsJsonAsync($"/api/v1/widget/{widget}/sessions", new { parentOrigin = "https://shop.example.org" }, Ct));
        visitor.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
        AssertStatus(HttpStatusCode.Created, await visitor.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = "v1", body = "Need help" }, Ct));
        var inbox = $"/api/v1/organizations/{organizationId}/support";
        var conversationId = (await JsonAsync(await ana.GetAsync(inbox))).EnumerateArray().Single().GetProperty("conversationId").GetGuid();

        // Existing behavior remains until this organization configures a support decision.
        Assert.Empty((await JsonAsync(await carl.GetAsync(inbox))).EnumerateArray());
        Assert.Equal("conversation_not_found", await ErrorCodeAsync(await carl.PostAsync($"/api/v1/support/conversations/{conversationId}/claim")));

        var access = $"/api/v1/organizations/{organizationId}/access-control";
        var readerRoleResponse = await ana.PostAsync(access + "/roles", new
        {
            name = "Support operators",
            permissions = new[]
            {
                new { key = "support.access", effect = "allow" },
                new { key = "support.cases.read", effect = "allow" },
            },
        });
        AssertStatus(HttpStatusCode.Created, readerRoleResponse, await readerRoleResponse.Content.ReadAsStringAsync(Ct));
        var roleId = (await JsonAsync(readerRoleResponse)).GetProperty("id").GetGuid();
        var groupResponse = await ana.PostAsync(access + "/groups", new { name = "Support team" });
        AssertStatus(HttpStatusCode.Created, groupResponse);
        var groupId = (await JsonAsync(groupResponse)).GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{access}/roles/{roleId}/groups/{groupId}"));
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{access}/groups/{groupId}/members/{carlId}"));
        Assert.Single((await JsonAsync(await carl.GetAsync(inbox))).EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await carl.PostAsync($"/api/v1/support/conversations/{conversationId}/claim")).StatusCode);

        var managerResponse = await ana.PostAsync(access + "/roles", new
        {
            name = "Support case managers",
            permissions = new[] { new { key = "support.cases.manage", effect = "allow" } },
        });
        AssertStatus(HttpStatusCode.Created, managerResponse, await managerResponse.Content.ReadAsStringAsync(Ct));
        var managerRoleId = (await JsonAsync(managerResponse)).GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{access}/roles/{managerRoleId}/groups/{groupId}"));
        AssertStatus(HttpStatusCode.OK, await carl.PostAsync($"/api/v1/support/conversations/{conversationId}/claim"));

        var denyResponse = await ana.PostAsync(access + "/roles", new
        {
            name = "Support restricted",
            permissions = new[] { new { key = "support.access", effect = "deny" } },
        });
        AssertStatus(HttpStatusCode.Created, denyResponse, await denyResponse.Content.ReadAsStringAsync(Ct));
        var denyRoleId = (await JsonAsync(denyResponse)).GetProperty("id").GetGuid();
        var denyGroupResponse = await ana.PostAsync(access + "/groups", new { name = "Support restrictions" });
        AssertStatus(HttpStatusCode.Created, denyGroupResponse);
        var denyGroupId = (await JsonAsync(denyGroupResponse)).GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{access}/roles/{denyRoleId}/groups/{denyGroupId}"));
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{access}/groups/{denyGroupId}/members/{carlId}"));
        Assert.Equal(HttpStatusCode.Forbidden, (await carl.GetAsync(inbox)).StatusCode);
        Assert.Equal("conversation_not_found", await ErrorCodeAsync(await carl.GetAsync($"/api/v1/support/conversations/{conversationId}/history")));
        Assert.Equal("conversation_not_found", await ErrorCodeAsync(await carl.GetAsync($"/api/v1/conversations/{conversationId}/history")));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Support_inbox_pages_subjects_notes_and_pending(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, carlId) = await SignedInAsync(api, "carl@example.org", "Carl");
        var (dan, _) = await SignedInAsync(api, "dan@example.org", "Dan");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = carl;
        using var _4 = dan;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"), (carl, "carl@example.org"), (dan, "dan@example.org"));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/members/{carlId}/support-agent", new { supportAgent = true }));

        // Two customers write through a widget Ben answers.
        var widget = (await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{org}/widgets", new { name = "Website chat" }))).GetProperty("widget").GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/widgets/{widget}",
            new { allowedOrigins = new[] { "https://shop.example.org" }, responderIds = new[] { benId }, enabled = true }));
        async Task<HttpClient> CustomerAsync(string body)
        {
            var client = api.CreateHttpsClient();
            var session = await JsonAsync(await client.PostAsJsonAsync($"/api/v1/widget/{widget}/sessions", new { parentOrigin = "https://shop.example.org" }, Ct));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
            AssertStatus(HttpStatusCode.Created, await client.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = "c1", body }, Ct));
            return client;
        }

        using var first = await CustomerAsync("Where is my order?\nIt was due on Monday.");
        using var second = await CustomerAsync("Can I change my address?");
        var inbox = $"/api/v1/organizations/{org}/support/inbox";

        // A page with totals per status, the first line as the title and the newest message as the preview.
        var page = await JsonAsync(await carl.GetAsync(inbox));
        Assert.Equal((2, 2, 0, 0, 2), (page.GetProperty("total").GetInt32(), page.GetProperty("counts").GetProperty("open").GetInt32(),
            page.GetProperty("counts").GetProperty("pending").GetInt32(), page.GetProperty("counts").GetProperty("closed").GetInt32(),
            page.GetProperty("counts").GetProperty("all").GetInt32()));
        Assert.Equal(2, page.GetProperty("counts").GetProperty("unassignedOpen").GetInt32());
        var oldest = page.GetProperty("items")[0];
        Assert.Equal("Where is my order?", oldest.GetProperty("title").GetString());
        Assert.True(oldest.GetProperty("lastMessage").GetProperty("fromCustomer").GetBoolean());
        var orderId = oldest.GetProperty("conversation").GetProperty("conversationId").GetGuid();
        Assert.Equal("Can I change my address?", (await JsonAsync(await carl.GetAsync($"{inbox}?sort=newest"))).GetProperty("items")[0].GetProperty("title").GetString());
        var one = await JsonAsync(await carl.GetAsync($"{inbox}?take=1&skip=1"));
        Assert.Equal((1, 2), (one.GetProperty("items").GetArrayLength(), one.GetProperty("total").GetInt32()));
        Assert.Equal(HttpStatusCode.BadRequest, (await carl.GetAsync($"{inbox}?sort=sideways")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await carl.GetAsync($"{inbox}?take=0")).StatusCode);
        Assert.Equal(2, (await JsonAsync(await carl.GetAsync($"{inbox}?assignment=unassigned"))).GetProperty("total").GetInt32());
        Assert.Equal(0, (await JsonAsync(await carl.GetAsync($"{inbox}?assignment=assigned"))).GetProperty("total").GetInt32());

        // The subject replaces the title and is searchable.
        var titled = await JsonAsync(await carl.SendAsync(HttpMethod.Put, $"/api/v1/support/conversations/{orderId}/subject", new { subject = "Late order 1234" }));
        Assert.Equal("Late order 1234", titled.GetProperty("subject").GetString());
        var found = await JsonAsync(await carl.GetAsync($"{inbox}?q=order%201234"));
        Assert.Equal(("Late order 1234", 1), (found.GetProperty("items")[0].GetProperty("title").GetString(), found.GetProperty("total").GetInt32()));

        // Support staff read the history before taking part; other members cannot.
        Assert.Contains("Where is my order?", await (await carl.GetAsync($"/api/v1/support/conversations/{orderId}/history")).Content.ReadAsStringAsync(Ct),
            StringComparison.Ordinal);
        Assert.Equal("conversation_not_found", await ErrorCodeAsync(await dan.GetAsync($"/api/v1/support/conversations/{orderId}/history")));

        // Internal notes: for the team only, never in the history or the customer's view.
        var note = await carl.PostAsync($"/api/v1/support/conversations/{orderId}/notes", new { body = "Checking with the warehouse." });
        AssertStatus(HttpStatusCode.Created, note);
        var notes = (await JsonAsync(await ben.GetAsync($"/api/v1/support/conversations/{orderId}/notes"))).EnumerateArray().ToList();
        Assert.Equal(("Checking with the warehouse.", "Carl"), (notes.Single().GetProperty("body").GetString(),
            notes.Single().GetProperty("author").GetProperty("displayName").GetString()));
        Assert.Equal("conversation_not_found", await ErrorCodeAsync(await dan.GetAsync($"/api/v1/support/conversations/{orderId}/notes")));
        Assert.Equal("note_body_required", await ErrorCodeAsync(await carl.PostAsync($"/api/v1/support/conversations/{orderId}/notes", new { body = "  " })));
        Assert.DoesNotContain("warehouse", await (await ben.GetAsync($"/api/v1/conversations/{orderId}/history")).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.DoesNotContain("warehouse", await (await first.GetAsync("/api/v1/widget/visitor/conversation", Ct)).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // Joining to reply keeps the assignment as it is.
        var joined = await JsonAsync(await carl.PostAsync($"/api/v1/support/conversations/{orderId}/join"));
        Assert.Equal((true, System.Text.Json.JsonValueKind.Null), (joined.GetProperty("participating").GetBoolean(), joined.GetProperty("assignedTo").ValueKind));
        AssertStatus(HttpStatusCode.Created, await carl.PostAsync($"/api/v1/conversations/{orderId}/messages", new { clientMessageId = "r1", body = "Let me check." }));
        Assert.False((await JsonAsync(await carl.GetAsync(inbox))).GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("conversation").GetProperty("conversationId").GetGuid() == orderId).GetProperty("lastMessage").GetProperty("fromCustomer").GetBoolean());

        // Pending waits for the customer, whose next message opens it again.
        var pending = await JsonAsync(await carl.SendAsync(HttpMethod.Put, $"/api/v1/support/conversations/{orderId}/status", new { status = "pending" }));
        Assert.Equal("pending", pending.GetProperty("status").GetString());
        var pendingPage = await JsonAsync(await carl.GetAsync($"{inbox}?status=pending"));
        Assert.Equal((1, 1, 1), (pendingPage.GetProperty("total").GetInt32(), pendingPage.GetProperty("counts").GetProperty("open").GetInt32(),
            pendingPage.GetProperty("counts").GetProperty("pending").GetInt32()));
        AssertStatus(HttpStatusCode.Created, await first.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = "c2", body = "Any news?" }, Ct));
        Assert.Equal(2, (await JsonAsync(await carl.GetAsync(inbox))).GetProperty("counts").GetProperty("open").GetInt32());
    }

    private static async Task<Guid> DefaultWorkspaceAsync(ApiSession owner, Guid organizationId) =>
        (await JsonAsync(await owner.GetAsync($"/api/v1/organizations/{organizationId}/workspaces"))).EnumerateArray().First().GetProperty("id").GetGuid();

    private static async Task AddToWorkspaceAsync(ApiSession admin, Guid organizationId, Guid workspaceId, params Guid[] userIds)
    {
        foreach (var userId in userIds)
        {
            AssertStatus(HttpStatusCode.OK, await admin.PostAsync($"/api/v1/organizations/{organizationId}/workspaces/{workspaceId}/members", new { userId }));
        }
    }

    private static async Task<JsonElement> CreateChannelAsync(ApiSession session, string path, object body)
    {
        var response = await session.PostAsync(path, body);
        AssertStatus(HttpStatusCode.Created, response, await response.Content.ReadAsStringAsync(Ct));
        return await JsonAsync(response);
    }
}
