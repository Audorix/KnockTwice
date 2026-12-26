using Audorix.KnockTwice.Application.Ai;
using Audorix.KnockTwice.Domain.Ai;
using Audorix.KnockTwice.Domain.Organizations;
using Audorix.KnockTwice.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.KnockTwice.Infrastructure.Persistence;

/// <summary>The queue for AI providers (Phase 91), in the database like the other background work, so it needs nothing else and survives a restart.</summary>
internal sealed class EfAiJobStore(ChatXDbContext db) : IAiJobStore
{
    public async Task AddAsync(AiJob job, byte[] audio, CancellationToken cancellationToken)
    {
        db.AiJobs.Add(job);
        db.AiJobAudio.Add(AiJobAudio.Of(job.Id, audio));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        db.ChangeTracker.Clear();
    }

    public Task<AiJob?> FindLatestAsync(Guid organizationId, Guid userId, AiJobKind kind, CancellationToken cancellationToken) =>
        Of(organizationId, userId, kind).AsNoTracking().OrderByDescending(j => j.RequestedTicks).FirstOrDefaultAsync(cancellationToken);

    public Task<byte[]?> ReadAudioAsync(Guid jobId, CancellationToken cancellationToken) =>
        db.AiJobAudio.AsNoTracking().Where(a => a.JobId == jobId).Select(a => a.Content).FirstOrDefaultAsync(cancellationToken);

    public async Task<AiJob?> ClaimAsync(long nowTicks, long leaseUntilTicks, Guid leaseToken, CancellationToken cancellationToken)
    {
        var due = db.AiJobs.Where(j => (j.State == AiJobState.Waiting || j.State == AiJobState.Running) && j.AvailableTicks <= nowTicks);
        var id = await due.Where(j => !db.AiJobs.Any(o => o.OrganizationId == j.OrganizationId && o.State == AiJobState.Running && o.AvailableTicks > nowTicks))
            .OrderBy(j => j.AvailableTicks).Select(j => (Guid?)j.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (id is null || await due.Where(j => j.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(j => j.State, AiJobState.Running)
                .SetProperty(j => j.LeaseToken, leaseToken)
                .SetProperty(j => j.AvailableTicks, leaseUntilTicks)
                .SetProperty(j => j.Attempts, j => j.Attempts + 1), cancellationToken).ConfigureAwait(false) == 0)
        {
            return null;
        }

        return await db.AiJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> RenewAsync(Guid jobId, Guid leaseToken, long leaseUntilTicks, CancellationToken cancellationToken) =>
        await Held(jobId, leaseToken).ExecuteUpdateAsync(s => s.SetProperty(j => j.AvailableTicks, leaseUntilTicks), cancellationToken).ConfigureAwait(false) == 1;

    public async Task<bool> FinishAsync(Guid jobId, Guid leaseToken, AiJobState state, string? result, string? errorCode, long nowTicks, CancellationToken cancellationToken)
    {
        if (await Held(jobId, leaseToken).ExecuteUpdateAsync(s => s
                .SetProperty(j => j.State, state)
                .SetProperty(j => j.LeaseToken, (Guid?)null)
                .SetProperty(j => j.Result, result)
                .SetProperty(j => j.ErrorCode, errorCode)
                .SetProperty(j => j.FinishedTicks, nowTicks), cancellationToken).ConfigureAwait(false) == 0)
        {
            return false;
        }

        await EraseAudioAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public Task RetryLaterAsync(Guid jobId, Guid leaseToken, string errorCode, long atTicks, CancellationToken cancellationToken) =>
        Held(jobId, leaseToken).ExecuteUpdateAsync(s => s
            .SetProperty(j => j.State, AiJobState.Waiting)
            .SetProperty(j => j.LeaseToken, (Guid?)null)
            .SetProperty(j => j.ErrorCode, errorCode)
            .SetProperty(j => j.AvailableTicks, atTicks), cancellationToken);

    public async Task<bool> CancelAsync(Guid jobId, long nowTicks, CancellationToken cancellationToken) =>
        await StopAsync(db.AiJobs.Where(j => j.Id == jobId), null, nowTicks, cancellationToken).ConfigureAwait(false) == 1;

    public Task<int> CancelAllAsync(Guid organizationId, AiCapability capability, string errorCode, long nowTicks, CancellationToken cancellationToken) =>
        StopAsync(db.AiJobs.Where(j => j.OrganizationId == organizationId && j.Capability == capability), errorCode, nowTicks, cancellationToken);

    public async Task<bool> RestartAsync(Guid jobId, long nowTicks, CancellationToken cancellationToken) =>
        await db.AiJobs.Where(j => j.Id == jobId && j.State == AiJobState.Failed).ExecuteUpdateAsync(s => s
            .SetProperty(j => j.State, AiJobState.Waiting)
            .SetProperty(j => j.Attempts, 0)
            .SetProperty(j => j.ErrorCode, (string?)null)
            .SetProperty(j => j.FinishedTicks, 0L)
            .SetProperty(j => j.AvailableTicks, nowTicks), cancellationToken).ConfigureAwait(false) == 1;

    public Task RemoveAsync(Guid organizationId, Guid userId, AiJobKind kind, CancellationToken cancellationToken) =>
        Of(organizationId, userId, kind).ExecuteDeleteAsync(cancellationToken);

    public Task<int> PurgeAsync(long finishedUntilTicks, CancellationToken cancellationToken) =>
        db.AiJobs.Where(j => j.FinishedTicks > 0 && j.FinishedTicks <= finishedUntilTicks).ExecuteDeleteAsync(cancellationToken);

    /// <summary>Without its lease a running job is given up by its worker within seconds, and what still arrives is not saved.</summary>
    private async Task<int> StopAsync(IQueryable<AiJob> jobs, string? errorCode, long nowTicks, CancellationToken cancellationToken)
    {
        var stopped = await jobs.Where(j => j.State == AiJobState.Waiting || j.State == AiJobState.Running).ExecuteUpdateAsync(s => s
            .SetProperty(j => j.State, AiJobState.Cancelled)
            .SetProperty(j => j.LeaseToken, (Guid?)null)
            .SetProperty(j => j.ErrorCode, errorCode)
            .SetProperty(j => j.FinishedTicks, nowTicks), cancellationToken).ConfigureAwait(false);
        await EraseAudioAsync(cancellationToken).ConfigureAwait(false);
        return stopped;
    }

    /// <summary>Of every job that no longer needs it, so that nothing stays after a crash in between.</summary>
    private Task<int> EraseAudioAsync(CancellationToken cancellationToken) =>
        db.AiJobAudio.Where(a => db.AiJobs.Any(j => j.Id == a.JobId && (j.State == AiJobState.Done || j.State == AiJobState.Cancelled))).ExecuteDeleteAsync(cancellationToken);

    private IQueryable<AiJob> Of(Guid organizationId, Guid userId, AiJobKind kind) =>
        db.AiJobs.Where(j => j.OrganizationId == organizationId && j.UserId == userId && j.Kind == kind);

    private IQueryable<AiJob> Held(Guid jobId, Guid leaseToken) =>
        db.AiJobs.Where(j => j.Id == jobId && j.LeaseToken == leaseToken && j.State == AiJobState.Running);
}

internal sealed class AiJobConfiguration : IEntityTypeConfiguration<AiJob>
{
    public void Configure(EntityTypeBuilder<AiJob> builder)
    {
        builder.ToTable("ai_jobs");
        builder.Property(j => j.Id).ValueGeneratedNever();
        builder.Property(j => j.Capability).HasConversion<string>().HasMaxLength(32);
        builder.Property(j => j.Kind).HasConversion<string>().HasMaxLength(32);
        builder.Property(j => j.State).HasConversion<string>().HasMaxLength(16);
        builder.Property(j => j.ContentType).HasMaxLength(100);
        builder.Property(j => j.ErrorCode).HasMaxLength(64);
        builder.Ignore(j => j.IsUnfinished);
        builder.HasIndex(j => new { j.State, j.AvailableTicks });
        builder.HasIndex(j => new { j.OrganizationId, j.UserId, j.RequestedTicks });
        builder.HasIndex(j => j.FinishedTicks);
        builder.HasOne<Organization>().WithMany().HasForeignKey(j => j.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(j => j.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AiJobAudioConfiguration : IEntityTypeConfiguration<AiJobAudio>
{
    public void Configure(EntityTypeBuilder<AiJobAudio> builder)
    {
        builder.ToTable("ai_job_audio");
        builder.HasKey(a => a.JobId);
        builder.Property(a => a.JobId).ValueGeneratedNever();
        builder.HasOne<AiJob>().WithOne().HasForeignKey<AiJobAudio>(a => a.JobId).OnDelete(DeleteBehavior.Cascade);
    }
}
