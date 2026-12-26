using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Anthropic;
using Anthropic.Core;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using Audorix.KnockTwice.Application.Ai;
using Audorix.KnockTwice.Domain.Ai;

namespace Audorix.KnockTwice.Infrastructure.AI;

/// <summary>
/// Sends one text to a provider (Phase 88): Claude through Anthropic's SDK, everything else through
/// the OpenAI chat interface, which hosted services and self-hosted servers offer. Neither what is
/// sent nor what comes back is logged, and there are no repeated attempts: somebody is waiting.
/// </summary>
internal sealed class AiTextClient(IHttpClientFactory clients) : IAiTextClient
{
    /// <summary>For addresses set by the installation's administrators, who may use their own network.</summary>
    public const string InstallationClientName = "ai";

    /// <summary>For addresses entered by organizations: public ones only.</summary>
    public const string OrganizationClientName = "ai-organization";

    public async Task<AiTextResult> CompleteAsync(AiTextProvider provider, string instructions, string text, CancellationToken cancellationToken)
    {
        using var http = clients.CreateClient(provider.ChosenByOrganization ? OrganizationClientName : InstallationClientName);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(provider.Timeout);
        try
        {
            var result = provider.Provider == AiProviderKinds.Anthropic
                ? await AskClaudeAsync(http, provider, instructions, text, timeout.Token).ConfigureAwait(false)
                : await AskOpenAiCompatibleAsync(http, provider, instructions, text, timeout.Token).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(result.Text) ? throw new AiException("ai_response_invalid", result.InputTokens, result.OutputTokens) : result;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException or IOException or AnthropicIOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new AiException("ai_provider_unavailable");
        }
    }

    private static async Task<AiTextResult> AskClaudeAsync(HttpClient http, AiTextProvider provider, string instructions, string text, CancellationToken cancellationToken)
    {
        // The key is always given, so the SDK never looks for one in the environment.
        var client = new AnthropicClient(new ClientOptions
        {
            HttpClient = http,
            BaseUrl = provider.Endpoint.AbsoluteUri.TrimEnd('/'),
            ApiKey = provider.Key ?? string.Empty,
            MaxRetries = 0,
            Timeout = provider.Timeout,
        });
        var request = new MessageCreateParams
        {
            Model = provider.Model,
            MaxTokens = provider.MaxOutputTokens,
            System = instructions,
            Messages = [new UserMessageParam { Content = text }],
        };
        if (TakesEffort(provider.Model))
        {
            request = request with { OutputConfig = new OutputConfig { Effort = Effort.Low } };
        }

        Message message;
        try
        {
            message = await client.Messages.Create(request, cancellationToken).ConfigureAwait(false);
        }
        catch (AnthropicApiException ex)
        {
            throw Refused(ex.StatusCode);
        }
        catch (AnthropicInvalidDataException)
        {
            throw new AiException("ai_response_invalid");
        }

        // Text that was read from or written to the cache is counted apart.
        var input = message.Usage.InputTokens + (message.Usage.CacheReadInputTokens ?? 0) + (message.Usage.CacheCreationInputTokens ?? 0);
        var output = message.Usage.OutputTokens;
        if (message.StopReason == StopReason.Refusal)
        {
            // Another model would only be asked if the organization had agreed to it (ADR-052).
            throw new AiException("ai_declined", input, output);
        }

        return message.StopReason == StopReason.EndTurn
            ? new AiTextResult(string.Concat(message.Content.Select(block => block.Value).OfType<TextBlock>().Select(block => block.Text)).Trim(), input, output)
            : throw new AiException("ai_response_invalid", input, output);
    }

    /// <summary>Models before the 4.6 generation refuse the setting.</summary>
    private static bool TakesEffort(string model) =>
        !model.Contains("haiku-4", StringComparison.OrdinalIgnoreCase) && !model.Contains("sonnet-4-5", StringComparison.OrdinalIgnoreCase);

    private static async Task<AiTextResult> AskOpenAiCompatibleAsync(HttpClient http, AiTextProvider provider, string instructions, string text, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, provider.Endpoint.AbsoluteUri.TrimEnd('/') + "/chat/completions");
        if (!string.IsNullOrEmpty(provider.Key))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", provider.Key);
        }

        request.Content = JsonContent.Create(new
        {
            model = provider.Model,
            temperature = 0,
            max_tokens = provider.MaxOutputTokens,
            messages = new object[] { new { role = "system", content = instructions }, new { role = "user", content = text } },
        });
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw Refused(response.StatusCode);
        }

        string answer;
        long input, output;
        try
        {
            using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), cancellationToken: cancellationToken).ConfigureAwait(false);
            var choice = body.RootElement.GetProperty("choices")[0];
            answer = choice.GetProperty("message").GetProperty("content").GetString()?.Trim() ?? string.Empty;

            // Some self-hosted servers do not count. Three characters for a token is rather too many tokens than too few.
            var usage = body.RootElement.TryGetProperty("usage", out var reported) && reported.ValueKind == JsonValueKind.Object ? reported : default;
            input = Count(usage, "prompt_tokens") ?? (instructions.Length + text.Length + 2) / 3;
            output = Count(usage, "completion_tokens") ?? (answer.Length + 2) / 3;
            if (choice.TryGetProperty("finish_reason", out var reason) && reason.ValueKind == JsonValueKind.String && reason.GetString() is "length" or "content_filter")
            {
                throw new AiException(reason.GetString() == "length" ? "ai_response_invalid" : "ai_declined", input, output);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException)
        {
            throw new AiException("ai_response_invalid");
        }

        return new AiTextResult(answer, input, output);
    }

    private static long? Count(JsonElement usage, string name) =>
        usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var count) && count >= 0 ? count : null;

    internal static AiException Refused(HttpStatusCode status) => new((int)status switch
    {
        401 or 403 => "ai_key_rejected",
        429 => "ai_rate_limited",
        >= 500 => "ai_provider_unavailable",
        _ => "ai_request_rejected",
    });
}
