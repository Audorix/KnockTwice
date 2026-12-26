using System.Text.Json;
using Audorix.KnockTwice.Application.Abstractions;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Conversations;
using Audorix.KnockTwice.Application.Identity;
using Audorix.KnockTwice.Application.Realtime;
using Audorix.KnockTwice.Application.Users;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Domain.Notifications;
using Audorix.KnockTwice.Domain.Users;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Application.Notifications;

/// <summary>
/// Notifications (Phase 15, owner decisions of 2026-11-23), bound from <c>Notifications</c>: email
/// about messages that stay unread, and Web Push to browsers while ChatX is closed.
/// </summary>
public sealed class NotificationSettings
{
    public const string SectionName = "Notifications";

    /// <summary>Live switch for notification emails (people choose batched, daily or off).</summary>
    public bool EmailEnabled { get; set; } = true;

    /// <summary>Live switch for Web Push.</summary>
    public bool PushEnabled { get; set; } = true;

    /// <summary>A message is emailed only after it stayed unread this long.</summary>
    public TimeSpan EmailDelay { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>At most one notification email per person per interval ("batched").</summary>
    public TimeSpan EmailInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>How often the dispatcher runs (push is sent on the next run after a message).</summary>
    public TimeSpan DispatchInterval { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>The "subject" of VAPID (RFC 8292): a mailto: or https: contact for push services. Defaults to App:PublicBaseUrl.</summary>
    public string? PushContact { get; set; }

    /// <summary>Phase 74: push to the Android app through Firebase Cloud Messaging.</summary>
    public FcmSettings Fcm { get; set; } = new();

    /// <summary>Phase 74: push to the iOS app through the Apple Push Notification service.</summary>
    public ApnsSettings Apns { get; set; } = new();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (EmailDelay < TimeSpan.Zero || EmailDelay > TimeSpan.FromDays(1))
        {
            errors.Add("Notifications:EmailDelay must be between 0 and 1 day.");
        }

        if (EmailInterval < TimeSpan.Zero || EmailInterval > TimeSpan.FromDays(7))
        {
            errors.Add("Notifications:EmailInterval must be between 0 and 7 days.");
        }

        if (DispatchInterval < TimeSpan.FromMilliseconds(100) || DispatchInterval > TimeSpan.FromMinutes(10))
        {
            errors.Add("Notifications:DispatchInterval must be between 100 milliseconds and 10 minutes.");
        }

        if (!string.IsNullOrWhiteSpace(PushContact) && !PushContact.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
            && !PushContact.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("Notifications:PushContact must be a mailto: or https: URL.");
        }

        errors.AddRange(Fcm.Validate());
        errors.AddRange(Apns.Validate());
        return errors;
    }
}

/// <summary>
/// Firebase Cloud Messaging (HTTP v1 API) for the Android app, bound from <c>Notifications:Fcm</c>.
/// The service account key comes from the Firebase project the app was built with; without one,
/// Android phones get no push.
/// </summary>
public sealed class FcmSettings
{
    /// <summary>Path to the service account key file (JSON) downloaded from the Firebase console.</summary>
    public string? ServiceAccountFile { get; set; }

    /// <summary>The same key as JSON text (for secrets stores); used when no file is set.</summary>
    public string? ServiceAccountJson { get; set; }

    /// <summary>The FCM API address (changed only for tests).</summary>
    public string Endpoint { get; set; } = "https://fcm.googleapis.com";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ServiceAccountFile) || !string.IsNullOrWhiteSpace(ServiceAccountJson);

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!string.IsNullOrWhiteSpace(ServiceAccountFile) && !File.Exists(ServiceAccountFile))
        {
            errors.Add("Notifications:Fcm:ServiceAccountFile does not exist.");
        }

        if (!Uri.TryCreate(Endpoint, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
        {
            errors.Add("Notifications:Fcm:Endpoint must be an https URL.");
        }

        return errors;
    }
}

/// <summary>
/// The Apple Push Notification service (token-based authentication) for the iOS app, bound from
/// <c>Notifications:Apns</c>. The key (.p8), its id and the team id come from the Apple developer
/// account the app is signed with.
/// </summary>
public sealed class ApnsSettings
{
    /// <summary>Path to the authentication key (.p8) from the Apple developer account.</summary>
    public string? KeyFile { get; set; }

    /// <summary>The same key as PEM text (for secrets stores); used when no file is set.</summary>
    public string? Key { get; set; }

    public string? KeyId { get; set; }

    public string? TeamId { get; set; }

    /// <summary>The app's bundle identifier (the APNs topic).</summary>
    public string BundleId { get; set; } = "com.audorix.knocktwice";

    /// <summary>Use the development service (apps installed from Xcode) instead of production.</summary>
    public bool Sandbox { get; set; }

    /// <summary>Overrides the service address (only for tests).</summary>
    public string? Endpoint { get; set; }

    public bool IsConfigured => (!string.IsNullOrWhiteSpace(KeyFile) || !string.IsNullOrWhiteSpace(Key)) && !string.IsNullOrWhiteSpace(KeyId) && !string.IsNullOrWhiteSpace(TeamId);

    public string ServiceUrl => !string.IsNullOrWhiteSpace(Endpoint) ? Endpoint.TrimEnd('/') : Sandbox ? "https://api.sandbox.push.apple.com" : "https://api.push.apple.com";

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        var anyKey = !string.IsNullOrWhiteSpace(KeyFile) || !string.IsNullOrWhiteSpace(Key);
        if ((anyKey || !string.IsNullOrWhiteSpace(KeyId) || !string.IsNullOrWhiteSpace(TeamId)) && !IsConfigured)
        {
            errors.Add("Notifications:Apns needs KeyFile (or Key), KeyId and TeamId together.");
        }

        if (!string.IsNullOrWhiteSpace(KeyFile) && !File.Exists(KeyFile))
        {
            errors.Add("Notifications:Apns:KeyFile does not exist.");
        }

        if (string.IsNullOrWhiteSpace(BundleId))
        {
            errors.Add("Notifications:Apns:BundleId is required.");
        }

        if (!string.IsNullOrWhiteSpace(Endpoint) && (!Uri.TryCreate(Endpoint, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps))
        {
            errors.Add("Notifications:Apns:Endpoint must be an https URL.");
        }

        return errors;
    }
}

/// <summary>An unread message somebody has not been emailed about yet.</summary>
public sealed record PendingNotice(Guid UserId, Guid ConversationId, Guid EntryId, long Sequence, Guid AuthorId, string? Body, DateTimeOffset CreatedAtUtc);

public sealed record PushQueueEntry(long Id, Guid EntryId);

/// <summary>Notification persistence (implemented by Infrastructure).</summary>
public interface INotificationStore
{
    /// <summary>
    /// Unread messages, created in (<paramref name="createdAfter"/>, <paramref name="createdBefore"/>],
    /// that their recipients have not been emailed about: active participants who did not write
    /// them, whose notification level asks for them (all messages, or only those mentioning them;
    /// never with "nothing"), with email notifications on and a confirmed address. In support conversations
    /// only the assignee (or, unassigned, everyone taking part).
    /// </summary>
    Task<IReadOnlyList<PendingNotice>> ListPendingEmailAsync(DateTimeOffset createdAfter, DateTimeOffset createdBefore, int limit, CancellationToken cancellationToken);

    Task MarkNotifiedAsync(Guid userId, IReadOnlyDictionary<Guid, long> sequences, CancellationToken cancellationToken);

    /// <summary>New messages to push (added with the message; see the database context).</summary>
    Task<IReadOnlyList<PushQueueEntry>> TakePushAsync(int limit, CancellationToken cancellationToken);

    Task CompletePushAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken);

    Task<IReadOnlyList<PushSubscription>> ListSubscriptionsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    Task<PushSubscription?> FindSubscriptionAsync(string endpoint, CancellationToken cancellationToken);

    void Add(PushSubscription subscription);

    void Remove(PushSubscription subscription);

    /// <summary>Phase 74: phones of these people registered for push.</summary>
    Task<IReadOnlyList<NativePushDevice>> ListDevicesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    Task<NativePushDevice?> FindDeviceAsync(string token, CancellationToken cancellationToken);

    void Add(NativePushDevice device);

    void Remove(NativePushDevice device);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public enum PushOutcome
{
    Delivered = 1,

    /// <summary>The push service says the subscription no longer exists (404/410): drop it.</summary>
    Gone = 2,

    /// <summary>Temporary failure (network, 429, 5xx).</summary>
    Failed = 3,
}

/// <summary>Web Push delivery (RFC 8030) with message encryption (RFC 8291) and VAPID (RFC 8292).</summary>
public interface IWebPushSender
{
    /// <summary>The installation's VAPID public key (uncompressed P-256 point, base64url), created on first use.</summary>
    Task<string> GetPublicKeyAsync(CancellationToken cancellationToken);

    Task<PushOutcome> SendAsync(PushSubscription subscription, string payload, CancellationToken cancellationToken);
}

/// <summary>
/// Phase 74: push to the mobile app through Firebase Cloud Messaging (Android) and the Apple Push
/// Notification service (iOS), with the credentials in <see cref="NotificationSettings"/>.
/// </summary>
public interface INativePushSender
{
    /// <summary>Whether this server can push to phones of the platform (its credentials are set).</summary>
    bool Supports(string platform);

    Task<PushOutcome> SendAsync(NativePushDevice device, PushPayload payload, CancellationToken cancellationToken);
}

/// <summary>
/// What a push notification shows (the service worker or the phone renders it). <paramref name="Url"/>
/// is the web app path to open; <paramref name="Tag"/> groups notifications (one per conversation).
/// </summary>
public sealed record PushPayload(string Title, string Body, string Url, string Tag);

public sealed record NotificationRunResult(int Emails, int Pushes)
{
    public bool Any => Emails + Pushes > 0;
}

/// <summary>
/// Sends notifications (Phase 15). Email: messages still unread <see cref="NotificationSettings.EmailDelay"/>
/// after they arrived, for people who are not online, batched into one email at most every
/// <see cref="NotificationSettings.EmailInterval"/> (or once a day for "daily"); each message is
/// emailed once. Push: every new message to its recipients' browsers while they have no open
/// ChatX connection. Both honour mute, the preview setting, deleted accounts and access.
/// </summary>
public sealed class NotificationService(
    INotificationStore store,
    IConversationStore conversations,
    Contacts.IContactStore contacts,
    IUserDirectory directory,
    IUserProfileStore profiles,
    IUserAccountManager accounts,
    IEmailSender email,
    NotificationEmailComposer composer,
    IWebPushSender push,
    INativePushSender native,
    PresenceDirectory presence,
    Sessions.ISessionStore sessions,
    TimeProvider time,
    IOptionsSnapshot<NotificationSettings> settings,
    IOptions<PublicUrlSettings> urls)
{
    private const int Batch = 200;

    public async Task<NotificationRunResult> RunAsync(bool includeEmail, CancellationToken cancellationToken)
    {
        var pushes = await SendPushAsync(cancellationToken).ConfigureAwait(false);
        var emails = includeEmail ? await SendEmailsAsync(cancellationToken).ConfigureAwait(false) : 0;
        return new NotificationRunResult(emails, pushes);
    }

    // ---- Email ---------------------------------------------------------------------------------

    public async Task<int> SendEmailsAsync(CancellationToken cancellationToken)
    {
        var options = settings.Value;
        if (!options.EmailEnabled)
        {
            return 0;
        }

        var now = time.GetUtcNow();
        var pending = await store.ListPendingEmailAsync(now.AddDays(-7), now - options.EmailDelay, 5000, cancellationToken).ConfigureAwait(false);
        var sent = 0;
        foreach (var person in pending.GroupBy(p => p.UserId))
        {
            if (await presence.IsOnlineAsync(person.Key, cancellationToken).ConfigureAwait(false))
            {
                continue; // they see it in the app
            }

            var profile = await profiles.FindAsync(person.Key, cancellationToken).ConfigureAwait(false);
            var account = await accounts.FindByIdAsync(person.Key, cancellationToken).ConfigureAwait(false);
            if (profile is null || profile.IsDeleted || account is not { EmailConfirmed: true, IsDeleted: false, IsVisitor: false }
                || profile.EmailNotifications == UserProfile.EmailOff)
            {
                continue;
            }

            if (IsQuiet(profile, now))
            {
                continue; // Phase 66: sent once quiet hours end
            }

            var wait = profile.EmailNotifications == UserProfile.EmailDaily ? TimeSpan.FromDays(1) : options.EmailInterval;
            if (profile.LastNotificationEmailAtUtc is { } last && now - last < wait)
            {
                continue; // batched into the next email
            }

            var items = await DescribeAsync(person.ToList(), profile.NotificationPreviews, cancellationToken).ConfigureAwait(false);
            if (items.Count == 0)
            {
                continue;
            }

            try
            {
                await email.SendAsync(composer.UnreadMessages(account.Email, profile.DisplayName, profile.UiLanguage, items,
                    urls.Value.Link("conversations"), urls.Value.Link("account")), cancellationToken).ConfigureAwait(false);
            }
            catch (EmailDeliveryException)
            {
                continue; // nothing is marked: the next run tries again
            }

            await store.MarkNotifiedAsync(person.Key, person.GroupBy(p => p.ConversationId).ToDictionary(g => g.Key, g => g.Max(p => p.Sequence)), cancellationToken)
                .ConfigureAwait(false);
            profile.NotificationEmailSent(now);
            await profiles.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            sent++;
        }

        return sent;
    }

    private async Task<IReadOnlyList<UnreadItem>> DescribeAsync(IReadOnlyList<PendingNotice> notices, bool previews, CancellationToken cancellationToken)
    {
        var authors = await directory.GetSummariesAsync(notices.Select(n => n.AuthorId).Distinct().ToList(), cancellationToken).ConfigureAwait(false);
        var items = new List<UnreadItem>();
        foreach (var group in notices.GroupBy(n => n.ConversationId))
        {
            var conversation = await conversations.FindAsync(group.Key, cancellationToken).ConfigureAwait(false);
            if (conversation is null)
            {
                continue;
            }

            var latest = group.OrderByDescending(n => n.Sequence).First();
            var author = authors.GetValueOrDefault(latest.AuthorId);
            var title = conversation.Type == ConversationType.Direct ? author?.DisplayName ?? string.Empty : conversation.Title ?? string.Empty;
            items.Add(new UnreadItem(title, author?.DisplayName ?? string.Empty, group.Count(), previews ? Excerpt(latest.Body) : null, latest.CreatedAtUtc));
        }

        return items.OrderByDescending(i => i.LatestAtUtc).ToList();
    }

    // ---- Push ----------------------------------------------------------------------------------

    public async Task<int> SendPushAsync(CancellationToken cancellationToken)
    {
        var taken = await store.TakePushAsync(Batch, cancellationToken).ConfigureAwait(false);
        if (taken.Count == 0)
        {
            return 0;
        }

        var sent = 0;
        if (settings.Value.PushEnabled)
        {
            var entries = await conversations.FindEntriesAsync(taken.Select(t => t.EntryId).Distinct().ToList(), cancellationToken).ConfigureAwait(false);
            sent = await PushMessagesAsync(entries.Where(e => e is { IsMessage: true, IsDeleted: false }).ToList(), cancellationToken).ConfigureAwait(false);
            sent += await PushAssignmentsAsync(entries.Where(e => e.Kind == ConversationEventKind.Assigned).ToList(), cancellationToken).ConfigureAwait(false);
            sent += await PushContactRequestsAsync(taken.Select(t => t.EntryId).Except(entries.Select(e => e.Id)).ToList(), cancellationToken).ConfigureAwait(false);
        }

        await store.CompletePushAsync(taken.Select(t => t.Id).ToList(), cancellationToken).ConfigureAwait(false);
        return sent;
    }

    /// <summary>
    /// Pushes a batch of new messages (Phase 24: per batch, not per message — each conversation and
    /// its participants are read once, mentions, presence, subscriptions and authors in one go).
    /// </summary>
    private async Task<int> PushMessagesAsync(List<ConversationEvent> entries, CancellationToken cancellationToken)
    {
        if (entries.Count == 0)
        {
            return 0;
        }

        var mentionsByEntry = await conversations.ListMentionedUserIdsAsync(entries.Select(e => e.Id).ToList(), cancellationToken).ConfigureAwait(false);
        var plans = new List<(Conversation Conversation, ConversationEvent Entry, List<Guid> Candidates)>();
        foreach (var group in entries.GroupBy(e => e.ConversationId))
        {
            var conversation = await conversations.FindAsync(group.Key, cancellationToken).ConfigureAwait(false);
            if (conversation is null)
            {
                continue;
            }

            var participants = await conversations.ListActiveParticipantsAsync(conversation.Id, cancellationToken).ConfigureAwait(false);
            foreach (var entry in group)
            {
                // Thread replies that stay in the thread (Phase 16) go only to the thread's followers;
                // mentions (Phase 17) reach the people mentioned unless their level is "nothing".
                var followers = entry.InMainTimeline ? null : (await conversations.ListThreadFollowerIdsAsync(entry.ThreadRootId!.Value, cancellationToken).ConfigureAwait(false)).ToHashSet();
                var mentioned = mentionsByEntry.TryGetValue(entry.Id, out var ids) ? ids.ToHashSet() : [];
                var candidates = participants
                    .Where(p => p.UserId != entry.ActorUserId && !p.IsVisitor && entry.Sequence >= p.VisibleFromSequence)
                    .Where(p => mentioned.Contains(p.UserId)
                        ? p.WantsNotification(mentioned: true)
                        : p.WantsNotification(mentioned: false) && (followers is null || followers.Contains(p.UserId)))
                    .Where(p => conversation.Type != ConversationType.Website || conversation.AssignedToUserId is null || conversation.AssignedToUserId == p.UserId)
                    .Select(p => p.UserId)
                    .ToList();
                if (candidates.Count > 0)
                {
                    plans.Add((conversation, entry, candidates));
                }
            }
        }

        // Online on any instance (Phase 21): the app shows it, no push.
        var everyone = plans.SelectMany(p => p.Candidates).Distinct().ToList();
        if (everyone.Count == 0)
        {
            return 0;
        }

        var online = await presence.OnlineAmongAsync(everyone, cancellationToken).ConfigureAwait(false);
        var offline = everyone.Where(id => !online.Contains(id)).ToList();
        var byUser = await TargetsAsync(offline, cancellationToken).ConfigureAwait(false);
        if (byUser.Count == 0)
        {
            return 0;
        }

        var authors = await directory.GetSummariesAsync(plans.Select(p => p.Entry.ActorUserId).Distinct().ToList(), cancellationToken).ConfigureAwait(false);
        var sent = 0;
        foreach (var (conversation, entry, candidates) in plans)
        {
            var authorName = authors.GetValueOrDefault(entry.ActorUserId)?.DisplayName ?? string.Empty;
            foreach (var userId in candidates.Where(byUser.ContainsKey))
            {
                var profile = await profiles.FindAsync(userId, cancellationToken).ConfigureAwait(false);
                if (profile is null || profile.IsDeleted || IsQuiet(profile, time.GetUtcNow()))
                {
                    continue;
                }

                sent += await DeliverAsync(byUser[userId], BuildPayload(conversation, entry, authorName, profile), cancellationToken).ConfigureAwait(false);
            }
        }

        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return sent;
    }

    /// <summary>Where one person's notifications go: browsers (Web Push) and phones (Phase 74).</summary>
    private sealed record PushTargets(List<PushSubscription> Browsers, List<NativePushDevice> Phones);

    private async Task<Dictionary<Guid, PushTargets>> TargetsAsync(List<Guid> userIds, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return [];
        }

        var browsers = await store.ListSubscriptionsAsync(userIds, cancellationToken).ConfigureAwait(false);
        var phones = await store.ListDevicesAsync(userIds, cancellationToken).ConfigureAwait(false);
        return browsers.Select(b => b.UserId).Concat(phones.Select(p => p.UserId)).Distinct()
            .ToDictionary(id => id, id => new PushTargets(browsers.Where(b => b.UserId == id).ToList(), phones.Where(p => p.UserId == id).ToList()));
    }

    /// <summary>Sends one notification to the browsers and phones of one person; drops those whose sign-in or token ended. The caller saves.</summary>
    private async Task<int> DeliverAsync(PushTargets? targets, PushPayload payload, CancellationToken cancellationToken)
    {
        if (targets is null)
        {
            return 0;
        }

        var json = JsonSerializer.Serialize(payload, PayloadJson);
        var sent = 0;
        foreach (var subscription in targets.Browsers)
        {
            // The browser's sign-in ended (signed out, revoked or expired): it gets nothing more.
            if (!await SessionActiveAsync(subscription.SessionId, subscription.UserId, cancellationToken).ConfigureAwait(false))
            {
                store.Remove(subscription);
                continue;
            }

            switch (await push.SendAsync(subscription, json, cancellationToken).ConfigureAwait(false))
            {
                case PushOutcome.Delivered:
                    subscription.Delivered(time.GetUtcNow());
                    sent++;
                    break;
                case PushOutcome.Gone:
                    store.Remove(subscription);
                    break;
                default:
                    if (subscription.Failed())
                    {
                        store.Remove(subscription);
                    }

                    break;
            }
        }

        foreach (var phone in targets.Phones)
        {
            if (!native.Supports(phone.Platform))
            {
                continue; // this server has no credentials for the platform (kept for when it does)
            }

            if (!await SessionActiveAsync(phone.SessionId, phone.UserId, cancellationToken).ConfigureAwait(false))
            {
                store.Remove(phone);
                continue;
            }

            switch (await native.SendAsync(phone, payload, cancellationToken).ConfigureAwait(false))
            {
                case PushOutcome.Delivered:
                    phone.Delivered(time.GetUtcNow());
                    sent++;
                    break;
                case PushOutcome.Gone:
                    store.Remove(phone);
                    break;
                default:
                    if (phone.Failed())
                    {
                        store.Remove(phone);
                    }

                    break;
            }
        }

        return sent;
    }

    private async Task<bool> SessionActiveAsync(Guid sessionId, Guid userId, CancellationToken cancellationToken) =>
        await sessions.FindAsync(sessionId, cancellationToken).ConfigureAwait(false) is { } session
        && session.UserId == userId && session.IsActive(time.GetUtcNow());

    // ---- Support assignments (Phase 66) ---------------------------------------------------------

    /// <summary>
    /// Whether an "assigned" history entry should alert the assignee: routing gave them the case, or
    /// someone else assigned it to them. Taking a case yourself is not news to you.
    /// </summary>
    public static bool AlertsAssignee(ConversationEvent entry) =>
        entry is { Kind: ConversationEventKind.Assigned, SubjectUserId: { } assignee }
        && (assignee != entry.ActorUserId || entry.Text == ConversationService.RoutedAssignmentText);

    /// <summary>Pushes "a support case was assigned to you" to assignees who are not online and want the alert.</summary>
    private async Task<int> PushAssignmentsAsync(List<ConversationEvent> entries, CancellationToken cancellationToken)
    {
        var sent = 0;
        foreach (var entry in entries.Where(AlertsAssignee))
        {
            var assignee = entry.SubjectUserId!.Value;
            var conversation = await conversations.FindAsync(entry.ConversationId, cancellationToken).ConfigureAwait(false);
            if (conversation is not { Type: ConversationType.Website } || conversation.AssignedToUserId != assignee
                || await presence.IsOnlineAsync(assignee, cancellationToken).ConfigureAwait(false))
            {
                continue; // reassigned since, or online: the app shows it
            }

            var profile = await profiles.FindAsync(assignee, cancellationToken).ConfigureAwait(false);
            if (profile is null || profile.IsDeleted || !profile.SupportAssignmentAlerts || IsQuiet(profile, time.GetUtcNow()))
            {
                continue;
            }

            var spanish = profile.UiLanguage == "es";
            var payload = new PushPayload(
                spanish ? "Caso de soporte asignado" : "Support case assigned to you",
                conversation.Title ?? (spanish ? "Chat del sitio web" : "Website chat"),
                $"/support?org={conversation.OrganizationId}&id={conversation.Id}",
                $"support-{conversation.Id}");
            sent += await DeliverAsync((await TargetsAsync([assignee], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(assignee), payload, cancellationToken)
                .ConfigureAwait(false);
        }

        if (sent > 0)
        {
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return sent;
    }

    // ---- Contact requests (Phase 130) -----------------------------------------------------------

    /// <summary>
    /// Pushes "somebody wants to be your contact" to people who are not online. Asking again within a
    /// day (after taking a request back, or a refusal) is not pushed, so nobody can be pestered.
    /// </summary>
    private async Task<int> PushContactRequestsAsync(List<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return 0;
        }

        var sent = 0;
        foreach (var request in (await contacts.FindRequestsAsync(ids, cancellationToken).ConfigureAwait(false)).Where(r => r.IsPending))
        {
            var times = await contacts.ListRequestTimesAsync(request.RequesterId, request.RecipientId, cancellationToken).ConfigureAwait(false);
            if (times.Any(t => t < request.CreatedAtUtc && request.CreatedAtUtc - t < TimeSpan.FromDays(1))
                || await presence.IsOnlineAsync(request.RecipientId, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            var profile = await profiles.FindAsync(request.RecipientId, cancellationToken).ConfigureAwait(false);
            var requester = (await directory.GetSummariesAsync([request.RequesterId], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(request.RequesterId);
            if (profile is null || profile.IsDeleted || requester is null or { Deleted: true } || IsQuiet(profile, time.GetUtcNow()))
            {
                continue;
            }

            var spanish = profile.UiLanguage == "es";
            var payload = new PushPayload(
                spanish ? "Solicitud de contacto" : "Contact request",
                spanish ? $"{requester.DisplayName} quiere añadirle como contacto" : $"{requester.DisplayName} wants to add you as a contact",
                "/contacts?tab=requests",
                $"contact-request-{request.Id}");
            sent += await DeliverAsync((await TargetsAsync([request.RecipientId], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(request.RecipientId), payload, cancellationToken)
                .ConfigureAwait(false);
        }

        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return sent;
    }

    /// <summary>Phase 66: in the person's quiet hours (time zones this server does not know count as UTC).</summary>
    private static bool IsQuiet(UserProfile profile, DateTimeOffset nowUtc) =>
        profile.IsQuietAt(nowUtc, UserProfileService.ResolveTimeZone(profile.QuietHoursTimeZone));

    // ---- Reminders (Phase 20) ------------------------------------------------------------------

    /// <summary>
    /// A reminder came due (owner decision: in the app, by push and by email). People who are online
    /// see it in the app; otherwise it is pushed and, unless their email notifications are off,
    /// emailed. The preview setting decides whether the text is included.
    /// </summary>
    public async Task NotifyReminderAsync(Guid userId, Conversation conversation, ConversationEvent entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentNullException.ThrowIfNull(entry);
        if (await presence.IsOnlineAsync(userId, cancellationToken).ConfigureAwait(false))
        {
            return; // the app shows it
        }

        var profile = await profiles.FindAsync(userId, cancellationToken).ConfigureAwait(false);
        if (profile is null || profile.IsDeleted)
        {
            return;
        }

        var author = (await directory.GetSummariesAsync([entry.ActorUserId], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(entry.ActorUserId);
        var authorName = author?.DisplayName ?? string.Empty;
        var text = profile.NotificationPreviews ? Excerpt(entry.Body) : null;
        var path = $"conversations?id={conversation.Id}&message={entry.Id}" + (entry.InMainTimeline ? string.Empty : $"&thread={entry.ThreadRootId}");
        var options = settings.Value;
        if (options.PushEnabled && !IsQuiet(profile, time.GetUtcNow()))
        {
            var spanish = profile.UiLanguage == "es";
            var payload = new PushPayload(
                spanish ? "Recordatorio" : "Reminder",
                text is null ? (spanish ? $"Mensaje de {authorName}" : $"Message from {authorName}") : $"{authorName}: {text}",
                "/" + path,
                $"reminder-{entry.Id}");
            await DeliverAsync((await TargetsAsync([userId], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(userId), payload, cancellationToken)
                .ConfigureAwait(false);
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        var account = await accounts.FindByIdAsync(userId, cancellationToken).ConfigureAwait(false);
        if (options.EmailEnabled && profile.EmailNotifications != UserProfile.EmailOff && account is { EmailConfirmed: true, IsDeleted: false, IsVisitor: false })
        {
            var title = conversation.Type == ConversationType.Direct ? authorName : conversation.Title ?? authorName;
            try
            {
                await email.SendAsync(composer.Reminder(account.Email, profile.DisplayName, profile.UiLanguage, title, authorName, text, urls.Value.Link(path)),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (EmailDeliveryException)
            {
                // The reminder still shows in the app; email is best effort.
            }
        }
    }

    private static readonly JsonSerializerOptions PayloadJson = new(JsonSerializerDefaults.Web);

    /// <summary>The preview setting decides whether text is included (owner decision); never more than a short excerpt.</summary>
    private static PushPayload BuildPayload(Conversation conversation, ConversationEvent entry, string authorName, UserProfile profile)
    {
        var spanish = profile.UiLanguage == "es";
        var direct = conversation.Type == ConversationType.Direct;
        var title = direct ? authorName : conversation.Title ?? authorName;
        var text = profile.NotificationPreviews ? Excerpt(entry.Body) : null;
        var body = text is null
            ? (spanish ? $"Nuevo mensaje de {authorName}" : $"New message from {authorName}")
            : direct ? text : $"{authorName}: {text}";
        if (string.IsNullOrEmpty(entry.Body) && text is not null)
        {
            body = spanish ? $"{authorName} envió un archivo" : $"{authorName} sent a file";
        }

        return new PushPayload(title, body, $"/conversations?id={conversation.Id}", conversation.Id.ToString());
    }

    /// <summary>Plain text without formatting markers (Phase 19), one line.</summary>
    private static string? Excerpt(string? body) => MessageText.Excerpt(body);

    // ---- Subscriptions -------------------------------------------------------------------------

    public async Task<string?> GetPublicKeyAsync(CancellationToken cancellationToken) =>
        settings.Value.PushEnabled ? await push.GetPublicKeyAsync(cancellationToken).ConfigureAwait(false) : null;

    /// <summary>Registers this browser for the signed-in person (the same browser re-subscribing replaces its keys and owner).</summary>
    public async Task SubscribeAsync(Guid userId, Guid sessionId, string? endpoint, string? p256dh, string? auth, CancellationToken cancellationToken)
    {
        if (!settings.Value.PushEnabled)
        {
            throw new FeatureDisabledException("push_disabled");
        }

        var existing = await store.FindSubscriptionAsync(endpoint?.Trim() ?? string.Empty, cancellationToken).ConfigureAwait(false);
        try
        {
            if (existing is null)
            {
                store.Add(PushSubscription.Create(Guid.CreateVersion7(time.GetUtcNow()), userId, sessionId, endpoint?.Trim() ?? string.Empty, p256dh ?? string.Empty,
                    auth ?? string.Empty, time.GetUtcNow()));
            }
            else
            {
                existing.Renew(userId, sessionId, p256dh ?? string.Empty, auth ?? string.Empty);
            }
        }
        catch (Domain.DomainRuleException ex)
        {
            throw new RequestValidationException(ex.Code == "push_endpoint_invalid" ? "endpoint" : "keys", ex.Code);
        }

        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    // ---- Phones (Phase 74) ----------------------------------------------------------------------

    /// <summary>The platforms this server can push to (<c>android</c>, <c>ios</c>): those with credentials, while push is on.</summary>
    public IReadOnlyList<string> NativePlatforms() => settings.Value.PushEnabled
        ? new[] { NativePushDevice.Android, NativePushDevice.Ios }.Where(native.Supports).ToList()
        : [];

    /// <summary>
    /// Registers the caller's phone. The same token registered again (signed in again, or as
    /// someone else on a shared phone) moves to the new sign-in. Allowed even while this server
    /// has no credentials for the platform, so phones are ready once they are set.
    /// </summary>
    public async Task RegisterDeviceAsync(Guid userId, Guid sessionId, string? platform, string? token, CancellationToken cancellationToken)
    {
        if (!settings.Value.PushEnabled)
        {
            throw new FeatureDisabledException("push_disabled");
        }

        string kind;
        string value;
        try
        {
            kind = NativePushDevice.NormalizePlatform(platform);
            value = NativePushDevice.ValidToken(kind, token);
        }
        catch (Domain.DomainRuleException ex)
        {
            throw new RequestValidationException(ex.Code == "push_platform_invalid" ? "platform" : "token", ex.Code);
        }

        if (await store.FindDeviceAsync(value, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            existing.Renew(userId, sessionId);
        }
        else
        {
            store.Add(NativePushDevice.Create(Guid.CreateVersion7(time.GetUtcNow()), userId, sessionId, kind, value, time.GetUtcNow()));
        }

        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Stops push to the caller's phone (unknown tokens and other people's phones are ignored).</summary>
    public async Task UnregisterDeviceAsync(Guid userId, string? platform, string? token, CancellationToken cancellationToken)
    {
        string value;
        try
        {
            value = NativePushDevice.ValidToken(NativePushDevice.NormalizePlatform(platform), token);
        }
        catch (Domain.DomainRuleException)
        {
            return;
        }

        if (await store.FindDeviceAsync(value, cancellationToken).ConfigureAwait(false) is { } device && device.UserId == userId)
        {
            store.Remove(device);
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Removes this browser's subscription if it belongs to the caller (unknown endpoints are ignored).</summary>
    public async Task UnsubscribeAsync(Guid userId, string? endpoint, CancellationToken cancellationToken)
    {
        if (await store.FindSubscriptionAsync(endpoint?.Trim() ?? string.Empty, cancellationToken).ConfigureAwait(false) is { } subscription && subscription.UserId == userId)
        {
            store.Remove(subscription);
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
