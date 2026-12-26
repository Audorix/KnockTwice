using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading.RateLimiting;
using Audorix.KnockTwice.Application.Integrations;
using Audorix.KnockTwice.Domain.Integrations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Api.Integrations;

/// <summary>Service accounts and webhooks (Phase 85, ADR-049).</summary>
internal static class IntegrationSetup
{
    public const string RateLimitPolicy = "integration";

    public static IServiceCollection AddChatXIntegrations(this IServiceCollection services)
    {
        services.AddOptions<IntegrationSettings>().BindConfiguration(IntegrationSettings.SectionName)
            .Validate(s => s.IsValid(), "Integrations: RetryWindow must be 1 minute to 14 days, HistoryRetention between RetryWindow and 365 days, and RequestsPerMinute 1 to 100000.")
            .ValidateOnStart();
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, ServiceAccountAuthenticationHandler>(ServiceAccountAuthenticationHandler.SchemeName, null);
        services.AddAuthorizationBuilder()
            .AddPolicy(ServiceAccountAuthenticationHandler.CasesPolicy, p => p.AddAuthenticationSchemes(ServiceAccountAuthenticationHandler.SchemeName)
                .RequireAuthenticatedUser().RequireClaim(ServiceAccountAuthenticationHandler.RightClaim, nameof(ServiceAccountRights.ReadCases)))
            .AddPolicy(ServiceAccountAuthenticationHandler.MessagesPolicy, p => p.AddAuthenticationSchemes(ServiceAccountAuthenticationHandler.SchemeName)
                .RequireAuthenticatedUser().RequireClaim(ServiceAccountAuthenticationHandler.RightClaim, nameof(ServiceAccountRights.ReadMessages)));
        services.Configure<RateLimiterOptions>(options => options.AddPolicy(RateLimitPolicy, context =>
        {
            var limit = context.RequestServices.GetRequiredService<IOptions<IntegrationSettings>>().Value.RequestsPerMinute;
            var address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var counter = context.RequestServices.GetRequiredService<Application.Common.IRateCounter>();
            return RateLimitPartition.Get($"integration|{address}|{limit}", _ => new ScaleOut.CounterRateLimiter(counter, $"integration:{address}", limit, TimeSpan.FromMinutes(1)));
        }));
        services.AddHostedService<WebhookWorker>();
        return services;
    }
}

/// <summary>
/// A service account's key in <c>Authorization: Bearer</c>. It opens the endpoints below
/// <c>/api/v1/integration</c> only: all others ask for a person's sign-in or a visitor's session.
/// </summary>
internal sealed class ServiceAccountAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ServiceAccount";
    public const string CasesPolicy = "service-account-cases";
    public const string MessagesPolicy = "service-account-messages";
    public const string RightClaim = "chatx:right";
    private const string AccountItem = "chatx.service-account";

    public static ServiceAccount Require(HttpContext context) =>
        context.Items[AccountItem] as ServiceAccount ?? throw new InvalidOperationException("The endpoint does not require a service account.");

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var service = Context.RequestServices.GetRequiredService<IntegrationService>();
        if (await service.AuthenticateAsync(header["Bearer ".Length..].Trim(), Context.RequestAborted).ConfigureAwait(false) is not { } account)
        {
            return AuthenticateResult.Fail("The key is not valid.");
        }

        Context.Items[AccountItem] = account;
        // No user identifier: nothing that works for a person can take this for one.
        var claims = Enum.GetValues<ServiceAccountRights>().Where(r => r != ServiceAccountRights.None && account.Rights.HasFlag(r)).Select(r => new Claim(RightClaim, r.ToString()));
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName)), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }
}

/// <summary>Distributes support events to webhooks and sends what is due.</summary>
internal sealed class WebhookWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<WebhookWorker> logger) : Hosting.QuietBackgroundService
{
    private const int Parallel = 4;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan CleanUpInterval = TimeSpan.FromHours(1);

    protected override async Task RunAsync(CancellationToken stoppingToken)
    {
        // The slow part is waiting for answers, so several webhooks are served at the same time.
        await Task.WhenAll(Enumerable.Range(0, Parallel).Select(i => LoopAsync(i == 0, stoppingToken))).ConfigureAwait(false);
    }

    private async Task LoopAsync(bool distributes, CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);
        var nextCleanUp = DateTimeOffset.MinValue;
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                bool more;
                do
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var dispatcher = scope.ServiceProvider.GetRequiredService<WebhookDispatcher>();
                    more = distributes ? await dispatcher.DistributeAsync(stoppingToken).ConfigureAwait(false) > 0 : await dispatcher.SendAsync(stoppingToken).ConfigureAwait(false);
                    if (distributes && time.GetUtcNow() >= nextCleanUp)
                    {
                        await dispatcher.CleanUpAsync(stoppingToken).ConfigureAwait(false);
                        nextCleanUp = time.GetUtcNow() + CleanUpInterval;
                    }
                }
                while (more);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Database unavailable, or not migrated yet: tried again at the next tick.
                logger.LogDebug("Webhook work skipped ({ExceptionType}).", ex.GetType().Name);
            }
        }
    }
}
