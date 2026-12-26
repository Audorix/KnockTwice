using Audorix.KnockTwice.Application.Ai;
using Audorix.KnockTwice.Application.Translation;
using Audorix.KnockTwice.Domain.Ai;
using Audorix.KnockTwice.Domain.Organizations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.KnockTwice.Infrastructure.Persistence;

/// <summary>Organizations' AI settings and usage (Phase 88).</summary>
internal sealed class EfAiStore(ChatXDbContext db) : IAiStore
{
    public Task<AiSetting?> FindSettingAsync(Guid organizationId, AiCapability capability, CancellationToken cancellationToken) =>
        db.AiSettings.FirstOrDefaultAsync(s => s.OrganizationId == organizationId && s.Capability == capability, cancellationToken);

    public void Add(AiSetting setting) => db.AiSettings.Add(setting);

    public void Remove(AiSetting setting) => db.AiSettings.Remove(setting);

    public Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken) => db.TrySaveChangesAsync(cancellationToken);

    public Task SetErrorAsync(Guid organizationId, AiCapability capability, string? errorCode, CancellationToken cancellationToken) =>
        db.AiSettings.Where(s => s.OrganizationId == organizationId && s.Capability == capability)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ErrorCode, errorCode), cancellationToken);

    public async Task<IReadOnlyList<AiUsage>> ListUsageAsync(Guid organizationId, AiCapability capability, int take, CancellationToken cancellationToken) =>
        await db.AiUsage.AsNoTracking().Where(u => u.OrganizationId == organizationId && u.Capability == capability)
            .OrderByDescending(u => u.Month).Take(take).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<bool> ReserveAsync(Guid organizationId, AiCapability capability, int month, long tokens, long limit, CancellationToken cancellationToken)
    {
        await StartMonthAsync(organizationId, capability, month, cancellationToken).ConfigureAwait(false);
        return await Usage(organizationId, capability, month).Where(u => u.InputTokens + u.OutputTokens + u.ReservedTokens < limit)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.ReservedTokens, u => u.ReservedTokens + tokens), cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task SettleAsync(Guid organizationId, AiCapability capability, int month, long reserved, long inputTokens, long outputTokens, CancellationToken cancellationToken)
    {
        await StartMonthAsync(organizationId, capability, month, cancellationToken).ConfigureAwait(false);
        await Usage(organizationId, capability, month).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.ReservedTokens, u => u.ReservedTokens - reserved)
            .SetProperty(u => u.InputTokens, u => u.InputTokens + inputTokens)
            .SetProperty(u => u.OutputTokens, u => u.OutputTokens + outputTokens)
            .SetProperty(u => u.Requests, u => u.Requests + 1), cancellationToken).ConfigureAwait(false);
    }

    public Task ForgetWarningsAsync(Guid organizationId, AiCapability capability, int month, CancellationToken cancellationToken) =>
        Usage(organizationId, capability, month).ExecuteUpdateAsync(s => s.SetProperty(u => u.WarnedPercent, 0), cancellationToken);

    public async Task<IReadOnlyList<AiLimitWarning>> ListWarningsAsync(int month, CancellationToken cancellationToken)
    {
        var rows = await (from u in db.AiUsage
                          join s in db.AiSettings on new { u.OrganizationId, u.Capability } equals new { s.OrganizationId, s.Capability }
                          join o in db.Organizations on u.OrganizationId equals o.Id
                          let used = u.InputTokens + u.OutputTokens
                          where u.Month == month && ((used >= s.MonthlyTokenLimit && u.WarnedPercent < 100) || (used * 5 >= s.MonthlyTokenLimit * 4 && u.WarnedPercent < 80))
                          select new { u.OrganizationId, o.Name, u.Capability, Used = used, Limit = s.MonthlyTokenLimit }).AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(r => new AiLimitWarning(r.OrganizationId, r.Name, r.Capability, month, r.Used >= r.Limit ? 100 : 80, r.Used, r.Limit)).ToList();
    }

    public async Task<bool> ClaimWarningAsync(AiLimitWarning warning, CancellationToken cancellationToken) =>
        await Usage(warning.OrganizationId, warning.Capability, warning.Month).Where(u => u.WarnedPercent < warning.Percent)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.WarnedPercent, warning.Percent), cancellationToken).ConfigureAwait(false) == 1;

    public Task ReleaseWarningAsync(AiLimitWarning warning, CancellationToken cancellationToken) =>
        Usage(warning.OrganizationId, warning.Capability, warning.Month).Where(u => u.WarnedPercent == warning.Percent)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.WarnedPercent, warning.Percent == 100 ? 80 : 0), cancellationToken);

    public async Task<IReadOnlyList<AiOwnerAddress>> ListOwnersAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await (from m in db.OrganizationMembers
               join u in db.Users on m.UserId equals u.Id
               join p in db.UserProfiles on u.Id equals p.UserId
               where m.OrganizationId == organizationId && m.Role == OrganizationRole.Owner && m.Status == MembershipStatus.Active
                   && u.DisabledAtUtc == null && u.EmailConfirmed && u.Email != null
               select new AiOwnerAddress(u.Email!, p.DisplayName, p.UiLanguage)).ToListAsync(cancellationToken).ConfigureAwait(false);

    private IQueryable<AiUsage> Usage(Guid organizationId, AiCapability capability, int month) =>
        db.AiUsage.Where(u => u.OrganizationId == organizationId && u.Capability == capability && u.Month == month);

    private async Task StartMonthAsync(Guid organizationId, AiCapability capability, int month, CancellationToken cancellationToken)
    {
        if (await Usage(organizationId, capability, month).AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var usage = AiUsage.Start(organizationId, capability, month);
        db.AiUsage.Add(usage);
        await db.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false); // False: another request was first.
        db.Entry(usage).State = EntityState.Detached;
    }
}

/// <summary>Saved translations. The message remains the only original.</summary>
internal sealed class EfMessageTranslationStore(ChatXDbContext db, TimeProvider time) : IMessageTranslationStore
{
    public Task<string?> FindAsync(Guid messageId, string language, string sourceHash, CancellationToken cancellationToken) =>
        db.MessageTranslations.AsNoTracking().Where(t => t.MessageId == messageId && t.TargetLanguage == language && t.SourceSha256 == sourceHash)
            .Select(t => t.TranslatedText).FirstOrDefaultAsync(cancellationToken);

    public async Task SaveAsync(Guid conversationId, Guid messageId, string language, string sourceHash, string source, string translated, CancellationToken cancellationToken)
    {
        var translation = new StoredMessageTranslation
        {
            Id = Guid.CreateVersion7(),
            MessageId = messageId,
            ConversationId = conversationId,
            TargetLanguage = language,
            SourceSha256 = sourceHash,
            TranslatedText = translated,
            CreatedAtUtc = time.GetUtcNow(),
        };
        db.MessageTranslations.Add(translation);
        await db.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false); // False: the same was saved first, or the message is gone.
        db.Entry(translation).State = EntityState.Detached;

        // While the provider worked, the message may have been edited or deleted, which removes only what was saved by then.
        if (!await db.ConversationEvents.AnyAsync(e => e.Id == messageId && e.Body == source, CancellationToken.None).ConfigureAwait(false))
        {
            await db.MessageTranslations.Where(t => t.MessageId == messageId && t.SourceSha256 == sourceHash).ExecuteDeleteAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }
}

internal sealed class AiSettingConfiguration : IEntityTypeConfiguration<AiSetting>
{
    public void Configure(EntityTypeBuilder<AiSetting> builder)
    {
        builder.ToTable("ai_settings");
        builder.HasKey(s => new { s.OrganizationId, s.Capability });
        builder.Property(s => s.Capability).HasConversion<string>().HasMaxLength(32);
        builder.Property(s => s.Source).HasConversion<string>().HasMaxLength(16);
        builder.Property(s => s.Provider).HasMaxLength(32);
        builder.Property(s => s.Endpoint).HasMaxLength(AiSetting.EndpointMaxLength + 1); // An added slash.
        builder.Property(s => s.Model).HasMaxLength(AiSetting.ModelMaxLength);
        builder.Property(s => s.ErrorCode).HasMaxLength(64);
        builder.HasOne<Organization>().WithMany().HasForeignKey(s => s.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AiUsageConfiguration : IEntityTypeConfiguration<AiUsage>
{
    public void Configure(EntityTypeBuilder<AiUsage> builder)
    {
        builder.ToTable("ai_usage");
        builder.HasKey(u => new { u.OrganizationId, u.Capability, u.Month });
        builder.Property(u => u.Capability).HasConversion<string>().HasMaxLength(32);
        builder.HasOne<Organization>().WithMany().HasForeignKey(u => u.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}
