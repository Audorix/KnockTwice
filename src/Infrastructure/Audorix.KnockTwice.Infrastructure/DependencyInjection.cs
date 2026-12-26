using Audorix.KnockTwice.Application.Abstractions;
using Audorix.KnockTwice.Application.Identity;
using Audorix.KnockTwice.Application.Installations;
using Audorix.KnockTwice.Application.Sessions;
using Audorix.KnockTwice.Application.Users;
using Audorix.KnockTwice.Infrastructure.Captcha;
using Audorix.KnockTwice.Infrastructure.AI;
using Audorix.KnockTwice.Infrastructure.Email;
using Audorix.KnockTwice.Infrastructure.Identity;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Audorix.KnockTwice.Infrastructure.Storage;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Infrastructure;

public static class DependencyInjection
{
    public const string ReadinessTag = "ready";

    // Never rename: the key ring of every installation is isolated by this name; a change signs
    // everyone out and makes protected secrets unreadable. Not the namespace (renamed 2026-11-25).
    public const string DataProtectionApplicationName = "Audorix.ChatX";

    /// <summary>
    /// Registers persistence and adapters. At least one <see cref="IDatabaseProvider"/> must be
    /// registered by the host; the configured <c>Database:Provider</c> selects among them.
    /// </summary>
    public static IServiceCollection AddChatXInfrastructure(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<DatabaseOptions>()
            .BindConfiguration(DatabaseOptions.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<DatabaseOptions>, DatabaseOptionsValidator>();

        services.AddDbContext<ChatXDbContext>((sp, builder) =>
        {
            var options = sp.GetRequiredService<IOptions<DatabaseOptions>>().Value; // validated on first access
            var provider = sp.GetServices<IDatabaseProvider>().Single(p => p.Kind == options.ProviderKind);
            provider.Configure(builder, options.ConnectionString!);
        });

        services.AddScoped<IInstallationStore, EfInstallationStore>();
        services.AddScoped<IUserProfileStore, EfUserProfileStore>();
        services.AddScoped<IProfileLinkStore, EfProfileLinkStore>();
        services.AddScoped<ISessionStore, EfSessionStore>();
        services.AddScoped<IUserAccountManager, IdentityUserAccountManager>();
        services.AddScoped<Application.Organizations.IOrganizationStore, EfOrganizationStore>();
        services.AddSingleton<Application.Organizations.IDomainTxtRecordLookup, SystemDnsTxtRecordLookup>();
        services.AddScoped<Application.Contacts.IContactStore, EfContactStore>();
        services.AddScoped<IUserDirectory, EfUserDirectory>();
        services.AddScoped<Application.Realtime.IPresenceAudience, EfPresenceAudience>();
        services.AddScoped<Application.Conversations.IConversationStore, EfConversationStore>();
        services.AddScoped<Application.Exports.IConversationExportStore, EfConversationExportStore>();
        services.AddScoped<Application.Importing.IWorkspaceImportStore, EfWorkspaceImportStore>();
        // Phases 81 and 82: OneDrive and SharePoint, Google Drive. No redirects: the access token goes to the provider's API only.
        services.AddScoped<Application.Drives.IDriveStore, EfDriveStore>();
        services.AddSingleton<Application.Drives.IDriveSecretProtector, DataProtectionDriveSecretProtector>();
        services.AddSingleton<Application.Drives.IDriveProvider, Drives.MicrosoftDriveProvider>();
        services.AddSingleton<Application.Drives.IDriveProvider, Drives.GoogleDriveProvider>();
        // Phase 83: organizations' own storage. Uploads and downloads take longer than looking at lists.
        services.AddScoped<Application.Drives.IFileStoreStore, EfFileStoreStore>();
        services.AddScoped<Application.Drives.IFileMoveStore, EfFileMoveStore>();
        services.AddSingleton<Application.Drives.IFileStoreProvider, Drives.SharePointFileStore>();
        services.AddSingleton<Application.Drives.IFileStoreProvider, Drives.GoogleFileStore>();
        services.AddHttpClient(Drives.FileStoreHttp.HttpClientName, client => client.Timeout = TimeSpan.FromMinutes(5))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(10) });
        foreach (var name in new[] { Drives.MicrosoftDriveProvider.HttpClientName, Drives.GoogleDriveProvider.HttpClientName })
        {
            services.AddHttpClient(name, client =>
            {
                client.Timeout = TimeSpan.FromSeconds(15);
                client.MaxResponseContentBufferSize = 8 * 1024 * 1024;
            }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
        }
        // Phase 85: service accounts and webhooks. A connection is checked when it is opened, so there is no proxy and no redirect.
        services.AddScoped<Application.Integrations.IIntegrationStore, EfIntegrationStore>();
        services.AddSingleton<Application.Integrations.IWebhookSecretProtector, Integrations.WebhookSecretProtector>();
        services.AddSingleton<Application.Integrations.IWebhookSender, Integrations.WebhookSender>();
        services.AddHttpClient(Integrations.WebhookSender.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10))
            .RemoveAllLoggers() // Addresses can contain tokens.
            .ConfigurePrimaryHttpMessageHandler(sp => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                ConnectCallback = (context, ct) => Integrations.PublicAddresses.ConnectAsync(
                    context.DnsEndPoint, sp.GetRequiredService<IOptions<Application.Integrations.IntegrationSettings>>().Value.AllowPrivateNetworks, ct),
            });
        services.AddScoped<Application.Recovery.IRecoveryStore, EfRecoveryStore>();
        services.AddScoped<Application.Recovery.IRestoreVerifier, Recovery.RestoreVerifier>();
        // Phase 86: tickets in the organization's Zendesk.
        services.AddScoped<Application.Tickets.ITicketStore, EfTicketStore>();
        services.AddSingleton<Application.Tickets.ITicketSecretProtector, Tickets.TicketSecretProtector>();
        services.AddSingleton<Application.Tickets.ITicketProvider, Tickets.ZendeskTickets>();
        services.AddHttpClient(Tickets.ZendeskTickets.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
            client.MaxResponseContentBufferSize = 8 * 1024 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddScoped<Application.Planning.IPlanningStore, EfPlanningStore>();
        services.AddScoped<Application.Search.ISavedSearchStore, EfSavedSearchStore>();
        services.AddScoped<Application.Realtime.IChangeFeedStore, EfChangeFeedStore>();
        services.AddScoped<Application.Realtime.IConversationAccess, EfConversationAccess>();
        services.AddScoped<DatabaseMigrator>();
        services.TryAddSingleton(TimeProvider.System);

        services.AddScoped<Application.Attachments.IAttachmentStore, EfAttachmentStore>();
        services.AddScoped<Application.Attachments.IStorageMigrationGate, EfStorageMigrationGate>();
        services.AddScoped<Application.Administration.IAuditStore, EfAuditStore>();
        services.AddScoped<Application.Administration.IInstallationSettingsStore, EfInstallationSettingsStore>();
        services.AddScoped<Application.Administration.IAdminDirectory, EfAdminDirectory>();
        services.AddScoped<EfScopedAccessStore>();
        services.AddScoped<Application.Administration.IScopedAccessStore>(sp => sp.GetRequiredService<EfScopedAccessStore>());
        services.AddScoped<Application.Administration.IEffectivePermissionReader>(sp => sp.GetRequiredService<EfScopedAccessStore>());
        services.AddScoped<Application.Identity.IRegistrationInvitations, EfRegistrationInvitations>();
        services.AddScoped<Application.Widgets.IWidgetStore, EfWidgetStore>();
        services.AddScoped<IAccountErasure, EfAccountErasure>();
        services.AddScoped<Application.Demo.IDemoDataStore, EfDemoDataStore>();
        services.AddScoped<Application.Notifications.INotificationStore, Notifications.EfNotificationStore>();
        services.AddScoped<Application.Notifications.IWebPushSender, Notifications.WebPushSender>();
        services.AddHttpClient(Notifications.WebPushSender.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15));
        // Phase 74: push to the mobile app (FCM for Android, APNs over HTTP/2 for iOS).
        services.AddSingleton<Application.Notifications.INativePushSender, Notifications.NativePushSender>();
        services.AddHttpClient(Notifications.NativePushSender.FcmClientName, client => client.Timeout = TimeSpan.FromSeconds(15));
        services.AddHttpClient(Notifications.NativePushSender.ApnsClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestVersion = System.Net.HttpVersion.Version20;
        });
        services.AddScoped<Application.Organizations.IOrganizationRemoval, EfOrganizationRemoval>();
        services.AddScoped<Application.Administration.IMessageRetentionStore, EfMessageRetentionStore>();
        services.AddScoped<Application.Widgets.IVisitorAccounts, IdentityVisitorAccounts>();
        services.AddSingleton<Application.Widgets.IWidgetSecretProtector, DataProtectionWidgetSecretProtector>();
        services.AddSingleton<Application.SupportEmail.IInboundEmailParser, Email.MimeInboundEmailParser>();

        services.AddChatXEmail();
        services.AddChatXCaptcha();
        services.AddChatXStorage();
        services.AddChatXSearch();
        services.AddOptions<AiTranslationOptions>().BindConfiguration(AiTranslationOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<AiTranslationOptions>, AiTranslationOptionsValidator>();
        services.AddOptions<AiSpeechOptions>().BindConfiguration(AiSpeechOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<AiSpeechOptions>, AiSpeechOptionsValidator>();
        // Phase 88: AI providers. Addresses entered by organizations are checked when a connection is opened, like webhooks.
        services.AddOptions<Application.Ai.AiSettings>().BindConfiguration(Application.Ai.AiSettings.SectionName);
        services.AddScoped<Application.Ai.IAiStore, EfAiStore>();
        services.AddScoped<Application.Translation.IMessageTranslationStore, EfMessageTranslationStore>();
        services.AddSingleton<Application.Ai.IInstallationAi, InstallationAi>();
        services.AddSingleton<Application.Ai.IAiKeyProtector, AiKeyProtector>();
        services.AddSingleton<Application.Ai.IAiTextClient, AiTextClient>();
        services.AddSingleton<Application.Ai.IAiSpeechClient, AiSpeechClient>();
        services.AddScoped<Application.Ai.IAiJobStore, EfAiJobStore>();
        foreach (var ownNetwork in new[] { true, false })
        {
            services.AddHttpClient(ownNetwork ? AiTextClient.InstallationClientName : AiTextClient.OrganizationClientName, client =>
                {
                    client.Timeout = TimeSpan.FromMinutes(2); // Each request has its own, shorter one.
                    client.MaxResponseContentBufferSize = 1024 * 1024;
                })
                .RemoveAllLoggers()
                .ConfigurePrimaryHttpMessageHandler(sp =>
                {
                    var handler = new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2) };
                    if (!ownNetwork)
                    {
                        handler.UseProxy = false;
                        handler.ConnectCallback = (context, ct) => Integrations.PublicAddresses.ConnectAsync(
                            context.DnsEndPoint, sp.GetRequiredService<IOptions<Application.Integrations.IntegrationSettings>>().Value.AllowPrivateNetworks, ct);
                    }

                    return handler;
                });
        }

        // Keys are stored in the application database so cookies and tokens survive restarts
        // and stay valid across instances that share the database (Architecture §17.7).
        services.AddDataProtection()
            .SetApplicationName(DataProtectionApplicationName)
            .PersistKeysToDbContext<ChatXDbContext>();

        services.AddHealthChecks()
            .AddCheck<DatabaseReadinessHealthCheck>(
                DatabaseReadinessHealthCheck.Name,
                failureStatus: HealthStatus.Unhealthy,
                tags: [ReadinessTag],
                timeout: TimeSpan.FromSeconds(5));

        return services;
    }

    /// <summary>Uses the ChatX database for ASP.NET Core Identity users, roles, logins and tokens.</summary>
    public static IdentityBuilder AddChatXIdentityStores(this IdentityBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddEntityFrameworkStores<ChatXDbContext>();
    }

    private static void AddChatXEmail(this IServiceCollection services)
    {
        services.AddOptions<EmailOptions>().BindConfiguration(EmailOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<EmailOptions>, EmailOptionsValidator>();
        services.AddHttpClient<PostmarkEmailSender>(client => client.Timeout = TimeSpan.FromSeconds(30));
        services.AddTransient<SmtpEmailSender>();
        services.AddScoped<IEmailSender>(sp =>
            EmailProviders.Normalize(sp.GetRequiredService<IOptions<EmailOptions>>().Value.Provider) == EmailProviders.Postmark
                ? sp.GetRequiredService<PostmarkEmailSender>()
                : sp.GetRequiredService<SmtpEmailSender>());
    }

    /// <summary>
    /// Attachment content storage (Local or S3, ADR-007) and the optional malware scanner. Relative
    /// local paths are resolved by the host against its content root (see the API composition).
    /// </summary>
    private static void AddChatXStorage(this IServiceCollection services)
    {
        services.AddOptions<StorageOptions>().BindConfiguration(StorageOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<StorageOptions>, StorageOptionsValidator>();
        services.AddHttpClient(S3AttachmentStorage.HttpClientName)
            .ConfigureHttpClient((sp, client) => client.Timeout = sp.GetRequiredService<IOptions<StorageOptions>>().Value.S3.Timeout);
        services.AddSingleton<Application.Attachments.IAttachmentStorageProviderRegistry, StorageProviderRegistry>();
        services.AddSingleton<Application.Attachments.IAttachmentStorage>(sp =>
            sp.GetRequiredService<Application.Attachments.IAttachmentStorageProviderRegistry>().Resolve(null));

        services.AddOptions<ScanningOptions>().BindConfiguration(ScanningOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<ScanningOptions>, ScanningOptionsValidator>();
        services.TryAddSingleton<Application.Attachments.IMalwareScanner>(sp =>
            string.Equals(sp.GetRequiredService<IOptions<ScanningOptions>>().Value.Provider?.Trim(), ScanningOptions.ClamAvProvider, StringComparison.OrdinalIgnoreCase)
                ? new ClamAvScanner(sp.GetRequiredService<IOptions<ScanningOptions>>())
                : new Application.Attachments.DisabledMalwareScanner());
    }

    /// <summary>
    /// Message search (Phase 14): the queue, and the provider chosen by <c>Search:Provider</c> —
    /// the database (default) or OpenSearch. <c>SearchSettings</c> is bound by the host.
    /// </summary>
    private static void AddChatXSearch(this IServiceCollection services)
    {
        services.AddScoped<Application.Search.ISearchBacklog, Search.EfSearchBacklog>();
        services.AddOptions<Search.OpenSearchOptions>().BindConfiguration(Search.OpenSearchOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<Search.OpenSearchOptions>, Search.OpenSearchOptionsValidator>();
        services.AddHttpClient(Search.OpenSearchProvider.HttpClientName)
            .ConfigureHttpClient((sp, client) =>
            {
                var options = sp.GetRequiredService<IOptions<Search.OpenSearchOptions>>().Value;
                if (Uri.TryCreate(options.Url.TrimEnd('/') + "/", UriKind.Absolute, out var url))
                {
                    client.BaseAddress = url;
                }

                client.Timeout = options.Timeout;
            });
        services.AddScoped<Search.DatabaseSearchProvider>();
        services.AddScoped<Application.Search.ISearchProvider>(sp =>
            Application.Search.SearchSettings.Normalize(sp.GetRequiredService<IOptions<Application.Search.SearchSettings>>().Value.Provider)
                == Application.Search.SearchSettings.OpenSearchProvider
                ? new Search.OpenSearchProvider(
                    sp.GetRequiredService<IHttpClientFactory>().CreateClient(Search.OpenSearchProvider.HttpClientName),
                    sp.GetRequiredService<IOptions<Search.OpenSearchOptions>>())
                : sp.GetRequiredService<Search.DatabaseSearchProvider>());
    }

    private static void AddChatXCaptcha(this IServiceCollection services)
    {
        services.AddOptions<CaptchaOptions>().BindConfiguration(CaptchaOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<CaptchaOptions>, CaptchaOptionsValidator>();
        services.AddHttpClient<TurnstileCaptchaVerifier>();
        services.AddSingleton<DisabledCaptchaVerifier>();
        services.AddScoped<ICaptchaVerifier>(sp =>
            CaptchaProviders.Normalize(sp.GetRequiredService<IOptions<CaptchaOptions>>().Value.Provider) == CaptchaProviders.None
                ? sp.GetRequiredService<DisabledCaptchaVerifier>()
                : sp.GetRequiredService<TurnstileCaptchaVerifier>());
    }
}
