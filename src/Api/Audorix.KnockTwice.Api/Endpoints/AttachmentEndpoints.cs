using Audorix.KnockTwice.Api.Identity;
using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Contracts.V1.Attachments;
using Audorix.KnockTwice.Domain.Attachments;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Audorix.KnockTwice.Api.Endpoints;

/// <summary>
/// Attachments (Phase 7): upload into a conversation, metadata, authorized download and removal of
/// unsent uploads. Uploads are <c>multipart/form-data</c> with one file part, streamed and checked
/// against the configured limits while they arrive.
/// </summary>
internal static class AttachmentEndpoints
{
    public static RouteGroupBuilder MapAttachmentEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapPost("/conversations/{conversationId:guid}/attachments", async (
            Guid conversationId, HttpContext http, AttachmentService service, IOptions<AttachmentSettings> settings, CancellationToken ct) =>
        {
            var attachment = await MultipartUpload.ReadFileAsync(http, settings.Value.MaxFileSize, (name, type, stream) =>
                service.UploadAsync(http.User.RequireUserId(), conversationId, name, type, null, stream, ct), ct);
            return TypedResults.Created($"/api/v1/attachments/{attachment.Id}", ToResponse(attachment));
        })
            .RequireAuthorization()
            .WithTags("Attachments")
            .WithSummary("Uploads a file (multipart/form-data, field 'file') into a conversation. Send it with a message using its id. Unsent uploads are removed after 24 hours.");

        var attachments = v1.MapGroup("/attachments").RequireAuthorization().WithTags("Attachments");

        attachments.MapGet("/limits", (IOptions<AttachmentSettings> settings, IMalwareScanner scanner) =>
        {
            var s = settings.Value;
            return TypedResults.Ok(new AttachmentLimitsResponse(s.MaxFileSize, s.MaxPerMessage, s.UserQuota, s.EffectiveExtensions.Order(StringComparer.Ordinal).ToList(),
                scanner.Enabled));
        }).WithSummary("Size, count and type limits for uploads.");

        attachments.MapGet("/{attachmentId:guid}", async (Guid attachmentId, HttpContext http, AttachmentService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.GetAsync(http.User.RequireUserId(), attachmentId, ct))))
            .WithSummary("Attachment metadata: your own uploads in any state, others' once ready and visible to you.");

        attachments.MapGet("/{attachmentId:guid}/content", async (
            Guid attachmentId, bool? download, HttpContext http, AttachmentService service, CancellationToken ct) =>
        {
            var userId = http.User.RequireUserId();
            var authorized = await service.AuthorizeReadAsync(userId, attachmentId, ct);
            var etag = new EntityTagHeaderValue($"\"{authorized.Sha256}\"");
            SetDownloadHeaders(http.Response, authorized.FileName, authorized.ContentType, download == true, cacheable: true);
            if (http.Request.Headers.IfNoneMatch.ToString().Contains(etag.Tag.ToString(), StringComparison.Ordinal))
            {
                http.Response.Headers.ETag = etag.ToString();
                return Results.StatusCode(StatusCodes.Status304NotModified);
            }

            http.Response.Headers.ETag = etag.ToString();
            return await ServeAsync(http, authorized, etag.Tag.ToString(), range => service.OpenAsync(userId, attachmentId, range, ct));
        }).WithSummary("Downloads an attachment. Authorized on every request through its conversation; images, audio and video are shown inline unless download=true. Supports a single byte range (Range: bytes=…) for seeking.");

        attachments.MapDelete("/{attachmentId:guid}", async (Guid attachmentId, HttpContext http, AttachmentService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(http.User.RequireUserId(), attachmentId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Removes your own unsent upload. Sent files are removed by deleting their message.");

        return v1;
    }

    internal static MessageAttachmentResponse ToMessageAttachment(AttachmentView view) =>
        new(view.Id, view.FileName, view.ContentType, KindName(view.Kind), view.Size, view.Transcript);

    internal static string KindName(FileKind kind) => kind switch
    {
        FileKind.Image => "image",
        FileKind.Audio => "audio",
        FileKind.Video => "video",
        _ => "file",
    };

    /// <summary>
    /// Phase 67: sends the whole file, or one byte range of it (206 with <c>Content-Range</c>) so audio
    /// and video can seek on every storage provider. A range starting past the end gets 416. With
    /// <c>If-Range</c>, the range applies only while the file is unchanged (its ETag still matches).
    /// </summary>
    internal static async Task<IResult> ServeAsync(HttpContext http, Attachment authorized, string? etag, Func<ByteRange?, Task<AttachmentContent>> open)
    {
        var size = authorized.Size;
        http.Response.Headers.AcceptRanges = "bytes";
        var ifRange = http.Request.Headers.IfRange.ToString();
        var range = ifRange.Length == 0 || (etag is not null && ifRange == etag)
            ? ByteRange.Parse(http.Request.Headers.Range.ToString(), size, out var satisfiable)
            : ByteRange.Parse(null, size, out satisfiable);
        if (!satisfiable)
        {
            http.Response.Headers.ContentRange = $"bytes */{size}";
            return Results.StatusCode(StatusCodes.Status416RangeNotSatisfiable);
        }

        var content = await open(range);
        if (range is { } part)
        {
            http.Response.StatusCode = StatusCodes.Status206PartialContent;
            http.Response.Headers.ContentRange = part.ContentRange(size);
            http.Response.ContentLength = part.Length;
        }
        else
        {
            http.Response.ContentLength = size;
        }

        return Results.Stream(content.Content, content.Attachment.ContentType);
    }

    private static AttachmentResponse ToResponse(Attachment a) => new(
        a.Id, a.ConversationId, a.FileName, a.ContentType, KindName(FileTypes.KindOf(a.ContentType)), a.Size, StatusName(a.Status), a.MessageEntryId, a.CreatedAtUtc);

    private static string StatusName(AttachmentStatus status) => status switch
    {
        AttachmentStatus.PendingUpload => "pending_upload",
        AttachmentStatus.Quarantined => "quarantined",
        AttachmentStatus.Ready => "ready",
        AttachmentStatus.Rejected => "rejected",
        _ => "deleted",
    };

    /// <summary>
    /// Downloads never execute: only raster images, audio and video may be inline; everything else is an attachment.
    /// The sandboxing CSP and nosniff stop browsers from treating content as a page.
    /// </summary>
    internal static void SetDownloadHeaders(HttpResponse response, string fileName, string contentType, bool forceDownload, bool cacheable)
    {
        var inline = !forceDownload && (FileTypes.IsInlineImage(contentType) || FileTypes.IsMedia(contentType));
        var disposition = new ContentDispositionHeaderValue(inline ? "inline" : "attachment");
        disposition.SetHttpFileName(fileName);
        response.Headers.ContentDisposition = disposition.ToString();
        response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";

        // Revalidate every time so revoked access takes effect at once; private content never goes to shared caches.
        response.Headers.CacheControl = cacheable ? "private, no-cache" : "no-store";
    }
}

/// <summary>Streams the file part of a <c>multipart/form-data</c> request without buffering the whole body.</summary>
internal static class MultipartUpload
{
    private const long EnvelopeAllowance = 64 * 1024;

    public static async Task<T> ReadFileAsync<T>(HttpContext http, long maxFileSize, Func<string, string?, Stream, Task<T>> handler, CancellationToken cancellationToken,
        string tooLargeCode = "attachment_too_large")
    {
        var request = http.Request;
        var limit = maxFileSize + EnvelopeAllowance;
        if (request.ContentLength > limit)
        {
            throw new PayloadTooLargeException(tooLargeCode);
        }

        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodyLimit)
        {
            bodyLimit.MaxRequestBodySize = limit;
        }

        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType)
            || !mediaType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase)
            || HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value is not { Length: > 0 and <= 200 } boundary)
        {
            throw new RequestValidationException("file", "multipart_required");
        }

        try
        {
            var reader = new MultipartReader(boundary, request.Body);
            while (await reader.ReadNextSectionAsync(cancellationToken).ConfigureAwait(false) is { } section)
            {
                if (ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
                    && disposition.IsFileDisposition()
                    && string.Equals(HeaderUtilities.RemoveQuotes(disposition.Name).Value, "file", StringComparison.OrdinalIgnoreCase))
                {
                    var name = HeaderUtilities.RemoveQuotes(disposition.FileNameStar.HasValue ? disposition.FileNameStar : disposition.FileName).Value;
                    return await handler(name ?? string.Empty, section.ContentType, section.Body).ConfigureAwait(false);
                }
            }
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            throw new PayloadTooLargeException(tooLargeCode);
        }
        catch (InvalidDataException)
        {
            throw new RequestValidationException("file", "multipart_required");
        }

        throw new RequestValidationException("file", "required");
    }
}
