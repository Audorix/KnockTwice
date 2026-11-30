using Audorix.KnockTwice.Application.Abstractions;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Contracts.Errors;
using Audorix.KnockTwice.Domain;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Audorix.KnockTwice.Api.Errors;

/// <summary>Maps exceptions to problem responses with stable codes.</summary>
internal sealed class ChatXExceptionHandler(
    IProblemDetailsService problemDetails,
    ILogger<ChatXExceptionHandler> logger) : IExceptionHandler
{
    private static readonly string[] KnownMethods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"];

    /// <summary>
    /// The HTTP method for logs, as one of the known names. Logs never carry text taken from the
    /// request, so a caller cannot forge or inject log lines (and paths can hold ids or addresses).
    /// </summary>
    private static string MethodOf(HttpContext httpContext) =>
        KnownMethods.FirstOrDefault(m => string.Equals(m, httpContext.Request.Method, StringComparison.OrdinalIgnoreCase)) ?? "OTHER";

    /// <summary>The matched endpoint's route template (for example <c>/api/v1/conversations/{conversationId}</c>), never the raw path.</summary>
    private static string RouteOf(HttpContext httpContext) =>
        (httpContext.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "(no matching endpoint)";

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            // The client went away; nothing useful can be written.
            logger.LogDebug("Request {Method} {Route} was cancelled by the client.", MethodOf(httpContext), RouteOf(httpContext));
            httpContext.Response.StatusCode = 499;
            return true;
        }

        var (status, code) = exception switch
        {
            RequestValidationException => (StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed),
            Setup.SetupException setup => (setup.Status, setup.Code),
            CaptchaRejectedException { ProviderUnavailable: true } => (StatusCodes.Status503ServiceUnavailable, ErrorCodes.CaptchaUnavailable),
            CaptchaRejectedException => (StatusCodes.Status400BadRequest, ErrorCodes.CaptchaFailed),
            FeatureDisabledException disabled => (StatusCodes.Status403Forbidden, disabled.Code),
            ResourceNotFoundException notFound => (StatusCodes.Status404NotFound, notFound.Code),
            ForbiddenException forbidden => (StatusCodes.Status403Forbidden, forbidden.Code),
            ConflictException conflict => (StatusCodes.Status409Conflict, conflict.Code),
            PayloadTooLargeException tooLarge => (StatusCodes.Status413PayloadTooLarge, tooLarge.Code),
            Application.Widgets.UnauthorizedVisitorException visitor => (StatusCodes.Status401Unauthorized, visitor.Code),
            Application.Widgets.TooManyRequestsException => (StatusCodes.Status429TooManyRequests, ErrorCodes.TooManyRequests),
            DependencyUnavailableException unavailable => (StatusCodes.Status503ServiceUnavailable, unavailable.Code),
            Application.Attachments.StorageUnavailableException => (StatusCodes.Status503ServiceUnavailable, "attachment_storage_unavailable"),
            Infrastructure.AI.AiTranslationUnavailableException translation => (StatusCodes.Status503ServiceUnavailable, translation.Code),
            ApplicationRuleException rule => (StatusCodes.Status400BadRequest, rule.Code),
            DomainRuleException rule => (StatusCodes.Status400BadRequest, rule.Code),
            AntiforgeryValidationException => (StatusCodes.Status400BadRequest, ErrorCodes.CsrfTokenInvalid),
            EmailDeliveryException => (StatusCodes.Status503ServiceUnavailable, ErrorCodes.MailDeliveryUnavailable),
            BadHttpRequestException bad => (bad.StatusCode, ErrorCodes.BadRequest),
            _ => (StatusCodes.Status500InternalServerError, ErrorCodes.InternalError),
        };

        if (status >= 500 && exception is not EmailDeliveryException and not CaptchaRejectedException and not Setup.SetupException
            and not DependencyUnavailableException and not Infrastructure.AI.AiTranslationUnavailableException)
        {
            // Server-side log keeps the exception for diagnosis; the response never does.
            logger.LogError(exception, "Unhandled exception while processing {Method} {Route}.", MethodOf(httpContext), RouteOf(httpContext));
        }
        else
        {
            logger.LogInformation("Request rejected with {StatusCode} {Code}.", status, code);
        }

        var problem = new ProblemDetails
        {
            Status = status,
            Extensions = { [ProblemDetailsSetup.CodeKey] = code },
        };
        if (exception is RequestValidationException validation)
        {
            problem.Extensions["errors"] = validation.Errors;
        }
        else if (exception is Setup.SetupException { Errors: not null } withErrors)
        {
            problem.Extensions["errors"] = withErrors.Errors;
        }

        if (exception is Setup.SetupException { Details: { Count: > 0 } details })
        {
            problem.Extensions["details"] = details;
        }

        httpContext.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem }).ConfigureAwait(false);
    }
}
