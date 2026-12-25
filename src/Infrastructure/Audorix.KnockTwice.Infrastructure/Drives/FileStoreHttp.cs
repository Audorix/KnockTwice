using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Audorix.KnockTwice.Application.Drives;
using Microsoft.Extensions.Logging;

namespace Audorix.KnockTwice.Infrastructure.Drives;

/// <summary>Requests of the app itself to a company drive (Phase 83): one short retry when it is busy, and failures by kind.</summary>
internal abstract class FileStoreHttp(IHttpClientFactory clients, ILogger logger)
{
    public const string HttpClientName = "company-storage";

    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(5);

    protected abstract DriveFailure Classify(HttpStatusCode status, string? reason);

    /// <summary>The caller disposes the answer. Statuses in <paramref name="expected"/> are answers too.</summary>
    protected async Task<HttpResponseMessage> SendAsync(
        string? accessToken, HttpMethod method, string address, CancellationToken cancellationToken, Func<HttpContent>? content = null, bool repeatable = true, params HttpStatusCode[] expected)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, address) { Content = content?.Invoke() };
            if (accessToken is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            }

            HttpResponseMessage response;
            try
            {
                response = await clients.CreateClient(HttpClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
            {
                throw new DriveException(DriveFailure.Unavailable, ex);
            }

            if (response.IsSuccessStatusCode || expected.Contains(response.StatusCode))
            {
                return response;
            }

            using (response)
            {
                var reason = await ReasonAsync(response, cancellationToken).ConfigureAwait(false);
                var failure = Classify(response.StatusCode, reason);
                var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1);
                if (failure != DriveFailure.Busy || attempt > 1 || wait > LongestWait || !repeatable)
                {
                    logger.LogWarning("Company storage refused {Method} ({Status}, {Reason}).", method, (int)response.StatusCode, reason ?? "unknown");
                    throw new DriveException(failure);
                }

                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    protected async Task<JsonElement> JsonAsync(string? accessToken, HttpMethod method, string address, CancellationToken cancellationToken, Func<HttpContent>? content = null)
    {
        using var response = await SendAsync(accessToken, method, address, cancellationToken, content).ConfigureAwait(false);
        return await ParseAsync(response, cancellationToken).ConfigureAwait(false) ?? throw new DriveException(DriveFailure.Unavailable);
    }

    protected static string Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : throw new DriveException(DriveFailure.Unavailable);

    protected static DriveTokens Token(JsonElement answer) =>
        new(Text(answer, "access_token"), TimeSpan.FromSeconds(answer.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 3600), null, null);

    /// <summary>The content stays open for a repeated request.</summary>
    protected static Func<HttpContent> Upload(Stream content, long length) => () =>
    {
        if (content.CanSeek)
        {
            content.Position = 0;
        }

        var upload = new StreamContent(new OpenStream(content));
        upload.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        upload.Headers.ContentLength = length;
        return upload;
    };

    /// <summary>The answer's content; closing it closes the answer.</summary>
    protected static async Task<Stream> ContentAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return new AnswerStream(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), response);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private static async Task<string?> ReasonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (await ParseAsync(response, cancellationToken).ConfigureAwait(false) is not { } body || !body.TryGetProperty("error", out var error))
        {
            return null;
        }

        string? reason = null;
        if (error.ValueKind == JsonValueKind.String)
        {
            reason = error.GetString();
        }
        else if (error.ValueKind == JsonValueKind.Object)
        {
            reason = error.TryGetProperty("errors", out var list) && list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0
                && list[0].ValueKind == JsonValueKind.Object && list[0].TryGetProperty("reason", out var first) ? first.ToString()
                : error.TryGetProperty("code", out var code) ? code.ToString() : null;
        }

        return reason is { Length: > 0 and <= 60 } ? reason : null;
    }

    private static async Task<JsonElement?> ParseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            await response.Content.LoadIntoBufferAsync(1024 * 1024, cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false));
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or IOException)
        {
            return null;
        }
    }

    private class OpenStream(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => inner.ReadAsync(buffer, cancellationToken);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class AnswerStream(Stream inner, HttpResponseMessage response) : OpenStream(inner)
    {
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                response.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
