using Audorix.KnockTwice.Application.Email;
using Audorix.KnockTwice.Application.Identity;
using Audorix.KnockTwice.Application.Installations;
using Audorix.KnockTwice.Application.Sessions;
using Audorix.KnockTwice.Application.Users;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Audorix.KnockTwice.Application;

public static class DependencyInjection
{
    /// <summary>Registers application use cases. Ports are implemented and registered by Infrastructure.</summary>
    public static IServiceCollection AddChatXApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<InstallationService>();
        services.AddScoped<AccountService>();
        services.AddScoped<SessionService>();
        services.AddSingleton<SessionCheckCache>();
        services.AddScoped<UserProfileService>();
        services.AddScoped<ProfileMediaService>();
        services.AddSingleton<AccountEmailComposer>();
        services.AddScoped<Organizations.OrganizationService>();
        services.AddScoped<Organizations.OrganizationDomainService>();
        services.AddScoped<Organizations.OrganizationDomainEnrollmentService>();
        services.AddScoped<Organizations.OrganizationMediaService>();
        services.AddScoped<Organizations.WorkspaceService>();
        services.AddScoped<Organizations.TeamService>();
        services.AddScoped<Organizations.GuestService>();
        services.AddScoped<Contacts.ContactService>();
        services.AddScoped<UserDirectoryService>();
        services.AddSingleton<Realtime.RealtimeState>();
        // Phase 21: single-server defaults; the API swaps in the Redis implementations when scale-out is configured.
        services.TryAddSingleton<Realtime.IClusterPresence, Realtime.LocalClusterPresence>();
        services.AddSingleton<Realtime.PresenceDirectory>();
        services.TryAddSingleton<Common.IRateCounter, Common.LocalRateCounter>();
        services.AddScoped<Realtime.RealtimeService>();
        services.AddScoped<Conversations.ConversationService>();
        services.AddScoped<Conversations.ISupportRoutingNotifier>(sp => sp.GetRequiredService<Conversations.ConversationService>());
        services.AddScoped<Conversations.MentionService>();
        services.AddScoped<Conversations.AwaitingReplyService>();
        services.AddScoped<Planning.PlanningService>();
        services.AddScoped<Realtime.ChangeFeedService>();
        services.AddScoped<Demo.DemoDataService>();
        services.AddScoped<Messaging.MessagingService>();
        services.AddScoped<Attachments.AttachmentService>();
        services.AddScoped<Attachments.StorageMigrationService>();
        services.AddScoped<Exports.ConversationExportService>();
        services.AddScoped<Exports.ConversationExportBuilder>();
        services.AddScoped<Importing.WorkspaceImportService>();
        services.AddScoped<Importing.WorkspaceImporter>();
        services.AddScoped<Drives.DriveService>();
        services.AddSingleton<Drives.DriveTokenCache>();
        services.AddSingleton<Drives.FileStoreClient>();
        services.AddScoped<Drives.FileStoreService>();
        services.AddScoped<Drives.FileMoveService>();
        services.AddScoped<Drives.FileMover>();
        services.AddScoped<Integrations.IntegrationService>();
        services.AddScoped<Integrations.WebhookDispatcher>();
        services.AddScoped<Tickets.TicketService>();
        services.AddScoped<Recovery.RecoveryService>();
        services.AddScoped<Ai.AiService>();
        services.AddScoped<Ai.AiJobService>();
        services.AddScoped<Ai.VoiceNoteService>();
        services.AddScoped<Translation.MessageTranslationService>();
        services.AddScoped<Translation.SupportTranslationService>();
        services.AddSingleton<PrivateChats.PrivateChatRegistry>();
        services.AddScoped<PrivateChats.PrivateChatService>();
        services.AddScoped<Administration.AuditService>();
        services.AddScoped<Administration.UserAdministrationService>();
        services.AddScoped<Administration.ScopedAccessControlService>();
        services.AddScoped<Administration.OrganizationAdministrationService>();
        services.AddScoped<AccountDeletionService>();
        services.AddScoped<Organizations.OrganizationDeletionService>();
        services.AddScoped<Search.SearchService>();
        services.AddScoped<Search.SavedSearchService>();
        services.AddScoped<Search.SearchIndexer>();
        services.AddSingleton<Notifications.NotificationEmailComposer>();
        services.AddScoped<Notifications.NotificationService>();
        services.AddScoped<Administration.DataRetentionService>();
        services.AddScoped<Widgets.WidgetService>();
        services.AddScoped<Widgets.VisitorService>();
        services.AddScoped<SupportEmail.SupportEmailService>();
        services.AddSingleton<Widgets.VisitorRateLimiter>();
        return services;
    }
}
