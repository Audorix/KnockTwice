using System.Security.Cryptography;
using Audorix.KnockTwice.Application.Ai;
using Audorix.KnockTwice.Domain.Ai;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;

namespace Audorix.KnockTwice.Infrastructure.AI;

/// <summary>The provider chosen in the administration, or the single one of older settings. Read every time, so a change applies at once.</summary>
internal sealed class InstallationAi(IConfiguration configuration) : IInstallationAi
{
    public AiTextProvider? Find(AiCapability capability)
    {
        if (capability == AiCapability.Speech)
        {
            return AiSpeechOptions.Find(configuration);
        }

        var active = configuration[$"{AiTranslationOptions.SectionName}:ActiveProviderId"];
        var options = new AiTranslationOptions();
        configuration.GetSection(string.IsNullOrWhiteSpace(active) ? AiTranslationOptions.SectionName : $"{AiTranslationOptions.SectionName}:Providers:{active}").Bind(options);
        return options.ToProvider();
    }
}

/// <summary>Organizations' provider keys at rest, protected with the installation's Data Protection key ring.</summary>
internal sealed class AiKeyProtector(IDataProtectionProvider provider) : IAiKeyProtector
{
    // Never rename: stored keys are protected with this purpose.
    private readonly IDataProtector _protector = provider.CreateProtector("Audorix.KnockTwice.Ai.v1");

    public string Protect(string value) => _protector.Protect(value);

    public string? Unprotect(string value)
    {
        try
        {
            return _protector.Unprotect(value);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
