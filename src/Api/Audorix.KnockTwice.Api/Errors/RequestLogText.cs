namespace Audorix.KnockTwice.Api.Errors;

/// <summary>
/// Request details that are safe to log. Logs never carry text taken from the request, so a caller
/// cannot forge or inject log lines (and paths can hold ids or addresses).
/// </summary>
internal static class RequestLogText
{
    private static readonly string[] KnownMethods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"];

    /// <summary>The HTTP method as one of the known names, otherwise <c>OTHER</c>.</summary>
    public static string MethodOf(HttpContext httpContext) =>
        KnownMethods.FirstOrDefault(m => string.Equals(m, httpContext.Request.Method, StringComparison.OrdinalIgnoreCase)) ?? "OTHER";

    /// <summary>The matched endpoint's route template (for example <c>/api/v1/conversations/{conversationId}</c>), never the raw path.</summary>
    public static string RouteOf(HttpContext httpContext) =>
        (httpContext.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "(no matching endpoint)";
}
