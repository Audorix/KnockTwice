using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Audorix.KnockTwice.Api.Hosting;
using Audorix.KnockTwice.Application.SupportEmail;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Api.SupportQueue;

/// <summary>
/// Phase 61, email pilot: the inbound webhook the email provider calls with each email to a
/// widget's support address, and the worker that emails team replies.
/// </summary>
internal static class SupportEmailSetup
{
    public const string SecretHeader = "X-ChatX-Inbound-Secret";

    public static IServiceCollection AddSupportEmail(this IServiceCollection services)
    {
        services.AddOptions<SupportEmailSettings>().BindConfiguration(SupportEmailSettings.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<SupportEmailSettings>, Identity.DelegatingValidator<SupportEmailSettings>>(
            _ => new Identity.DelegatingValidator<SupportEmailSettings>(s => s.Validate()));
        services.AddHostedService<SupportEmailWorker>();
        return services;
    }

    public static WebApplication MapSupportEmail(this WebApplication app)
    {
        app.MapPost("/api/v1/support/email/inbound", ReceiveAsync)
            .AllowAnonymous()
            .WithTags("Support email")
            .WithSummary("Inbound email webhook (Phase 61). The provider posts the raw email as message/rfc822 (or text/plain), as the form field "
                + "'email' (SendGrid raw) or 'body-mime' (Mailgun), or as JSON with 'RawEmail' (Postmark). Authenticated with SupportEmail:InboundSecret "
                + "as the HTTP Basic password, a Bearer token or the X-ChatX-Inbound-Secret header.");
        return app;
    }

    private static async Task<IResult> ReceiveAsync(
        HttpContext http, IOptionsSnapshot<SupportEmailSettings> settings, IInboundEmailParser parser, SupportEmailService service, CancellationToken ct)
    {
        var options = settings.Value;
        if (!options.Enabled || options.InboundSecret is not { Length: > 0 } secret)
        {
            return Results.NotFound();
        }

        if (!Authorized(http.Request, secret))
        {
            return Results.Unauthorized();
        }

        if (http.Request.ContentLength > options.MaxInboundBytes)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        var raw = await ReadRawAsync(http.Request, options.MaxInboundBytes, ct);
        if (raw is null)
        {
            return Results.BadRequest(new { code = "email_unreadable" });
        }

        await using (raw)
        {
            var email = parser.Parse(raw);
            if (email is null)
            {
                return Results.BadRequest(new { code = "email_unreadable" });
            }

            var result = await service.ReceiveAsync(email, ct);
            return Results.Ok(new { outcome = result.Outcome, conversationId = result.ConversationId, caseNumber = result.CaseNumber });
        }
    }

    private static bool Authorized(HttpRequest request, string secret)
    {
        string? given = request.Headers[SecretHeader].FirstOrDefault();
        var authorization = request.Headers.Authorization.FirstOrDefault();
        if (given is null && authorization?.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) == true)
        {
            given = authorization[7..].Trim();
        }
        else if (given is null && authorization?.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase) == true)
        {
            try
            {
                var pair = Encoding.UTF8.GetString(Convert.FromBase64String(authorization[6..].Trim()));
                given = pair[(pair.IndexOf(':', StringComparison.Ordinal) + 1)..];
            }
            catch (FormatException)
            {
                return false;
            }
        }

        return given is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(secret));
    }

    /// <summary>The raw email from the body, whichever way the provider sends it; null when there is none or it is too large.</summary>
    private static async Task<Stream?> ReadRawAsync(HttpRequest request, int maxBytes, CancellationToken ct)
    {
        var buffer = new MemoryStream();
        if (request.HasFormContentType)
        {
            var form = await request.ReadFormAsync(ct);
            var value = form["email"].FirstOrDefault() ?? form["body-mime"].FirstOrDefault();
            if (string.IsNullOrEmpty(value) || Encoding.UTF8.GetByteCount(value) > maxBytes)
            {
                return null;
            }

            await buffer.WriteAsync(Encoding.UTF8.GetBytes(value), ct);
        }
        else
        {
            var copied = await CopyLimitedAsync(request.Body, buffer, maxBytes, ct);
            if (!copied)
            {
                return null;
            }

            if (request.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true)
            {
                buffer.Position = 0;
                using var document = await JsonDocument.ParseAsync(buffer, cancellationToken: ct);
                if (!document.RootElement.TryGetProperty("RawEmail", out var rawEmail) || rawEmail.GetString() is not { Length: > 0 } text)
                {
                    return null;
                }

                buffer = new MemoryStream(Encoding.UTF8.GetBytes(text));
            }
        }

        buffer.Position = 0;
        return buffer.Length == 0 ? null : buffer;
    }

    private static async Task<bool> CopyLimitedAsync(Stream source, Stream target, int maxBytes, CancellationToken ct)
    {
        var chunk = new byte[81920];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(chunk, ct)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                return false;
            }

            await target.WriteAsync(chunk.AsMemory(0, read), ct);
        }

        return true;
    }
}

/// <summary>Emails due team replies (Phase 61). Each node polls; rows are removed once sent.</summary>
internal sealed class SupportEmailWorker(
    IServiceScopeFactory scopes,
    IOptions<SupportEmailSettings> settings,
    TimeProvider time,
    ILogger<SupportEmailWorker> logger) : QuietBackgroundService
{
    protected override async Task RunAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(settings.Value.PollInterval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var failed = await scope.ServiceProvider.GetRequiredService<SupportEmailService>().DispatchDueAsync(50, stoppingToken).ConfigureAwait(false);
                if (failed > 0)
                {
                    logger.LogWarning("{Count} support email replies could not be sent; they are retried.", failed);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Sending support email failed ({ExceptionType}); the next round retries.", ex.GetType().Name);
            }
        }
    }
}
