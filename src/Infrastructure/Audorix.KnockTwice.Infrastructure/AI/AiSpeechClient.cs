using System.Net.Http.Headers;
using System.Text.Json;
using Audorix.KnockTwice.Application.Ai;
using Audorix.KnockTwice.Domain.Ai;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Infrastructure.AI;

/// <summary>
/// Turns speech into text through the OpenAI transcription interface (Phase 91), which hosted
/// services and self-hosted servers offer. Neither the recording nor the text is logged. The queue
/// tries again, not this client.
/// </summary>
internal sealed class AiSpeechClient(IHttpClientFactory clients) : IAiSpeechClient
{
    public async Task<string> TranscribeAsync(AiTextProvider provider, AiAudio audio, CancellationToken cancellationToken)
    {
        using var http = clients.CreateClient(provider.ChosenByOrganization ? AiTextClient.OrganizationClientName : AiTextClient.InstallationClientName);
        http.Timeout = Timeout.InfiniteTimeSpan; // Longer than for texts, see below.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(provider.Timeout);

        // Services recognize the kind of file by its name. The name says nothing about the recording.
        using var file = new ByteArrayContent(audio.Content);
        file.Headers.ContentType = new MediaTypeHeaderValue(audio.ContentType);
        using var form = new MultipartFormDataContent
        {
            { file, "file", "audio." + audio.ContentType switch { "audio/webm" => "webm", "audio/ogg" => "ogg", "audio/mp4" => "m4a", "audio/mpeg" => "mp3", _ => "wav" } },
            { new StringContent(provider.Model), "model" },
            { new StringContent("json"), "response_format" }, // The only one that every model knows.
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, provider.Endpoint.AbsoluteUri.TrimEnd('/') + "/audio/transcriptions") { Content = form };
        if (!string.IsNullOrEmpty(provider.Key))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", provider.Key);
        }

        try
        {
            using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw AiTextClient.Refused(response.StatusCode);
            }

            using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false), cancellationToken: timeout.Token).ConfigureAwait(false);

            // An empty text is an answer too: nobody spoke.
            return body.RootElement.GetProperty("text").GetString()?.Trim() ?? throw new AiException("ai_response_invalid");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            throw new AiException("ai_response_invalid");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new AiException("ai_provider_unavailable");
        }
    }
}

/// <summary>The installation's provider for speech-to-text.</summary>
public sealed class AiSpeechOptions
{
    public const string SectionName = "AI:Speech";

    public string Provider { get; set; } = "None";

    public string Endpoint { get; set; } = string.Empty;

    public string Model { get; set; } = string.Empty;

    /// <summary>Self-hosted servers often have none.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Null when switched off, or not complete.</summary>
    public AiTextProvider? ToProvider() =>
        Provider != "None" && new AiSpeechOptionsValidator().Validate(null, this).Succeeded
            ? new AiTextProvider(AiProviderKinds.OpenAiCompatible, new Uri(Endpoint), Model, ApiKey, 0, AiService.SpeechTimeout, ChosenByOrganization: false)
            : null;

    public static AiTextProvider? Find(IConfiguration configuration)
    {
        var options = new AiSpeechOptions();
        configuration.GetSection(SectionName).Bind(options);
        return options.ToProvider();
    }
}

public sealed class AiSpeechOptionsValidator : IValidateOptions<AiSpeechOptions>
{
    public ValidateOptionsResult Validate(string? name, AiSpeechOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var errors = new List<string>();
        if (options.Provider is not ("None" or AiProviderKinds.OpenAiCompatible))
        {
            errors.Add("AI:Speech:Provider must be None or OpenAICompatible.");
        }

        if (options.Provider != "None")
        {
            if (!Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var endpoint) || endpoint.Scheme is not ("http" or "https"))
            {
                errors.Add("AI:Speech:Endpoint must be an absolute HTTP or HTTPS base URL.");
            }

            if (string.IsNullOrWhiteSpace(options.Model))
            {
                errors.Add("AI:Speech:Model is required when speech-to-text is enabled.");
            }
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
