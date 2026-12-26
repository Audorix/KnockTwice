using System.Buffers.Text;
using System.Globalization;
using System.Text;
using Audorix.KnockTwice.Api.Identity;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Conversations;
using Audorix.KnockTwice.Application.Translation;
using Audorix.KnockTwice.Domain.Authorization;
using Audorix.KnockTwice.Contracts.V1.Conversations;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using static Audorix.KnockTwice.Api.Endpoints.OrganizationEndpoints;

namespace Audorix.KnockTwice.Api.Endpoints;

/// <summary><c>/api/v1/conversations</c>: direct and group conversations, participants, history and read state (Phase 5).</summary>
internal static class ConversationEndpoints
{
    private const string CursorPrefix = "s1:";

    public static RouteGroupBuilder MapConversationEndpoints(this RouteGroupBuilder v1)
    {
        var conversations = v1.MapGroup("/conversations").RequireAuthorization().WithTags("Conversations");

        conversations.MapGet(string.Empty, async (HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListAsync(http.User.RequireUserId(), ct)).Select(ToSummary).ToList()))
            .WithSummary("The caller's conversations, most recent activity first, with unread counts.");

        conversations.MapGet("/page", async (string? after, int? limit, bool? archived, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            var size = Math.Clamp(limit ?? ConversationService.DefaultListPageSize, 1, ConversationService.MaxListPageSize);
            var page = await service.ListPageAsync(http.User.RequireUserId(), DecodeListCursor(after), size, ct, archived ?? false);
            return TypedResults.Ok(new ConversationListPageResponse(
                page.Items.Select(ToSummary).ToList(),
                page.Next is { } next ? EncodeListCursor(next) : null,
                page.Next is not null,
                page.Archived));
        }).WithSummary("The caller's conversations a page at a time (default 50, at most 200), in list order, without the caller's own archive; archived=true lists that instead. Pass nextCursor as 'after' for the next page.");

        conversations.MapPost("/direct", async Task<Results<Ok<ConversationSummaryResponse>, Created<ConversationSummaryResponse>>> (
            OpenDirectConversationRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            var (view, created) = await service.OpenDirectAsync(http.User.RequireUserId(), request.UserId, request.OrganizationId, ct);
            var response = ToSummary(view);
            return created
                ? TypedResults.Created($"/api/v1/conversations/{response.Id}", response)
                : TypedResults.Ok(response);
        }).WithSummary("Opens the direct conversation with a contact (or, with organizationId, an organization member). Returns the existing one if it exists.");

        conversations.MapPost("/groups", async (CreateGroupConversationRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            var view = await service.CreateGroupAsync(http.User.RequireUserId(), request.Title, request.OrganizationId, request.UserIds, ct);
            return TypedResults.Created($"/api/v1/conversations/{view.Conversation.Id}", ToSummary(view));
        }).WithSummary("Creates a group. Personal groups may include the caller's contacts; organization groups its active members.");

        conversations.MapGet("/{conversationId:guid}", async (Guid conversationId, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(ToDetail(await service.GetAsync(http.User.RequireUserId(), conversationId, ct))));

        conversations.MapPut("/{conversationId:guid}", async (
            Guid conversationId, UpdateConversationRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(ToDetail(await service.UpdateAsync(http.User.RequireUserId(), conversationId, request.Title, request.Description, ct))))
            .WithSummary("Renames a group or changes its description (owners and administrators).");

        conversations.MapGet("/{conversationId:guid}/history", async (
            Guid conversationId, string? before, int? limit, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            var page = await service.GetHistoryAsync(http.User.RequireUserId(), conversationId, DecodeCursor(before), limit, ct);
            return TypedResults.Ok(new ConversationHistoryResponse(
                page.Items.Select(ToEntry).ToList(),
                page.NextBeforeSequence is { } next ? EncodeCursor(next) : null,
                page.HasMore));
        }).WithSummary("History visible to the caller (from their join), newest page first; items ascending. Pass nextCursor as 'before' for older entries.");

        conversations.MapGet("/{conversationId:guid}/messages/{messageId:guid}/context", async (
            Guid conversationId, Guid messageId, int? size, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            var context = await service.GetMessageContextAsync(http.User.RequireUserId(), conversationId, messageId, size, ct);
            return TypedResults.Ok(new MessageContextResponse(context.Items.Select(ToEntry).ToList(), context.HasOlder, context.HasNewer));
        }).WithSummary("A message with up to 'size' (default 3, at most 20) main-timeline entries before and after it, ascending; never before the caller's join.");

        conversations.MapPost("/{conversationId:guid}/read", async (
            Guid conversationId, MarkConversationReadRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            var unread = await service.MarkReadAsync(http.User.RequireUserId(), conversationId, request.Sequence, ct);
            var (_, me) = await service.RequireAccessAsync(http.User.RequireUserId(), conversationId, ct);
            return TypedResults.Ok(new ConversationReadResponse(me.LastReadSequence, unread));
        }).WithSummary("Moves the caller's read position forward (it never moves back).");

        conversations.MapPost("/{conversationId:guid}/delivered", async (
            Guid conversationId, MarkConversationDeliveredRequest request, HttpContext http, Application.Messaging.MessagingService messaging, CancellationToken ct) =>
            TypedResults.Ok(new ConversationDeliveredResponse(await messaging.MarkDeliveredAsync(http.User.RequireUserId(), conversationId, request.Sequence, ct))))
            .WithSummary("Delivery acknowledgement (ADR-023): a device of the caller received everything up to the sequence.");

        var messages = conversations.MapGroup("/{conversationId:guid}/messages").WithTags("Messages");
        messages.MapPost("/{messageId:guid}/translate", async (
            Guid conversationId, Guid messageId, TranslateMessageRequest request, HttpContext http,
            ConversationService conversationsService, MessageTranslationService translation, ChatXDbContext db, CancellationToken ct) =>
        {
            var context = await conversationsService.GetMessageContextAsync(http.User.RequireUserId(), conversationId, messageId, 0, ct).ConfigureAwait(false);
            var message = context.Items.Single(item => item.Entry.Id == messageId);
            if (message.Entry.DeletedAtUtc is not null || string.IsNullOrWhiteSpace(message.Entry.Body))
                throw new RequestValidationException("message", "translation_text_required");
            var original = message.Entry.Body;
            var language = request.TargetLanguage?.Trim();
            if (string.IsNullOrWhiteSpace(language) || !System.Text.RegularExpressions.Regex.IsMatch(language, "^[a-zA-Z]{2,3}(?:-[a-zA-Z0-9]{2,8})?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                throw new RequestValidationException("targetLanguage", "language_invalid");
            var normalizedLanguage = language.ToLowerInvariant();
            var sourceHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(original)));
            var saved = await db.MessageTranslations.AsNoTracking()
                .Where(item => item.MessageId == messageId && item.TargetLanguage == normalizedLanguage && item.SourceSha256 == sourceHash)
                .OrderByDescending(item => item.CreatedAtUtc)
                .FirstOrDefaultAsync(ct).ConfigureAwait(false);
            if (saved is not null)
                return TypedResults.Ok(new TranslateMessageResponse(saved.TranslatedText, saved.TargetLanguage));

            var result = await translation.TranslateAsync(original, language, ct).ConfigureAwait(false);
            db.MessageTranslations.Add(new StoredMessageTranslation
            {
                Id = Guid.CreateVersion7(),
                MessageId = messageId,
                ConversationId = conversationId,
                TargetLanguage = normalizedLanguage,
                SourceSha256 = sourceHash,
                OriginalText = original,
                TranslatedText = result,
                CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return TypedResults.Ok(new TranslateMessageResponse(result, normalizedLanguage));
        }).RequireAuthorization(Permissions.MessagesTranslate)
            .WithSummary("Returns and saves a translation snapshot for a message the caller can read. The original message is not changed.");

        messages.MapPost(string.Empty, async Task<Results<Ok<ConversationEntryResponse>, Created<ConversationEntryResponse>>> (
            Guid conversationId, SendMessageRequest request, HttpContext http, Application.Messaging.MessagingService messaging, CancellationToken ct) =>
        {
            var (message, created) = await messaging.SendAsync(
                http.User.RequireUserId(), conversationId, request.ClientMessageId, request.Body, request.ReplyToId, ct, request.AttachmentIds,
                request.ThreadRootId, request.AlsoInConversation, request.MentionUserIds,
                documents: request.Documents?.Select(d => new Application.Drives.DocumentReference(d.Provider, d.DriveId, d.ItemId)).ToList());
            var response = ToEntry(message);
            return created
                ? TypedResults.Created($"/api/v1/conversations/{conversationId}/messages/{response.Id}", response)
                : TypedResults.Ok(response);
        }).WithSummary("Sends a plain-text message (optionally a reply, optionally with uploaded attachments). Idempotent by clientMessageId: a retry returns the original with 200.");
        messages.MapPut("/{messageId:guid}", async (
            Guid conversationId, Guid messageId, EditMessageRequest request, HttpContext http, Application.Messaging.MessagingService messaging, CancellationToken ct) =>
            TypedResults.Ok(ToEntry(await messaging.EditAsync(http.User.RequireUserId(), conversationId, messageId, request.Body, ct))))
            .WithSummary("Edits the caller's own message within the edit window (15 minutes by default).");
        messages.MapDelete("/{messageId:guid}", async (
            Guid conversationId, Guid messageId, HttpContext http, Application.Messaging.MessagingService messaging, CancellationToken ct) =>
        {
            await messaging.DeleteAsync(http.User.RequireUserId(), conversationId, messageId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Deletes a message (own messages; group owners and administrators also others'). A tombstone stays in history.");
        messages.MapPost("/{messageId:guid}/restore", async (
            Guid conversationId, Guid messageId, HttpContext http, Application.Messaging.MessagingService messaging, CancellationToken ct) =>
            TypedResults.Ok(ToEntry(await messaging.RestoreAsync(http.User.RequireUserId(), conversationId, messageId, ct))))
            .WithSummary("Restores a message the caller deleted, with its files, while the restore window lasts.");
        messages.MapPost("/{messageId:guid}/documents/{index:int}/copy", async (
            Guid conversationId, Guid messageId, int index, HttpContext http, Application.Messaging.MessagingService messaging, CancellationToken ct) =>
            TypedResults.Ok(ToEntry(await messaging.SaveDocumentCopyAsync(http.User.RequireUserId(), conversationId, messageId, index, ct))))
            .WithSummary("Saves a copy of a linked document as a file of the caller's own message, for everyone in the conversation. The original and the link stay.");
        conversations.MapGet("/{conversationId:guid}/deleted-messages", async (
            Guid conversationId, HttpContext http, Application.Messaging.MessagingService messaging, CancellationToken ct) =>
            TypedResults.Ok(new DeletedMessagesResponse(messaging.RestoreWindowDays,
                (await messaging.ListDeletedAsync(http.User.RequireUserId(), conversationId, ct)).Select(d => new DeletedMessageResponse(
                    d.Entry.Entry.Id, d.Entry.Entry.Sequence, d.Entry.Actor is null ? null : ToUser(d.Entry.Actor), d.Body,
                    d.Files.Select(AttachmentEndpoints.ToMessageAttachment).ToList(), d.Entry.Entry.ThreadRootId,
                    d.Entry.Entry.CreatedAtUtc, d.DeletedAtUtc, d.RestorableUntilUtc, ToDocuments(d.Documents))).ToList())))
            .WithSummary("What the caller deleted in the conversation and can still restore, newest first (at most 100). Nobody else sees it.");
        conversations.MapDelete("/{conversationId:guid}/deleted-messages/{messageId:guid}", async (
            Guid conversationId, Guid messageId, HttpContext http, Application.Messaging.MessagingService messaging, CancellationToken ct) =>
        {
            await messaging.EraseDeletedAsync(http.User.RequireUserId(), conversationId, messageId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Erases a message the caller deleted for good, with its files, before the restore window ends.");
        messages.MapPut("/{messageId:guid}/reactions", async (
            Guid conversationId, Guid messageId, SetReactionRequest request, HttpContext http, Application.Messaging.MessagingService messaging, CancellationToken ct) =>
        {
            var reactions = await messaging.SetReactionAsync(http.User.RequireUserId(), conversationId, messageId, request.Emoji, request.Reacted, ct);
            return TypedResults.Ok(reactions.Select(ToReaction).ToList());
        }).WithSummary("Adds (reacted: true) or removes the caller's emoji reaction; returns the message's reactions. Not in website chats; at most 20 distinct emoji per message.");
        messages.MapGet("/{messageId:guid}/thread", async (
            Guid conversationId, Guid messageId, string? before, int? limit, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            var page = await service.GetThreadAsync(http.User.RequireUserId(), conversationId, messageId, DecodeCursor(before), limit, ct);
            return TypedResults.Ok(new ThreadResponse(
                ToEntry(page.Root), page.Items.Select(ToEntry).ToList(),
                page.NextBeforeSequence is { } next ? EncodeCursor(next) : null, page.HasMore, page.Following, page.LastReadSequence));
        }).WithSummary("A thread: its first message and the newest page of replies (ascending). Pass nextCursor as 'before' for older replies.");
        messages.MapPost("/{messageId:guid}/thread/read", async (
            Guid conversationId, Guid messageId, MarkConversationReadRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(new ThreadReadResponse(await service.MarkThreadReadAsync(http.User.RequireUserId(), conversationId, messageId, request.Sequence, ct))))
            .WithSummary("Moves the caller's read position in the thread forward; returns the replies still unread.");
        messages.MapPut("/{messageId:guid}/thread/follow", async (
            Guid conversationId, Guid messageId, ThreadFollowRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(new ThreadFollowRequest(await service.SetThreadFollowingAsync(http.User.RequireUserId(), conversationId, messageId, request.Following, ct))))
            .WithSummary("Follows or stops following a thread. Followers are notified about its replies.");

        conversations.MapPut("/{conversationId:guid}/settings", async (
            Guid conversationId, ConversationSettingsRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(ToSummary(await service.SetNotificationLevelAsync(http.User.RequireUserId(), conversationId, ParseLevel(request), ct))))
            .WithSummary("The caller's own settings for the conversation: notification level all, mentions or nothing (muted: true is mentions).");

        conversations.MapGet("/{conversationId:guid}/files", async (
            Guid conversationId, string? before, int? limit, string? kind, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            var page = await service.ListSharedFilesAsync(http.User.RequireUserId(), conversationId, DecodeCursor(before), limit, ParseFileFilter(kind), ct);
            return TypedResults.Ok(new SharedFilesResponse(
                page.Items.Select(ToSharedFile).ToList(),
                page.NextBefore is { } next ? EncodeCursor(next) : null,
                page.NextBefore is not null));
        }).WithSummary("Files shared in the conversation that the caller may see (not deleted, from their join), newest first; default 30, at most 100. Pass nextCursor as 'before' for older files. kind=media lists only images, audio and video; kind=files only the rest.");

        conversations.MapPut("/{conversationId:guid}/pinned", async (
            Guid conversationId, SetConversationPinnedRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(ToSummary(await service.SetPinnedAsync(http.User.RequireUserId(), conversationId, request.Pinned, ct))))
            .WithSummary("Pins or unpins the conversation at the top of the caller's own list (personal; nobody else sees it).");
        conversations.MapPut("/{conversationId:guid}/archived", async (
            Guid conversationId, SetConversationArchivedRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(ToSummary(await service.SetPersonallyArchivedAsync(http.User.RequireUserId(), conversationId, request.Archived, ct))))
            .WithSummary("Puts the conversation in the caller's own archive or takes it out (personal; nobody else sees it). A message that notifies the caller, or one they send, takes it out too.");

        v1.MapGet("/mentions", async (string? before, int? limit, HttpContext http, Application.Conversations.MentionService mentions, CancellationToken ct) =>
        {
            var page = await mentions.ListAsync(http.User.RequireUserId(), DecodeCursor(before), limit, ct);
            return TypedResults.Ok(new MentionPageResponse(
                page.Items.Select(i => new MentionItemResponse(i.Conversation.Id, TypeName(i.Conversation.Type), i.Conversation.Title, ToEntry(i.Entry), i.Unread)).ToList(),
                page.NextBefore is { } next ? EncodeCursor(next) : null,
                page.HasMore));
        }).RequireAuthorization().WithTags("Mentions")
            .WithSummary("Messages that mention the caller (by name, @everyone or @here), newest first, with their unread state.");

        // ---- Message tools (Phase 18) ------------------------------------------------------------
        conversations.MapGet("/{conversationId:guid}/pins/files", async (Guid conversationId, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListFilePinsAsync(http.User.RequireUserId(), conversationId, ct))
                .Select(p => new PinnedFileResponse(ToSharedFile(p.File), p.PinnedBy is null ? null : ToUser(p.PinnedBy), p.PinnedAtUtc)).ToList()))
            .WithSummary("Files pinned in the conversation that the caller can see (ready files of messages that are not deleted, from their join), most recently pinned first.");

        conversations.MapPut("/{conversationId:guid}/files/{attachmentId:guid}/pin", async (
            Guid conversationId, Guid attachmentId, SetPinnedRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            await service.SetFilePinnedAsync(http.User.RequireUserId(), conversationId, attachmentId, request.Pinned, ct);
            return TypedResults.NoContent();
        }).WithSummary("Pins or unpins a shared file for everyone in the conversation, with the same rules as message pins; message and file pins together are at most 50.");

        conversations.MapGet("/{conversationId:guid}/pins", async (Guid conversationId, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListPinsAsync(http.User.RequireUserId(), conversationId, ct))
                .Select(p => new PinnedMessageResponse(ToEntry(p.Entry), p.PinnedBy is null ? null : ToUser(p.PinnedBy), p.PinnedAtUtc)).ToList()))
            .WithSummary("The conversation's pinned messages, most recently pinned first.");
        messages.MapPut("/{messageId:guid}/pin", async (
            Guid conversationId, Guid messageId, SetPinnedRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            await service.SetPinnedAsync(http.User.RequireUserId(), conversationId, messageId, request.Pinned, ct);
            return TypedResults.NoContent();
        }).WithSummary("Pins or unpins a message: either person in direct conversations, owners and administrators in groups and channels; at most 50 per conversation.");
        messages.MapPut("/{messageId:guid}/saved", async (
            Guid conversationId, Guid messageId, SetSavedRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            await service.SetSavedAsync(http.User.RequireUserId(), conversationId, messageId, request.Saved, ct);
            return TypedResults.NoContent();
        }).WithSummary("Saves (bookmarks) or unsaves a message for the caller.");
        messages.MapPost("/{messageId:guid}/forward", async Task<Results<Ok<ConversationEntryResponse>, Created<ConversationEntryResponse>>> (
            Guid conversationId, Guid messageId, ForwardMessageRequest request, HttpContext http, Application.Messaging.MessagingService messaging, CancellationToken ct) =>
        {
            var (copy, created) = await messaging.ForwardAsync(
                http.User.RequireUserId(), conversationId, messageId, request.TargetConversationId, request.ClientMessageId, request.Comment, ct);
            var response = ToEntry(copy);
            return created
                ? TypedResults.Created($"/api/v1/conversations/{request.TargetConversationId}/messages/{response.Id}", response)
                : TypedResults.Ok(response);
        }).WithSummary("Forwards a copy of the message (text and files, credited to its author) to another conversation of the caller, optionally after a comment.");
        v1.MapGet("/saved", async (string? before, int? limit, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            var page = await service.ListSavedAsync(http.User.RequireUserId(), DecodeCursor(before), limit, ct);
            return TypedResults.Ok(new SavedPageResponse(
                page.Items.Select(i => new SavedItemResponse(i.Conversation.Id, TypeName(i.Conversation.Type), i.Conversation.Title, ToEntry(i.Entry), i.SavedAtUtc)).ToList(),
                page.NextBefore is { } next ? EncodeCursor(next) : null,
                page.HasMore));
        }).RequireAuthorization().WithTags("Saved")
            .WithSummary("The caller's saved messages they can still read, most recently saved first.");

        v1.MapGet("/mentions/unread", async (HttpContext http, Application.Conversations.MentionService mentions, CancellationToken ct) =>
            TypedResults.Ok(new MentionCountResponse(await mentions.CountUnreadAsync(http.User.RequireUserId(), ct))))
            .RequireAuthorization().WithTags("Mentions")
            .WithSummary("How many mentions of the caller are in unread messages.");

        // ---- Activity: Needs my reply (Phase 65) --------------------------------------------------
        v1.MapGet("/activity/needs-reply", async (HttpContext http, Application.Conversations.AwaitingReplyService awaiting, CancellationToken ct) =>
            TypedResults.Ok((await awaiting.ListAsync(http.User.RequireUserId(), ct))
                .Select(i => new AwaitingReplyItemResponse(i.Conversation.Id, TypeName(i.Conversation.Type), i.Conversation.Title, ToEntry(i.Entry),
                    i.Reason.ToString().ToLowerInvariant(), i.Waiting))
                .ToList()))
            .RequireAuthorization().WithTags("Activity")
            .WithSummary("Conversations where someone addressed the caller in the last 30 days (direct messages, mentions by name, replies to them) and the caller has not written since; newest first, at most 50.");
        conversations.MapPut("/{conversationId:guid}/reply-done", async (
            Guid conversationId, MarkReplyDoneRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            await service.MarkReplyDoneAsync(http.User.RequireUserId(), conversationId, request.Sequence, ct);
            return TypedResults.NoContent();
        }).WithSummary("Marks what the caller was sent up to the sequence as answered without a reply, for Activity > Needs my reply. Never moves back.");

        conversations.MapPost("/{conversationId:guid}/participants", async (
            Guid conversationId, AddParticipantsRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(ToDetail(await service.AddParticipantsAsync(http.User.RequireUserId(), conversationId, request.UserIds, ct))))
            .WithSummary("Adds people to a group (owners and administrators). Their history starts now.");

        conversations.MapDelete("/{conversationId:guid}/participants/{userId:guid}", async (
            Guid conversationId, Guid userId, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            await service.RemoveParticipantAsync(http.User.RequireUserId(), conversationId, userId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Removes someone from a group (administrators remove members, owners anyone). Removing yourself leaves.");

        conversations.MapPut("/{conversationId:guid}/participants/{userId:guid}", async (
            Guid conversationId, Guid userId, ChangeParticipantRoleRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(ToDetail(await service.ChangeRoleAsync(http.User.RequireUserId(), conversationId, userId, ParseRole(request.Role), ct))))
            .WithSummary("Changes a participant's role (owners). The last owner cannot be demoted.");

        conversations.MapPost("/{conversationId:guid}/leave", async (Guid conversationId, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            await service.LeaveAsync(http.User.RequireUserId(), conversationId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Leaves a group; access ends immediately. If the last owner leaves, the longest-standing member becomes owner.");

        return v1;
    }

    internal static ConversationSummaryResponse ToSummary(ConversationSummaryView view)
    {
        var c = view.Conversation;
        var title = c.Type == ConversationType.Direct ? view.Counterpart?.DisplayName ?? string.Empty : c.Title ?? string.Empty;
        return new ConversationSummaryResponse(
            c.Id,
            TypeName(c.Type),
            c.Scope == ConversationScope.Personal ? "personal" : "organization",
            c.OrganizationId,
            view.OrganizationName,
            title,
            view.Counterpart is null ? null : ToUser(view.Counterpart),
            view.Me.IsGuest ? "guest" : RoleName(view.Me.Role),
            view.Me.Muted,
            c.LastSequence,
            view.Me.LastReadSequence,
            view.UnreadCount,
            c.LastActivityAtUtc,
            c.WorkspaceId,
            c.Visibility switch { ChannelVisibility.Public => "public", ChannelVisibility.Private => "private", _ => null },
            c.SupportStatus switch { SupportStatus.Open => "open", SupportStatus.Closed => "closed", SupportStatus.Pending => "pending", _ => null },
            NotificationLevel: LevelName(view.Me.NotificationLevel),
            Pinned: view.Me.PinnedAtUtc is not null,
            LastMessage: view.LastMessage is { } last
                ? new ConversationLastMessageResponse(
                    last.Entry.Id,
                    last.Author is null ? null : ToUser(last.Author),
                    last.Entry.IsDeleted ? null : MessageText.Excerpt(last.Entry.Body ?? string.Empty) ?? string.Empty,
                    last.Entry.IsDeleted,
                    last.Entry.CreatedAtUtc)
                : null,
            ArchivedAtUtc: c.ArchivedAtUtc,
            PartnerRoom: c.IsPartnerRoom,
            AccessExpiresAtUtc: view.Me.IsGuest ? view.Me.AccessExpiresAtUtc : null,
            PersonallyArchived: view.Me.ArchivedAtUtc is not null);
    }

    internal static string LevelName(NotificationLevel level) => level switch
    {
        NotificationLevel.Mentions => "mentions",
        NotificationLevel.Nothing => "nothing",
        _ => "all",
    };

    /// <summary>A shared file with the message it came with (redesign 2026-11; Phase 68 thread, Phase 71 pinned).</summary>
    private static SharedFileResponse ToSharedFile(SharedFileView f) => new(
        AttachmentEndpoints.ToMessageAttachment(f.File), f.Entry.Id, f.Entry.Sequence, f.Author is null ? null : ToUser(f.Author), f.Entry.CreatedAtUtc,
        f.Entry.ThreadRootId is { } root && !f.Entry.ShownInConversation ? root : null, f.Pinned);

    private static NotificationLevel ParseLevel(ConversationSettingsRequest request) => request.NotificationLevel?.Trim().ToUpperInvariant() switch
    {
        "ALL" => NotificationLevel.All,
        "MENTIONS" => NotificationLevel.Mentions,
        "NOTHING" => NotificationLevel.Nothing,
        null when request.Muted is { } muted => muted ? NotificationLevel.Mentions : NotificationLevel.All,
        _ => throw new RequestValidationException("notificationLevel", "notification_level_invalid"),
    };

    /// <summary>Phase 68: the gallery filter; absent or "all" lists everything.</summary>
    private static SharedFileFilter ParseFileFilter(string? kind) => kind?.Trim().ToUpperInvariant() switch
    {
        null or "" or "ALL" => SharedFileFilter.All,
        "MEDIA" => SharedFileFilter.Media,
        "FILES" => SharedFileFilter.Files,
        _ => throw new RequestValidationException("kind", "file_kind_invalid"),
    };

    internal static string TypeName(ConversationType type) => type switch
    {
        ConversationType.Direct => "direct",
        ConversationType.Website => "website",
        ConversationType.Channel => "channel",
        _ => "group",
    };

    private static ConversationDetailResponse ToDetail(ConversationDetailView view) => new(
        ToSummary(view.Summary),
        view.Summary.Conversation.Description,
        view.Participants.Select(p => new ConversationParticipantResponse(
            ToUser(p.User), p.Participant.IsGuest ? "guest" : RoleName(p.Participant.Role), p.Participant.JoinedAtUtc,
            p.Participant.LastDeliveredSequence, p.Participant.LastReadSequence)).ToList());

    internal static ConversationEntryResponse ToEntry(HistoryEntryView view) => new(
        view.Entry.Id,
        view.Entry.Sequence,
        KindName(view.Entry.Kind),
        view.Actor is null ? null : ToUser(view.Actor),
        view.Subject is null ? null : ToUser(view.Subject),
        view.Entry.Text,
        view.Entry.CreatedAtUtc,
        view.Entry.Body,
        view.ReplyTo is { } r ? new ReplyPreviewResponse(r.Id, r.Sequence, r.Author is null ? null : ToUser(r.Author), r.Excerpt, r.Deleted) : null,
        view.Entry.ClientMessageId,
        view.Entry.Version,
        view.Entry.EditedAtUtc,
        view.Entry.DeletedAtUtc,
        view.Attachments is { Count: > 0 } files ? files.Select(AttachmentEndpoints.ToMessageAttachment).ToList() : null,
        view.Reactions is { Count: > 0 } reactions ? reactions.Select(ToReaction).ToList() : null,
        view.Entry.ThreadRootId,
        view.Entry.ShownInConversation,
        view.Thread is { } t ? new ThreadSummaryResponse(t.ReplyCount, t.LastReplyAtUtc, t.Following, t.Unread) : null,
        view.Mentions is { } m ? new MentionsResponse(m.UserIds, m.Everyone, m.Here) : null,
        view.Pinned,
        view.ForwardedFrom is null ? null : ToUser(view.ForwardedFrom),
        view.Saved,
        view.Entry.ImportedFrom,
        ToDocuments(view.Entry.Documents));

    private static List<LinkedDocumentResponse>? ToDocuments(IReadOnlyList<Domain.Conversations.LinkedDocument> documents) =>
        documents.Count == 0 ? null : documents.Select(d => new LinkedDocumentResponse(d.Provider, d.Name, d.ContentType, d.Size, d.Url, d.CopyId is not null)).ToList();

    internal static ReactionResponse ToReaction(ReactionView view) => new(view.Emoji, view.UserIds.Count, view.UserIds);

    private static string RoleName(ParticipantRole role) => role switch
    {
        ParticipantRole.Owner => "owner",
        ParticipantRole.Administrator => "administrator",
        _ => "member",
    };

    private static ParticipantRole ParseRole(string? role) => role?.Trim().ToUpperInvariant() switch
    {
        "OWNER" => ParticipantRole.Owner,
        "ADMINISTRATOR" => ParticipantRole.Administrator,
        "MEMBER" => ParticipantRole.Member,
        _ => throw new RequestValidationException("role", "role_invalid"),
    };

    private static string KindName(ConversationEventKind kind) => kind switch
    {
        ConversationEventKind.Created => "created",
        ConversationEventKind.MemberAdded => "member_added",
        ConversationEventKind.MemberRemoved => "member_removed",
        ConversationEventKind.MemberLeft => "member_left",
        ConversationEventKind.Renamed => "renamed",
        ConversationEventKind.DescriptionChanged => "description_changed",
        ConversationEventKind.RoleChanged => "role_changed",
        ConversationEventKind.Message => "message",
        ConversationEventKind.Assigned => "assigned",
        ConversationEventKind.StatusChanged => "status_changed",
        ConversationEventKind.VisibilityChanged => "visibility_changed",
        ConversationEventKind.Pinned => "pinned",
        ConversationEventKind.Archived => "archived",
        ConversationEventKind.HostChanged => "host_changed",
        ConversationEventKind.Exported => "exported",
        ConversationEventKind.Imported => "imported",
        _ => "unknown",
    };

    // Opaque cursors: clients must not build or interpret them (ADR-022 sequence inside).
    internal static string EncodeCursor(long sequence) =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes(CursorPrefix + sequence.ToString(CultureInfo.InvariantCulture)));

    internal static long? DecodeCursor(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor))
        {
            return null;
        }

        try
        {
            var text = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(cursor));
            if (text.StartsWith(CursorPrefix, StringComparison.Ordinal)
                && long.TryParse(text.AsSpan(CursorPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var sequence) && sequence > 0)
            {
                return sequence;
            }
        }
        catch (FormatException)
        {
        }

        throw new RequestValidationException("before", "cursor_invalid");
    }

    private const string ListCursorPrefix = "l1:";

    internal static string EncodeListCursor(ConversationListPosition position) =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
            $"{ListCursorPrefix}{position.ActivityTicks.ToString(CultureInfo.InvariantCulture)}:{position.Id:N}"));

    internal static ConversationListPosition? DecodeListCursor(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor))
        {
            return null;
        }

        try
        {
            var text = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(cursor));
            var parts = text.StartsWith(ListCursorPrefix, StringComparison.Ordinal) ? text[ListCursorPrefix.Length..].Split(':') : [];
            if (parts.Length == 2
                && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                && Guid.TryParseExact(parts[1], "N", out var id))
            {
                return new ConversationListPosition(ticks, id);
            }
        }
        catch (FormatException)
        {
        }

        throw new RequestValidationException("after", "cursor_invalid");
    }
}
