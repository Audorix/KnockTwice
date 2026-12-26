using System.Net;
using System.Net.Sockets;
using Audorix.KnockTwice.Domain.Ai;

namespace Audorix.KnockTwice.Application.Ai;

/// <summary>Bound to the <c>AI</c> section. Administrators can change it while the server runs.</summary>
public sealed class AiSettings
{
    public const string SectionName = "AI";

    /// <summary>Organizations may choose the installation's provider instead of their own.</summary>
    public bool OfferToOrganizations { get; set; }

    /// <summary>Jobs one server sends to providers at the same time (Phase 91), 1 to 16. A small server of your own may only manage one.</summary>
    public int JobsAtOnce { get; set; } = 2;

    /// <summary>How often to look for jobs, and whether a running one was cancelled.</summary>
    public TimeSpan JobPollInterval { get; set; } = TimeSpan.FromSeconds(2);
}

/// <param name="Provider">One of <see cref="AiProviderKinds"/>.</param>
/// <param name="ChosenByOrganization">The address was entered by an organization, so it must not lead into the server's network.</param>
public sealed record AiTextProvider(string Provider, Uri Endpoint, string Model, string? Key, int MaxOutputTokens, TimeSpan Timeout, bool ChosenByOrganization)
{
    /// <summary>Without the key: this may reach a log.</summary>
    public override string ToString() => $"{Provider} {Endpoint.Host} {Model}";
}

/// <param name="InputTokens">As counted by the provider, or an estimate when it does not say.</param>
public sealed record AiTextResult(string Text, long InputTokens, long OutputTokens);

/// <summary>The provider could not be used. <see cref="Code"/> is safe to show; what the provider said is not.</summary>
public sealed class AiException(string code, long inputTokens = 0, long outputTokens = 0) : Exception(code)
{
    public string Code { get; } = code;

    /// <summary>Also a refused or cut off answer is paid for.</summary>
    public long InputTokens { get; } = inputTokens;

    public long OutputTokens { get; } = outputTokens;
}

/// <summary>One instruction, one text, one answer: what every text capability needs from a provider.</summary>
public interface IAiTextClient
{
    /// <exception cref="AiException">The provider could not be used, or its answer cannot.</exception>
    Task<AiTextResult> CompleteAsync(AiTextProvider provider, string instructions, string text, CancellationToken cancellationToken);
}

/// <param name="ContentType">One of those <see cref="AudioLength"/> knows.</param>
/// <param name="Seconds">Counted towards the limit.</param>
public sealed record AiAudio(byte[] Content, string ContentType, int Seconds);

/// <summary>One recording, one text (Phase 91).</summary>
public interface IAiSpeechClient
{
    /// <returns>Empty when nobody speaks.</returns>
    /// <exception cref="AiException">The provider could not be used, or its answer cannot.</exception>
    Task<string> TranscribeAsync(AiTextProvider provider, AiAudio audio, CancellationToken cancellationToken);
}

/// <summary>The provider set by the installation's administrators.</summary>
public interface IInstallationAi
{
    /// <summary>Null when there is none.</summary>
    AiTextProvider? Find(AiCapability capability);
}

public interface IAiKeyProtector
{
    string Protect(string value);

    string? Unprotect(string value);
}

public sealed record AiLimitWarning(Guid OrganizationId, string OrganizationName, AiCapability Capability, int Month, int Percent, long Used, long Limit);

public sealed record AiOwnerAddress(string Email, string DisplayName, string Language);

public interface IAiStore
{
    Task<AiSetting?> FindSettingAsync(Guid organizationId, AiCapability capability, CancellationToken cancellationToken);

    void Add(AiSetting setting);

    void Remove(AiSetting setting);

    Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken);

    Task SetErrorAsync(Guid organizationId, AiCapability capability, string? errorCode, CancellationToken cancellationToken);

    /// <summary>Newest month first.</summary>
    Task<IReadOnlyList<AiUsage>> ListUsageAsync(Guid organizationId, AiCapability capability, int take, CancellationToken cancellationToken);

    /// <summary>False when the limit has been reached.</summary>
    Task<bool> ReserveAsync(Guid organizationId, AiCapability capability, int month, long tokens, long limit, CancellationToken cancellationToken);

    /// <summary>Exchanges a reservation for what was really used.</summary>
    Task SettleAsync(Guid organizationId, AiCapability capability, int month, long reserved, long inputTokens, long outputTokens, CancellationToken cancellationToken);

    /// <summary>Owners are warned again under a new limit.</summary>
    Task ForgetWarningsAsync(Guid organizationId, AiCapability capability, int month, CancellationToken cancellationToken);

    /// <summary>Usage of the month over 80 % or 100 % of the limit that owners were not emailed about.</summary>
    Task<IReadOnlyList<AiLimitWarning>> ListWarningsAsync(int month, CancellationToken cancellationToken);

    /// <summary>True for one caller only.</summary>
    Task<bool> ClaimWarningAsync(AiLimitWarning warning, CancellationToken cancellationToken);

    /// <summary>The email could not be sent: tried again later.</summary>
    Task ReleaseWarningAsync(AiLimitWarning warning, CancellationToken cancellationToken);

    Task<IReadOnlyList<AiOwnerAddress>> ListOwnersAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>Tells people where text goes: to this installation's own network, or outside.</summary>
public static class AiAddress
{
    private static readonly string[] OwnNames = [".localhost", ".local", ".internal", ".lan", ".home.arpa"];

    public static bool IsLocal(Uri endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        var host = endpoint.DnsSafeHost;
        if (IPAddress.TryParse(host, out var parsed))
        {
            var ip = parsed.IsIPv4MappedToIPv6 ? parsed.MapToIPv4() : parsed;
            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                return IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal;
            }

            var bytes = ip.GetAddressBytes();
            return bytes[0] is 10 or 127 || (bytes[0] == 172 && bytes[1] is >= 16 and < 32) || (bytes[0] == 192 && bytes[1] == 168) || (bytes[0] == 169 && bytes[1] == 254);
        }

        // A name without a dot (a container or a computer) or one that never leaves the network.
        return !host.Contains('.', StringComparison.Ordinal)
            || OwnNames.Any(end => host.EndsWith(end, StringComparison.OrdinalIgnoreCase));
    }
}
