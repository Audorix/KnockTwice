using Audorix.KnockTwice.Api.Identity;
using Audorix.KnockTwice.Application.Exports;
using Audorix.KnockTwice.Contracts.V1.Conversations;
using Audorix.KnockTwice.Domain.Conversations;

namespace Audorix.KnockTwice.Api.Endpoints;

/// <summary><c>/api/v1/conversations/{id}/exports</c>: copies of a conversation that expire (Phase 79).</summary>
internal static class ExportEndpoints
{
    public static RouteGroupBuilder MapExportEndpoints(this RouteGroupBuilder v1)
    {
        var exports = v1.MapGroup("/conversations/{conversationId:guid}/exports").RequireAuthorization().WithTags("Conversations");

        exports.MapGet(string.Empty, async (Guid conversationId, HttpContext http, ConversationExportService service, CancellationToken ct) =>
        {
            var list = await service.ListAsync(http.User.RequireUserId(), conversationId, ct);
            return TypedResults.Ok(new ConversationExportsResponse(list.CanExport, list.Settings.AvailableDays, list.Settings.MaxFileBytes, list.Items.Select(ToResponse).ToList()));
        }).WithSummary("The caller's own exports of the conversation, newest first, and whether they may export it.");

        exports.MapPost(string.Empty, async (Guid conversationId, CreateExportRequest request, HttpContext http, ConversationExportService service, CancellationToken ct) =>
            TypedResults.Accepted((string?)null, ToResponse(await service.RequestAsync(
                http.User.RequireUserId(), conversationId, request.From, request.To, request.IncludeFiles, request.TimeZone, request.Language, ct))))
            .WithSummary("Requests an export (ZIP with JSON, a readable HTML page and optionally the files). Everyone in the conversation sees an entry about it.");

        exports.MapGet("/{exportId:guid}/content", async (Guid conversationId, Guid exportId, HttpContext http, ConversationExportService service, CancellationToken ct) =>
        {
            var download = await service.OpenAsync(http.User.RequireUserId(), conversationId, exportId, ct);
            AttachmentEndpoints.SetDownloadHeaders(http.Response, download.FileName, "application/zip", forceDownload: true, cacheable: false);
            http.Response.ContentLength = download.Size;
            return Results.Stream(download.Content, "application/zip");
        }).WithSummary("Downloads a finished export. Only for the person who requested it, while they have access to the conversation.");

        exports.MapDelete("/{exportId:guid}", async (Guid conversationId, Guid exportId, HttpContext http, ConversationExportService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(http.User.RequireUserId(), conversationId, exportId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Erases one of the caller's exports now, also while it is being prepared.");

        return v1;
    }

    private static ConversationExportResponse ToResponse(ExportView view)
    {
        var e = view.Export;
        return new(e.Id, e.Status switch
        {
            ConversationExportStatus.Pending => "pending",
            ConversationExportStatus.Running => "running",
            ConversationExportStatus.Ready => "ready",
            _ => "failed",
        }, Moment(e.FromTicks), Moment(e.ToTicks), e.IncludeFiles, e.Size, e.MessageCount, e.FileCount, e.SkippedFileCount, e.RequestedAtUtc,
            e.IsUnfinished ? null : view.ExpiresAtUtc);
    }

    private static DateTimeOffset? Moment(long? ticks) => ticks is { } t ? new DateTimeOffset(t, TimeSpan.Zero) : null;
}
