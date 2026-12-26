using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Domain.Organizations;
using Audorix.KnockTwice.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.KnockTwice.Infrastructure.Persistence.Configurations;

// Phase 5 conversation model. Enums are stored as strings like the Phase 3 tables; the scope and
// direct-key rules of ADR-021 and the per-conversation sequence of ADR-022 are backed by
// check constraints and unique indexes on both providers.

internal sealed class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> builder)
    {
        builder.ToTable("conversations", t =>
        {
            t.HasCheckConstraint("ck_conversations_scope",
                "(scope = 'Personal' AND organization_id IS NULL) OR (scope = 'Organization' AND organization_id IS NOT NULL)");
            t.HasCheckConstraint("ck_conversations_direct_key",
                "(type = 'Direct' AND direct_key IS NOT NULL) OR (type <> 'Direct' AND direct_key IS NULL)");
            t.HasCheckConstraint("ck_conversations_sequence", "last_sequence >= 0");
        });
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Type).HasConversion<string>().HasMaxLength(16);
        builder.Property(c => c.Scope).HasConversion<string>().HasMaxLength(16);
        builder.Property(c => c.Title).HasMaxLength(Conversation.TitleMaxLength);
        builder.Property(c => c.Description).HasMaxLength(Conversation.DescriptionMaxLength);
        builder.Property(c => c.DirectKey).HasMaxLength(120);
        builder.Property(c => c.CustomerLanguage).HasMaxLength(Conversation.LanguageMaxLength);
        builder.Property(c => c.ReplyEmail).HasMaxLength(Conversation.ReplyEmailMaxLength);

        // Case numbers (Phase 56) are unique per organization; conversations without one (NULL) repeat.
        builder.HasIndex(c => new { c.OrganizationId, c.CaseNumber }).IsUnique().HasDatabaseName("ux_conversations_case_number");

        // Every history entry increments the sequence; the token turns concurrent writers into a
        // retryable conflict instead of a duplicate number.
        builder.Property(c => c.LastSequence).IsConcurrencyToken();

        // One direct conversation per pair and scope (NULL for groups, which may repeat).
        builder.HasIndex(c => c.DirectKey).IsUnique().HasDatabaseName("ux_conversations_direct_key");
        builder.HasIndex(c => c.OrganizationId);
        builder.HasOne<Organization>().WithMany().HasForeignKey(c => c.OrganizationId).OnDelete(DeleteBehavior.Cascade);

        // Website conversations (Phase 10) remember their widget; deleting a widget keeps the history.
        builder.HasIndex(c => c.WidgetId);
        builder.HasOne<Domain.Widgets.Widget>().WithMany().HasForeignKey(c => c.WidgetId).OnDelete(DeleteBehavior.SetNull);

        // Channels (Phase 11): in one workspace of the same organization, names unique per workspace.
        builder.Property(c => c.Visibility).HasConversion<string>().HasMaxLength(16);
        builder.Property(c => c.ChannelKey).HasMaxLength(120);
        builder.HasIndex(c => c.ChannelKey).IsUnique().HasDatabaseName("ux_conversations_channel_key");
        builder.HasIndex(c => c.WorkspaceId);
        builder.HasOne<Workspace>().WithMany()
            .HasForeignKey(c => new { c.OrganizationId, c.WorkspaceId })
            .HasPrincipalKey(w => new { w.OrganizationId, w.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // Support (Phase 11): status and assignee of website conversations.
        builder.Property(c => c.SupportStatus).HasConversion<string>().HasMaxLength(16);
        builder.HasIndex(c => new { c.OrganizationId, c.Type, c.SupportStatus });
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(c => c.AssignedToUserId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(c => c.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(c => c.Subject).HasMaxLength(Conversation.SubjectMaxLength);
        builder.Property(c => c.SupportPriority).HasDefaultValue(SupportPriority.Normal).HasSentinel((SupportPriority)0);
        builder.Property(c => c.SupportTags).HasMaxLength((Conversation.SupportTagMaxLength + 1) * Conversation.MaxSupportTags).IsRequired().HasDefaultValue(string.Empty);
        builder.Ignore(c => c.Tags);
        builder.Property(c => c.EmailSubject).HasMaxLength(Conversation.EmailSubjectMaxLength);
        builder.Property(c => c.LastEmailMessageId).HasMaxLength(Conversation.EmailMessageIdMaxLength);
    }
}

/// <summary>Internal notes of support conversations (redesign 2026-11); removed with the conversation.</summary>
internal sealed class SupportNoteConfiguration : IEntityTypeConfiguration<SupportNote>
{
    public void Configure(EntityTypeBuilder<SupportNote> builder)
    {
        builder.ToTable("support_notes");
        builder.Property(n => n.Id).ValueGeneratedNever();
        builder.Property(n => n.Body).HasMaxLength(SupportNote.BodyMaxLength);
        builder.HasIndex(n => n.ConversationId);
        builder.HasOne<Conversation>().WithMany().HasForeignKey(n => n.ConversationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(n => n.AuthorUserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SupportEmailOutboxConfiguration : IEntityTypeConfiguration<SupportEmailOutbox>
{
    public void Configure(EntityTypeBuilder<SupportEmailOutbox> builder)
    {
        builder.ToTable("support_email_outbox");
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasIndex(r => r.DueAtTicks);
        builder.HasOne<Conversation>().WithMany().HasForeignKey(r => r.ConversationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SavedReplyConfiguration : IEntityTypeConfiguration<SavedReply>
{
    public void Configure(EntityTypeBuilder<SavedReply> builder)
    {
        builder.ToTable("saved_replies");
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Title).HasMaxLength(SavedReply.TitleMaxLength);
        builder.Property(r => r.Body).HasMaxLength(SavedReply.BodyMaxLength);
        builder.HasIndex(r => r.OrganizationId);
        builder.HasOne<Domain.Organizations.Organization>().WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ConversationParticipantConfiguration : IEntityTypeConfiguration<ConversationParticipant>
{
    public void Configure(EntityTypeBuilder<ConversationParticipant> builder)
    {
        builder.ToTable("conversation_participants", t =>
        {
            t.HasCheckConstraint("ck_conversation_participants_visible_from", "visible_from_sequence >= 1");
            t.HasCheckConstraint("ck_conversation_participants_read", "last_read_sequence >= visible_from_sequence - 1");
            t.HasCheckConstraint("ck_conversation_participants_delivered", "last_delivered_sequence >= last_read_sequence");
        });
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Role).HasConversion<string>().HasMaxLength(16);
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(p => p.NotificationLevel).HasConversion<string>().HasMaxLength(16).HasDefaultValue(NotificationLevel.All).HasSentinel(0);
        builder.Ignore(p => p.IsActive);
        builder.Ignore(p => p.Muted);
        // Stored like organization_guests.access_expires_at_utc, so SQLite can compare it.
        builder.Property(p => p.AccessExpiresAtUtc).HasConversion(
            value => value!.Value.UtcDateTime,
            value => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)));
        // Phase 76: the sweep that ends expired guests looks at guests only.
        builder.HasIndex(p => new { p.IsGuest, p.Status });

        // One participation row per conversation/user; leaving is a status, rejoining reuses the row.
        builder.HasAlternateKey(p => new { p.ConversationId, p.UserId });
        builder.HasIndex(p => new { p.UserId, p.Status });
        builder.HasOne<Conversation>().WithMany().HasForeignKey(p => p.ConversationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<Application.Messaging.OutboxMessage>
{
    public void Configure(EntityTypeBuilder<Application.Messaging.OutboxMessage> builder)
    {
        builder.ToTable("outbox_messages");
        builder.Property(o => o.Id).ValueGeneratedNever();
        builder.Property(o => o.Type).HasMaxLength(32).IsRequired();

        // UTC ticks so "due" comparisons and ordering run in the database on SQLite as well.
        builder.Property(o => o.NextAttemptAtUtc)
            .HasConversion(v => v.UtcTicks, v => new DateTimeOffset(v, TimeSpan.Zero))
            .HasColumnName("next_attempt_ticks");
        builder.HasIndex(o => o.NextAttemptAtUtc);
        builder.HasOne<Conversation>().WithMany().HasForeignKey(o => o.ConversationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class MessageReactionConfiguration : IEntityTypeConfiguration<MessageReaction>
{
    public void Configure(EntityTypeBuilder<MessageReaction> builder)
    {
        builder.ToTable("message_reactions");
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Emoji).HasMaxLength(MessageReaction.EmojiMaxLength).IsRequired();
        builder.HasIndex(r => new { r.EntryId, r.UserId, r.Emoji }).IsUnique().HasDatabaseName("ux_message_reactions");
        builder.HasIndex(r => r.ConversationId);

        // Reactions go with their message (also when retention or a deletion removes it) and with the account.
        builder.HasOne<ConversationEvent>().WithMany()
            .HasForeignKey(r => new { r.ConversationId, r.EntryId })
            .HasPrincipalKey(e => new { e.ConversationId, e.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class MessageMentionConfiguration : IEntityTypeConfiguration<MessageMention>
{
    public void Configure(EntityTypeBuilder<MessageMention> builder)
    {
        builder.ToTable("message_mentions");
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.Kind).HasConversion<string>().HasMaxLength(16);
        builder.HasIndex(m => new { m.EntryId, m.UserId }).IsUnique().HasDatabaseName("ux_message_mentions");
        builder.HasIndex(m => new { m.UserId, m.SentTicks }).HasDatabaseName("ix_message_mentions_user");

        // Mentions go with their message and with the account.
        builder.HasOne<ConversationEvent>().WithMany()
            .HasForeignKey(m => new { m.ConversationId, m.EntryId })
            .HasPrincipalKey(e => new { e.ConversationId, e.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>Phase 80: imports into an organization.</summary>
internal sealed class WorkspaceImportConfiguration : IEntityTypeConfiguration<WorkspaceImport>
{
    public void Configure(EntityTypeBuilder<WorkspaceImport> builder)
    {
        builder.ToTable("workspace_imports");
        builder.Property(i => i.Id).ValueGeneratedNever();
        builder.Property(i => i.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(i => i.FileName).HasMaxLength(200);
        builder.Property(i => i.StorageKey).HasMaxLength(200);
        builder.Property(i => i.StorageProvider).HasMaxLength(32);
        builder.Property(i => i.ErrorCode).HasMaxLength(64);
        builder.Ignore(i => i.IsRunning);
        builder.HasIndex(i => new { i.OrganizationId, i.CreatedTicks });
        builder.HasIndex(i => new { i.Status, i.AvailableTicks });
        builder.HasOne<Domain.Organizations.Organization>().WithMany().HasForeignKey(i => i.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(i => i.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>Phase 80: one row per source channel and organization, so that nothing is imported twice.</summary>
internal sealed class ImportedChannelConfiguration : IEntityTypeConfiguration<ImportedChannel>
{
    public void Configure(EntityTypeBuilder<ImportedChannel> builder)
    {
        builder.ToTable("imported_channels");
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.SourceKey).HasMaxLength(64);

        // Two workers can never both write after the same position.
        builder.Property(c => c.Position).IsConcurrencyToken();
        builder.HasIndex(c => new { c.OrganizationId, c.SourceKey }).IsUnique();
        builder.HasOne<Domain.Organizations.Organization>().WithMany().HasForeignKey(c => c.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Conversation>().WithMany().HasForeignKey(c => c.ConversationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<WorkspaceImport>().WithMany().HasForeignKey(c => c.ImportId).OnDelete(DeleteBehavior.SetNull);
    }
}

/// <summary>Phase 80: stand-ins for authors who are not members.</summary>
internal sealed class ImportedPersonConfiguration : IEntityTypeConfiguration<ImportedPerson>
{
    public void Configure(EntityTypeBuilder<ImportedPerson> builder)
    {
        builder.ToTable("imported_people");
        builder.HasKey(p => p.UserId);
        builder.Property(p => p.SourceKey).HasMaxLength(128);
        builder.HasIndex(p => new { p.OrganizationId, p.SourceKey }).IsUnique();
        builder.HasOne<Domain.Organizations.Organization>().WithMany().HasForeignKey(p => p.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>Phase 79: exports. Their content is erased before the conversation goes (organization and demo data removal list the keys).</summary>
internal sealed class ConversationExportConfiguration : IEntityTypeConfiguration<ConversationExport>
{
    public void Configure(EntityTypeBuilder<ConversationExport> builder)
    {
        builder.ToTable("conversation_exports");
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(e => e.TimeZone).HasMaxLength(ConversationExport.TimeZoneMaxLength);
        builder.Property(e => e.Language).HasMaxLength(8);
        builder.Property(e => e.StorageKey).HasMaxLength(200);
        builder.Property(e => e.StorageProvider).HasMaxLength(32);
        builder.Ignore(e => e.RequestedAtUtc);
        builder.Ignore(e => e.IsUnfinished);
        builder.HasIndex(e => new { e.UserId, e.RequestedTicks });
        builder.HasIndex(e => new { e.Status, e.AvailableTicks });
        builder.HasIndex(e => e.KeptFromTicks);
        builder.HasOne<Conversation>().WithMany().HasForeignKey(e => e.ConversationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>Phase 78: the kept text goes with its message, including when that is purged.</summary>
internal sealed class DeletedMessageConfiguration : IEntityTypeConfiguration<DeletedMessage>
{
    public void Configure(EntityTypeBuilder<DeletedMessage> builder)
    {
        builder.ToTable("deleted_messages");
        builder.HasKey(d => d.EntryId);
        builder.Property(d => d.EntryId).ValueGeneratedNever();
        builder.Ignore(d => d.DeletedAtUtc);
        builder.Property(d => d.TranslatedTo).HasMaxLength(Conversation.LanguageMaxLength);
        builder.Property(d => d.DocumentsJson).HasColumnName("documents");
        builder.Ignore(d => d.Documents);
        builder.HasIndex(d => d.DeletedTicks).HasDatabaseName("ix_deleted_messages_ticks");
        builder.HasIndex(d => new { d.ConversationId, d.DeletedByUserId, d.DeletedTicks }).HasDatabaseName("ix_deleted_messages_person");
        builder.HasOne<ConversationEvent>().WithMany()
            .HasForeignKey(d => new { d.ConversationId, d.EntryId })
            .HasPrincipalKey(e => new { e.ConversationId, e.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(d => d.DeletedByUserId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>Phase 71: a file pin goes with its message or its file, including when either is purged.</summary>
internal sealed class FilePinConfiguration : IEntityTypeConfiguration<FilePin>
{
    public void Configure(EntityTypeBuilder<FilePin> builder)
    {
        builder.ToTable("file_pins");
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.HasIndex(p => p.AttachmentId).IsUnique().HasDatabaseName("ux_file_pins");
        builder.HasIndex(p => new { p.ConversationId, p.PinnedTicks });
        builder.HasIndex(p => p.EntryId);
        builder.HasOne<ConversationEvent>().WithMany()
            .HasForeignKey(p => new { p.ConversationId, p.EntryId })
            .HasPrincipalKey(e => new { e.ConversationId, e.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Domain.Attachments.Attachment>().WithMany().HasForeignKey(p => p.AttachmentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(p => p.PinnedByUserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class MessagePinConfiguration : IEntityTypeConfiguration<MessagePin>
{
    public void Configure(EntityTypeBuilder<MessagePin> builder)
    {
        builder.ToTable("message_pins");
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.HasIndex(p => p.EntryId).IsUnique().HasDatabaseName("ux_message_pins");
        builder.HasIndex(p => new { p.ConversationId, p.PinnedTicks });
        builder.HasOne<ConversationEvent>().WithMany()
            .HasForeignKey(p => new { p.ConversationId, p.EntryId })
            .HasPrincipalKey(e => new { e.ConversationId, e.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(p => p.PinnedByUserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SavedMessageConfiguration : IEntityTypeConfiguration<SavedMessage>
{
    public void Configure(EntityTypeBuilder<SavedMessage> builder)
    {
        builder.ToTable("saved_messages");
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.HasIndex(s => new { s.UserId, s.EntryId }).IsUnique().HasDatabaseName("ux_saved_messages");
        builder.HasIndex(s => new { s.UserId, s.SavedTicks });
        builder.HasOne<ConversationEvent>().WithMany()
            .HasForeignKey(s => new { s.ConversationId, s.EntryId })
            .HasPrincipalKey(e => new { e.ConversationId, e.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class MessageDraftConfiguration : IEntityTypeConfiguration<MessageDraft>
{
    public void Configure(EntityTypeBuilder<MessageDraft> builder)
    {
        builder.ToTable("message_drafts");
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.Body).IsRequired();
        builder.Ignore(d => d.ThreadRootId);
        builder.HasIndex(d => new { d.UserId, d.ConversationId, d.ThreadKey }).IsUnique().HasDatabaseName("ux_message_drafts");
        builder.HasIndex(d => d.UpdatedTicks);
        builder.HasOne<Conversation>().WithMany().HasForeignKey(d => d.ConversationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ScheduledMessageConfiguration : IEntityTypeConfiguration<ScheduledMessage>
{
    public void Configure(EntityTypeBuilder<ScheduledMessage> builder)
    {
        builder.ToTable("scheduled_messages");
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Body).IsRequired();
        builder.Property(s => s.MentionUserIds).HasMaxLength(4000).IsRequired();
        builder.Property(s => s.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(s => s.FailureCode).HasMaxLength(64);
        builder.Ignore(s => s.SendAtUtc);
        builder.Ignore(s => s.ClientMessageId);
        builder.Ignore(s => s.MentionedUserIds);
        builder.HasIndex(s => new { s.Status, s.SendAtTicks });
        builder.HasIndex(s => s.UserId);
        builder.HasOne<Conversation>().WithMany().HasForeignKey(s => s.ConversationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ScheduledMessageFileConfiguration : IEntityTypeConfiguration<ScheduledMessageFile>
{
    public void Configure(EntityTypeBuilder<ScheduledMessageFile> builder)
    {
        builder.ToTable("scheduled_message_files");
        builder.HasKey(f => new { f.ScheduledMessageId, f.AttachmentId });
        builder.HasIndex(f => f.AttachmentId);
        builder.HasOne<ScheduledMessage>().WithMany().HasForeignKey(f => f.ScheduledMessageId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Domain.Attachments.Attachment>().WithMany().HasForeignKey(f => f.AttachmentId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ReminderConfiguration : IEntityTypeConfiguration<Reminder>
{
    public void Configure(EntityTypeBuilder<Reminder> builder)
    {
        builder.ToTable("reminders");
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(16);
        builder.Ignore(r => r.RemindAtUtc);
        builder.HasIndex(r => new { r.Status, r.RemindAtTicks });
        builder.HasIndex(r => r.UserId);
        builder.HasOne<ConversationEvent>().WithMany()
            .HasForeignKey(r => new { r.ConversationId, r.EntryId })
            .HasPrincipalKey(e => new { e.ConversationId, e.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ThreadFollowConfiguration : IEntityTypeConfiguration<ThreadFollow>
{
    public void Configure(EntityTypeBuilder<ThreadFollow> builder)
    {
        builder.ToTable("thread_follows");
        builder.Property(f => f.Id).ValueGeneratedNever();
        builder.HasIndex(f => new { f.RootId, f.UserId }).IsUnique().HasDatabaseName("ux_thread_follows");
        builder.HasIndex(f => f.UserId);
        builder.HasOne<ConversationEvent>().WithMany()
            .HasForeignKey(f => new { f.ConversationId, f.RootId })
            .HasPrincipalKey(e => new { e.ConversationId, e.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(f => f.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ConversationEventConfiguration : IEntityTypeConfiguration<ConversationEvent>
{
    public void Configure(EntityTypeBuilder<ConversationEvent> builder)
    {
        builder.ToTable("conversation_events", t =>
        {
            t.HasCheckConstraint("ck_conversation_events_sequence", "sequence >= 1");
            // Message fields only on messages; a deleted message keeps no text.
            t.HasCheckConstraint("ck_conversation_events_message",
                "(kind = 'Message' AND client_message_id IS NOT NULL AND (body IS NOT NULL OR deleted_at_utc IS NOT NULL)) OR (kind <> 'Message' AND body IS NULL AND client_message_id IS NULL AND (reply_to_entry_id IS NULL OR kind = 'Pinned'))");
            t.HasCheckConstraint("ck_conversation_events_version", "version >= 1");
        });
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Kind).HasConversion<string>().HasMaxLength(32);
        builder.Property(e => e.Text).HasMaxLength(ConversationEvent.TextMaxLength);
        builder.Property(e => e.Body).HasMaxLength(20000);
        builder.Property(e => e.OriginalBody).HasMaxLength(20000);
        builder.Property(e => e.TranslatedTo).HasMaxLength(Conversation.LanguageMaxLength);
        builder.Property(e => e.ClientMessageId).HasMaxLength(ConversationEvent.ClientMessageIdMaxLength);
        builder.Property(e => e.Version).HasDefaultValue(1);
        builder.Property(e => e.ImportedFrom).HasMaxLength(ConversationEvent.ImportedFromMaxLength);
        builder.Property(e => e.DocumentsJson).HasColumnName("documents");
        builder.Ignore(e => e.Documents);
        builder.Ignore(e => e.IsMessage);
        builder.Ignore(e => e.IsDeleted);
        builder.Ignore(e => e.IsThreadReply);
        builder.Ignore(e => e.InMainTimeline);

        // Threads (Phase 16): a plain reference (no key), cleared explicitly when the first message goes.
        builder.HasIndex(e => new { e.ThreadRootId, e.Sequence }).HasDatabaseName("ix_conversation_events_thread");

        // Creation time as UTC ticks (Phase 13): message retention compares ages in the database.
        builder.Property<long>(ChatXDbContext.CreatedAtTicks).HasDefaultValue(0L);
        builder.HasIndex(ChatXDbContext.CreatedAtTicks).HasDatabaseName("ix_conversation_events_created_at_ticks");

        // The history order: unique per conversation (ADR-022), also the cursor index.
        builder.HasIndex(e => new { e.ConversationId, e.Sequence }).IsUnique().HasDatabaseName("ux_conversation_events_sequence");

        // Idempotent sends: a client message id belongs to one message per sender and conversation, for ever.
        builder.HasIndex(e => new { e.ConversationId, e.ActorUserId, e.ClientMessageId }).IsUnique().HasDatabaseName("ux_conversation_events_client_message");

        // Replies stay inside their conversation even if an id from another chat is supplied.
        builder.HasAlternateKey(e => new { e.ConversationId, e.Id });
        builder.HasOne<ConversationEvent>().WithMany()
            .HasForeignKey(e => new { e.ConversationId, e.ReplyToEntryId })
            .HasPrincipalKey(e => new { e.ConversationId, e.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(e => e.DeletedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Conversation>().WithMany().HasForeignKey(e => e.ConversationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(e => e.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(e => e.SubjectUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
