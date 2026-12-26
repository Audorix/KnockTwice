using Audorix.KnockTwice.Application.Abstractions;
using Audorix.KnockTwice.Application.Administration;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Email;
using Audorix.KnockTwice.Application.Identity;
using Audorix.KnockTwice.Application.Integrations;
using Audorix.KnockTwice.Application.Organizations;
using Audorix.KnockTwice.Domain.Ai;
using Audorix.KnockTwice.Domain.Organizations;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Application.Ai;

/// <param name="CanChange">Only owners decide about AI.</param>
/// <param name="Shared">The installation's provider when it is offered.</param>
public sealed record AiCapabilityView(AiCapability Capability, bool CanChange, AiSetting? Setting, AiTextProvider? Shared, IReadOnlyList<AiUsage> Usage, int Month);

/// <param name="Reason">Why it is not available, as an error code.</param>
/// <param name="Provider">Who receives the text.</param>
public sealed record AiAvailability(string? Reason, AiTextProvider? Provider);

/// <summary>
/// Which AI provider may be used for what, and how much (Phase 88, ADR-052). For organizations AI is
/// off until an owner switches it on. There is no way to another provider when one fails: text only
/// goes where the organization decided.
/// </summary>
public sealed class AiService(
    IAiStore store,
    IAiTextClient client,
    IAiSpeechClient speech,
    IAiJobStore jobs,
    IInstallationAi installation,
    IAiKeyProtector keys,
    OrganizationService organizations,
    IEmailSender emails,
    AccountEmailComposer composer,
    AuditService audit,
    IOptionsSnapshot<AiSettings> settings,
    IOptions<IntegrationSettings> network,
    IOptions<PublicUrlSettings> urls,
    TimeProvider time)
{
    public const string AnthropicEndpoint = "https://api.anthropic.com";
    private const int MonthsShown = 6;

    /// <summary>Room for an answer. Claude models also think within it.</summary>
    private const int OutputTokens = 4000;
    private const int ClaudeOutputTokens = 16_000;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    /// <summary>Servers of your own can be slow; nobody waits for this with an open request.</summary>
    public static readonly TimeSpan SpeechTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SpeechTestTimeout = TimeSpan.FromSeconds(45);

    // ---- Settings of an organization ---

    public async Task<AiCapabilityView> GetAsync(Guid userId, Guid organizationId, AiCapability capability, CancellationToken cancellationToken)
    {
        var (_, membership) = await organizations.RequireMembershipAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        await organizations.RequirePermissionAsync(userId, organizationId, membership, "organization.manage", OrganizationPermission.Manage, cancellationToken).ConfigureAwait(false);
        return new AiCapabilityView(capability, membership.Role == OrganizationRole.Owner,
            await store.FindSettingAsync(organizationId, capability, cancellationToken).ConfigureAwait(false), Offered(capability),
            await store.ListUsageAsync(organizationId, capability, MonthsShown, cancellationToken).ConfigureAwait(false), AiUsage.MonthOf(time.GetUtcNow()));
    }

    /// <summary>
    /// The organization's own provider. It is asked for a translation, or to listen to a second of silence, before it is saved. Without a
    /// key the saved one is used, but only for the same provider at the same address.
    /// </summary>
    public async Task UseOwnAsync(Guid userId, Guid organizationId, AiCapability capability, string? provider, string? endpoint, string? model, string? key, long limit, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        RequireLimit(capability, limit);

        // Claude takes no audio.
        if (provider != AiProviderKinds.OpenAiCompatible && (provider != AiProviderKinds.Anthropic || capability == AiCapability.Speech))
        {
            throw new RequestValidationException("provider", "ai_provider_invalid");
        }

        var address = ReadAddress(string.IsNullOrWhiteSpace(endpoint) && provider == AiProviderKinds.Anthropic ? AnthropicEndpoint : endpoint);
        var name = model?.Trim();
        if (name is not { Length: > 0 and <= AiSetting.ModelMaxLength } || name.Any(char.IsControl))
        {
            throw new RequestValidationException("model", "ai_model_required");
        }

        var setting = await store.FindSettingAsync(organizationId, capability, cancellationToken).ConfigureAwait(false);
        var secret = key?.Trim();
        if (string.IsNullOrEmpty(secret))
        {
            secret = setting?.ProtectedKey is { } saved && setting.Provider == provider && setting.Endpoint == address.AbsoluteUri ? keys.Unprotect(saved) : null;
        }

        // Self-hosted servers often have no key.
        if ((secret is null && provider == AiProviderKinds.Anthropic) || secret is { Length: > AiSetting.KeyMaxLength } || secret?.Any(char.IsControl) == true)
        {
            throw new RequestValidationException("key", "ai_key_required");
        }

        var month = AiUsage.MonthOf(time.GetUtcNow());
        try
        {
            var candidate = Own(capability, provider, address, name, secret);
            if (capability == AiCapability.Speech)
            {
                await speech.TranscribeAsync(candidate with { Timeout = SpeechTestTimeout }, new AiAudio(AudioLength.Silence(), "audio/wav", 1), cancellationToken).ConfigureAwait(false);
                await store.SettleAsync(organizationId, capability, month, 0, 1, 0, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var answer = await client.CompleteAsync(candidate, Translation.MessageTranslationService.Instructions("es"), "Hello", cancellationToken).ConfigureAwait(false);
                await store.SettleAsync(organizationId, capability, month, 0, answer.InputTokens, answer.OutputTokens, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (AiException ex)
        {
            await store.SettleAsync(organizationId, capability, month, 0, ex.InputTokens, ex.OutputTokens, cancellationToken).ConfigureAwait(false);
            throw Failed(ex);
        }

        await SaveAsync(userId, organizationId, capability, setting, s => s.UseOwn(provider, address.AbsoluteUri, name, secret is null ? null : keys.Protect(secret), limit),
            new() { ["source"] = "own", ["provider"] = provider, ["host"] = address.Host, ["model"] = name, ["limit"] = limit, ["newKey"] = !string.IsNullOrWhiteSpace(key) }, cancellationToken).ConfigureAwait(false);
    }

    public async Task UseSharedAsync(Guid userId, Guid organizationId, AiCapability capability, long limit, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        RequireLimit(capability, limit);
        if (Offered(capability) is null)
        {
            throw new RequestValidationException("source", "ai_not_offered");
        }

        await SaveAsync(userId, organizationId, capability, await store.FindSettingAsync(organizationId, capability, cancellationToken).ConfigureAwait(false),
            s => s.UseShared(limit), new() { ["source"] = "shared", ["limit"] = limit }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The key goes too, and jobs that wait or run are stopped. Usage stays.</summary>
    public async Task SwitchOffAsync(Guid userId, Guid organizationId, AiCapability capability, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        if (await store.FindSettingAsync(organizationId, capability, cancellationToken).ConfigureAwait(false) is not { } setting)
        {
            return;
        }

        store.Remove(setting);
        await SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // A job that was added in this moment finds no setting when it starts.
        var stopped = await jobs.CancelAllAsync(organizationId, capability, null, "ai_off", time.GetUtcNow().UtcTicks, CancellationToken.None).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.AiSwitchedOff, userId, "organization", organizationId.ToString(),
            new Dictionary<string, object?> { ["capability"] = capability.ToString(), ["stoppedJobs"] = stopped }, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Phase 90: support cases translated both ways. Off until an owner has checked the quality and switches it on.</summary>
    public async Task SetSupportCasesAsync(Guid userId, Guid organizationId, bool enabled, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var setting = await store.FindSettingAsync(organizationId, AiCapability.Translation, cancellationToken).ConfigureAwait(false) ?? throw new ConflictException("ai_off");
        if (setting.SupportCases == enabled)
        {
            return;
        }

        setting.TranslateSupportCases(enabled);
        await SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.AiSet, userId, "organization", organizationId.ToString(),
            new Dictionary<string, object?> { ["capability"] = AiCapability.Translation.ToString(), ["supportCases"] = enabled }, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Phase 92: members may have voice notes turned into text. Off until an owner allows it; what has been written down stays.</summary>
    public async Task SetVoiceNotesAsync(Guid userId, Guid organizationId, bool allowed, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var setting = await store.FindSettingAsync(organizationId, AiCapability.Speech, cancellationToken).ConfigureAwait(false) ?? throw new ConflictException("ai_off");
        if (setting.VoiceNotes == allowed)
        {
            return;
        }

        setting.AllowVoiceNotes(allowed);
        await SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        var stopped = allowed ? 0
            : await jobs.CancelAllAsync(organizationId, AiCapability.Speech, AiJobKind.VoiceNote, "ai_off", time.GetUtcNow().UtcTicks, CancellationToken.None).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.AiSet, userId, "organization", organizationId.ToString(),
            new Dictionary<string, object?> { ["capability"] = AiCapability.Speech.ToString(), ["voiceNotes"] = allowed, ["stoppedJobs"] = stopped }, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // ---- Use ---

    public async Task<bool> AllowsVoiceNotesAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await store.FindSettingAsync(organizationId, AiCapability.Speech, cancellationToken).ConfigureAwait(false) is { VoiceNotes: true };

    public async Task<AiAvailability> FindVoiceNotesAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await AllowsVoiceNotesAsync(organizationId, cancellationToken).ConfigureAwait(false)
            ? await FindAsync(organizationId, AiCapability.Speech, cancellationToken).ConfigureAwait(false)
            : new AiAvailability("ai_off", null);

    public async Task<bool> TranslatesSupportCasesAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await store.FindSettingAsync(organizationId, AiCapability.Translation, cancellationToken).ConfigureAwait(false) is { SupportCases: true };


    /// <summary>Whether a capability can be used, and who would receive the text. Null for the organization means personal chats.</summary>
    public async Task<AiAvailability> FindAsync(Guid? organizationId, AiCapability capability, CancellationToken cancellationToken)
    {
        if (organizationId is not { } id)
        {
            return installation.Find(capability) is { } shared ? new(null, shared) : new("ai_not_configured", null);
        }

        var setting = await store.FindSettingAsync(id, capability, cancellationToken).ConfigureAwait(false);
        var (reason, provider) = Provider(setting, capability);
        if (reason is not null)
        {
            return new(reason, null);
        }

        var usage = await store.ListUsageAsync(id, capability, 1, cancellationToken).ConfigureAwait(false);
        return new(usage is [var last] && last.Month == AiUsage.MonthOf(time.GetUtcNow()) && last.InputTokens + last.OutputTokens >= setting!.MonthlyTokenLimit ? "ai_limit_reached" : null, provider);
    }

    /// <summary>Sends one text to the provider decided for the organization, within its limit.</summary>
    public async Task<string> CompleteAsync(Guid? organizationId, AiCapability capability, string instructions, string text, CancellationToken cancellationToken)
    {
        if (organizationId is not { } id)
        {
            try
            {
                return (await client.CompleteAsync(installation.Find(capability) ?? throw new ConflictException("ai_not_configured"), instructions, text, cancellationToken).ConfigureAwait(false)).Text;
            }
            catch (AiException ex)
            {
                throw Failed(ex);
            }
        }

        return await SpendAsync(id, capability, 200 + (instructions.Length / 4) + text.Length, async provider =>
        {
            var result = await client.CompleteAsync(provider, instructions, text, cancellationToken).ConfigureAwait(false);
            return (result.Text, result.InputTokens, result.OutputTokens);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Has a recording written down by the organization's provider, within its limit (Phase 91). For
    /// jobs only: it can take minutes. A recording that was sent and given up is counted, because
    /// providers charge for it.
    /// </summary>
    public Task<string> TranscribeAsync(Guid organizationId, AiAudio audio, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(audio);
        return SpendAsync(organizationId, AiCapability.Speech, audio.Seconds, async provider =>
            (await speech.TranscribeAsync(provider, audio, cancellationToken).ConfigureAwait(false), audio.Seconds, 0), cancellationToken);
    }

    private async Task<string> SpendAsync(
        Guid id, AiCapability capability, long reserved, Func<AiTextProvider, Task<(string Text, long Input, long Output)>> ask, CancellationToken cancellationToken)
    {
        var setting = await store.FindSettingAsync(id, capability, cancellationToken).ConfigureAwait(false);
        var (reason, provider) = Provider(setting, capability);
        if (reason is not null)
        {
            throw new ConflictException(reason);
        }

        // Reserved first, so that many requests at once cannot run far over the limit.
        var month = AiUsage.MonthOf(time.GetUtcNow());
        if (!await store.ReserveAsync(id, capability, month, reserved, setting!.MonthlyTokenLimit, cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("ai_limit_reached");
        }

        // Settled in every case, also when the person has left.
        try
        {
            var (text, input, output) = await ask(provider!).ConfigureAwait(false);
            await store.SettleAsync(id, capability, month, reserved, input, output, CancellationToken.None).ConfigureAwait(false);
            if (setting.ErrorCode is not null)
            {
                await store.SetErrorAsync(id, capability, null, CancellationToken.None).ConfigureAwait(false);
            }

            return text;
        }
        catch (AiException ex)
        {
            await store.SettleAsync(id, capability, month, reserved, ex.InputTokens, ex.OutputTokens, CancellationToken.None).ConfigureAwait(false);
            if (ex.Code is not ("ai_declined" or "ai_response_invalid"))
            {
                await store.SetErrorAsync(id, capability, ex.Code, CancellationToken.None).ConfigureAwait(false);
            }

            throw Failed(ex);
        }
        catch
        {
            await store.SettleAsync(id, capability, month, reserved, capability == AiCapability.Speech ? reserved : 0, 0, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    // ---- Warnings (worker) ---

    /// <summary>Emails owners once at 80 % and once at 100 % of a month's limit.</summary>
    public async Task<IReadOnlyList<(AiLimitWarning Warning, int Sent)>> WarnAsync(CancellationToken cancellationToken)
    {
        var done = new List<(AiLimitWarning, int)>();
        foreach (var warning in await store.ListWarningsAsync(AiUsage.MonthOf(time.GetUtcNow()), cancellationToken).ConfigureAwait(false))
        {
            if (!await store.ClaimWarningAsync(warning, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            var owners = await store.ListOwnersAsync(warning.OrganizationId, cancellationToken).ConfigureAwait(false);
            var sent = 0;
            foreach (var owner in owners)
            {
                try
                {
                    await emails.SendAsync(composer.AiLimitWarning(owner.Email, owner.DisplayName, owner.Language, warning,
                        new Uri(urls.Value.BaseUri, $"organizations/{warning.OrganizationId}")), cancellationToken).ConfigureAwait(false);
                    sent++;
                }
                catch (EmailDeliveryException)
                {
                    // The others still get theirs.
                }
            }

            if (sent == 0 && owners.Count > 0)
            {
                await store.ReleaseWarningAsync(warning, cancellationToken).ConfigureAwait(false);
            }

            done.Add((warning, sent));
        }

        return done;
    }

    private (string? Reason, AiTextProvider? Provider) Provider(AiSetting? setting, AiCapability capability)
    {
        if (setting is null)
        {
            return ("ai_off", null);
        }

        if (setting.Source == AiSource.Shared)
        {
            return Offered(capability) is { } shared ? (null, shared) : ("ai_not_offered", null);
        }

        var key = setting.ProtectedKey is { } saved ? keys.Unprotect(saved) : null;
        return setting.ProtectedKey is not null && key is null
            ? ("ai_key_rejected", null) // Protected with keys this installation no longer has.
            : (null, Own(capability, setting.Provider!, new Uri(setting.Endpoint!), setting.Model!, key));
    }

    private AiTextProvider? Offered(AiCapability capability) => settings.Value.OfferToOrganizations ? installation.Find(capability) : null;

    private static AiTextProvider Own(AiCapability capability, string provider, Uri address, string model, string? key) =>
        new(provider, address, model, key, provider == AiProviderKinds.Anthropic ? ClaudeOutputTokens : OutputTokens, capability == AiCapability.Speech ? SpeechTimeout : Timeout, ChosenByOrganization: true);

    private Uri ReadAddress(string? value) =>
        value?.Trim() is { Length: > 0 and <= AiSetting.EndpointMaxLength } text && Uri.TryCreate(text.TrimEnd('/'), UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && network.Value.AllowPrivateNetworks))
            && uri is { UserInfo.Length: 0, Query.Length: 0, Fragment.Length: 0 }
            ? uri
            : throw new RequestValidationException("endpoint", "ai_endpoint_invalid");

    private static void RequireLimit(AiCapability capability, long limit)
    {
        if (capability == AiCapability.Speech)
        {
            if (limit is < 60 or > AiSetting.MaxMinutes * 60)
            {
                throw new RequestValidationException("monthlyMinuteLimit", "ai_minutes_invalid");
            }

            return;
        }

        if (limit is < AiSetting.MinLimit or > AiSetting.MaxLimit)
        {
            throw new RequestValidationException("monthlyTokenLimit", "ai_limit_invalid");
        }
    }

    private async Task RequireOwnerAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var (_, membership) = await organizations.RequireMembershipAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        if (membership.Role != OrganizationRole.Owner)
        {
            throw new ForbiddenException();
        }
    }

    private async Task SaveAsync(Guid userId, Guid organizationId, AiCapability capability, AiSetting? setting, Action<AiSetting> change, Dictionary<string, object?> details, CancellationToken cancellationToken)
    {
        var limit = setting?.MonthlyTokenLimit;
        if (setting is null)
        {
            setting = AiSetting.Create(organizationId, capability);
            store.Add(setting);
        }

        change(setting);
        await SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (limit != setting.MonthlyTokenLimit)
        {
            await store.ForgetWarningsAsync(organizationId, capability, AiUsage.MonthOf(time.GetUtcNow()), cancellationToken).ConfigureAwait(false);
        }

        details["capability"] = capability.ToString();
        await audit.RecordAsync(AuditActions.AiSet, userId, "organization", organizationId.ToString(), details, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        if (!await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("conflict");
        }
    }

    private static DependencyUnavailableException Failed(AiException ex) => new(ex.Code);
}
