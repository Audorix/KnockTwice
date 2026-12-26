using Audorix.KnockTwice.Application.Recovery;
using Audorix.KnockTwice.Domain.Authorization;
using Audorix.KnockTwice.Domain.Recovery;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.KnockTwice.Infrastructure.Persistence;

/// <summary>Backup and restore reports (Phase 87).</summary>
internal sealed class EfRecoveryStore(ChatXDbContext db) : IRecoveryStore
{
    public void Add(RecoveryReport report) => db.RecoveryReports.Add(report);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);

    public Task DeleteBeforeAsync(RecoveryReportKind kind, long ticks, CancellationToken cancellationToken) =>
        db.RecoveryReports.Where(r => r.Kind == kind && r.ReportedAtTicks < ticks).ExecuteDeleteAsync(cancellationToken);

    public Task<RecoveryReport?> FindLastAsync(RecoveryReportKind kind, bool succeededOnly, CancellationToken cancellationToken) =>
        db.RecoveryReports.AsNoTracking().Where(r => r.Kind == kind && (!succeededOnly || r.Succeeded)).OrderByDescending(r => r.ReportedAtTicks).FirstOrDefaultAsync(cancellationToken);

    public Task<RecoveryReport?> FindFirstAsync(RecoveryReportKind kind, CancellationToken cancellationToken) =>
        db.RecoveryReports.AsNoTracking().Where(r => r.Kind == kind).OrderBy(r => r.ReportedAtTicks).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<RecoveryReport>> ListAsync(int take, CancellationToken cancellationToken) =>
        await db.RecoveryReports.AsNoTracking().OrderByDescending(r => r.ReportedAtTicks).ThenBy(r => r.Kind).Take(take).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<bool> ClaimWarningAsync(Guid reportId, long nowTicks, CancellationToken cancellationToken) =>
        await db.RecoveryReports.Where(r => r.Id == reportId && r.WarnedAtTicks == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.WarnedAtTicks, nowTicks), cancellationToken).ConfigureAwait(false) == 1;

    public Task ReleaseWarningAsync(Guid reportId, CancellationToken cancellationToken) =>
        db.RecoveryReports.Where(r => r.Id == reportId).ExecuteUpdateAsync(s => s.SetProperty(r => r.WarnedAtTicks, (long?)null), cancellationToken);

    public async Task<IReadOnlyList<AdministratorAddress>> ListAdministratorsAsync(CancellationToken cancellationToken) =>
        await (from ur in db.UserRoles
               join r in db.Roles on ur.RoleId equals r.Id
               join u in db.Users on ur.UserId equals u.Id
               join p in db.UserProfiles on u.Id equals p.UserId
               where r.Name == Roles.InstallationAdministrator && u.DisabledAtUtc == null && u.EmailConfirmed && u.Email != null
               select new AdministratorAddress(u.Email!, p.DisplayName, p.UiLanguage)).ToListAsync(cancellationToken).ConfigureAwait(false);
}

internal sealed class RecoveryReportConfiguration : IEntityTypeConfiguration<RecoveryReport>
{
    public void Configure(EntityTypeBuilder<RecoveryReport> builder)
    {
        builder.ToTable("recovery_reports");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Kind).HasConversion<string>().HasMaxLength(32);
        builder.Property(r => r.Note).HasMaxLength(RecoveryReport.NoteMaxLength);
        builder.HasIndex(r => new { r.Kind, r.ReportedAtTicks });
    }
}
