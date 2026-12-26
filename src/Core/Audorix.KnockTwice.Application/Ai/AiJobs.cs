using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Organizations;
using Audorix.KnockTwice.Domain.Ai;
using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.Application.Ai;

/// <summary>Jobs for AI providers (Phase 91). Every step of a worker is one conditional update with its lease token.</summary>
public interface IAiJobStore
{
    Task AddAsync(AiJob job, byte[] audio, CancellationToken cancellationToken);

    /// <summary>The person's newest job of a kind in the organization.</summary>
    Task<AiJob?> FindLatestAsync(Guid organizationId, Guid userId, AiJobKind kind, CancellationToken cancellationToken);

    Task<byte[]?> ReadAudioAsync(Guid jobId, CancellationToken cancellationToken);

    /// <summary>The next job that is due. An organization has one running at a time, so that nobody blocks the others.</summary>
    Task<AiJob?> ClaimAsync(long nowTicks, long leaseUntilTicks, Guid leaseToken, CancellationToken cancellationToken);

    /// <summary>False when the job was cancelled, removed, or taken over.</summary>
    Task<bool> RenewAsync(Guid jobId, Guid leaseToken, long leaseUntilTicks, CancellationToken cancellationToken);

    /// <summary>Done, failed for good, or stopped. Only a failed job keeps its recording, for another try.</summary>
    Task<bool> FinishAsync(Guid jobId, Guid leaseToken, AiJobState state, string? result, string? errorCode, long nowTicks, CancellationToken cancellationToken);

    Task RetryLaterAsync(Guid jobId, Guid leaseToken, string errorCode, long atTicks, CancellationToken cancellationToken);

    /// <summary>False when it has finished already.</summary>
    Task<bool> CancelAsync(Guid jobId, long nowTicks, CancellationToken cancellationToken);

    /// <summary>Stops every waiting and running job of a capability that was switched off.</summary>
    Task<int> CancelAllAsync(Guid organizationId, AiCapability capability, string errorCode, long nowTicks, CancellationToken cancellationToken);

    /// <summary>A failed job starts again. False when it has not failed.</summary>
    Task<bool> RestartAsync(Guid jobId, long nowTicks, CancellationToken cancellationToken);

    /// <summary>With recording and result.</summary>
    Task RemoveAsync(Guid organizationId, Guid userId, AiJobKind kind, CancellationToken cancellationToken);

    Task<int> PurgeAsync(long finishedUntilTicks, CancellationToken cancellationToken);
}

/// <summary>Speech-to-text jobs: an owner's try-out in the settings, and running what waits (Phase 91, ADR-055).</summary>
public sealed class AiJobService(IAiJobStore store, AiService ai, OrganizationService organizations, TimeProvider time)
{
    public const long MaxTrialBytes = 5 * 1024 * 1024;
    public const int MaxTrialSeconds = 60;
    public const int MaxAttempts = 3;

    /// <summary>Recordings of failed jobs and results are erased after this time.</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromHours(24);

    private const AiJobKind Trial = AiJobKind.SpeechTrial;

    // ---- Trying it (owners, each their own) ---

    public async Task<AiJob?> FindTrialAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        return await store.FindLatestAsync(organizationId, userId, Trial, cancellationToken).ConfigureAwait(false);
    }

    public async Task<AiJob> StartTrialAsync(Guid userId, Guid organizationId, string? declaredType, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        await RequireAvailableAsync(organizationId, cancellationToken).ConfigureAwait(false);

        var type = (declaredType ?? string.Empty).Split(';')[0].Trim().ToLowerInvariant() switch
        {
            "audio/webm" => "weba",
            "audio/ogg" => "ogg",
            "audio/mp4" => "m4a",
            "audio/wav" => "wav",
            _ => throw new RequestValidationException("file", "ai_audio_invalid"),
        };
        using var buffer = new MemoryStream();
        var part = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(part, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxTrialBytes)
            {
                throw new PayloadTooLargeException("ai_audio_too_long");
            }

            buffer.Write(part, 0, read);
        }

        var known = FileTypes.Known[type];
        try
        {
            FileTypes.RequireSignature(known, buffer);
        }
        catch (RequestValidationException)
        {
            throw new RequestValidationException("file", "ai_audio_invalid");
        }

        var audio = buffer.ToArray();
        if (AudioLength.Measure(audio, known.ContentType) > MaxTrialSeconds + 5)
        {
            throw new RequestValidationException("file", "ai_audio_too_long");
        }

        if (await store.FindLatestAsync(organizationId, userId, Trial, cancellationToken).ConfigureAwait(false) is { IsUnfinished: true })
        {
            throw new ConflictException("ai_job_running");
        }

        await store.RemoveAsync(organizationId, userId, Trial, cancellationToken).ConfigureAwait(false);
        var job = AiJob.SpeechTrial(Guid.CreateVersion7(), organizationId, userId, known.ContentType, AudioLength.SecondsOf(audio, known.ContentType), time.GetUtcNow());
        await store.AddAsync(job, audio, cancellationToken).ConfigureAwait(false);
        return job;
    }

    public async Task<AiJob?> CancelTrialAsync(Guid userId, Guid organizationId, Guid jobId, CancellationToken cancellationToken)
    {
        await RequireTrialAsync(userId, organizationId, jobId, cancellationToken).ConfigureAwait(false);
        await store.CancelAsync(jobId, time.GetUtcNow().UtcTicks, cancellationToken).ConfigureAwait(false);
        return await FindTrialAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<AiJob?> RetryTrialAsync(Guid userId, Guid organizationId, Guid jobId, CancellationToken cancellationToken)
    {
        await RequireTrialAsync(userId, organizationId, jobId, cancellationToken).ConfigureAwait(false);
        await RequireAvailableAsync(organizationId, cancellationToken).ConfigureAwait(false);
        return await store.RestartAsync(jobId, time.GetUtcNow().UtcTicks, cancellationToken).ConfigureAwait(false)
            ? await FindTrialAsync(userId, organizationId, cancellationToken).ConfigureAwait(false)
            : throw new ConflictException("ai_job_not_failed");
    }

    public async Task RemoveTrialAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireOwnerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        await store.RemoveAsync(organizationId, userId, Trial, cancellationToken).ConfigureAwait(false);
    }

    // ---- Running (worker) ---

    /// <summary>One attempt at a claimed job. The state it ends in, or null when it is no longer this worker's.</summary>
    /// <param name="cancellationToken">Also cancelled when the job is.</param>
    /// <param name="stopping">Only when the server stops.</param>
    public async Task<AiJobState?> RunAsync(AiJob job, Guid leaseToken, CancellationToken cancellationToken, CancellationToken stopping)
    {
        ArgumentNullException.ThrowIfNull(job);
        string? text = null, error = null;
        if (job.Attempts > MaxAttempts)
        {
            error = job.ErrorCode ?? "ai_job_interrupted"; // The server stopped every time.
        }
        else if (await store.ReadAudioAsync(job.Id, cancellationToken).ConfigureAwait(false) is not { } audio)
        {
            error = "ai_audio_invalid";
        }
        else
        {
            try
            {
                text = await ai.TranscribeAsync(job.OrganizationId, new AiAudio(audio, job.ContentType, job.AudioSeconds), cancellationToken).ConfigureAwait(false);
            }
            catch (ApplicationRuleException ex)
            {
                error = ex.Code;
                if (error is "ai_provider_unavailable" or "ai_rate_limited" && job.Attempts < MaxAttempts)
                {
                    var wait = TimeSpan.FromSeconds(job.Attempts == 1 ? 15 : 60);
                    await store.RetryLaterAsync(job.Id, leaseToken, error, (time.GetUtcNow() + wait).UtcTicks, stopping).ConfigureAwait(false);
                    return AiJobState.Waiting;
                }
            }
        }

        // Switched off between the request and now: that is no failure.
        var state = text is not null ? AiJobState.Done : error == "ai_off" ? AiJobState.Cancelled : AiJobState.Failed;
        return await store.FinishAsync(job.Id, leaseToken, state, text, error, time.GetUtcNow().UtcTicks, stopping).ConfigureAwait(false) ? state : null;
    }

    public Task<int> PurgeAsync(CancellationToken cancellationToken) => store.PurgeAsync((time.GetUtcNow() - KeptFor).UtcTicks, cancellationToken);

    private async Task RequireOwnerAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var (_, membership) = await organizations.RequireMembershipAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        if (membership.Role != OrganizationRole.Owner)
        {
            throw new ForbiddenException();
        }
    }

    private async Task RequireAvailableAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        if ((await ai.FindAsync(organizationId, AiCapability.Speech, cancellationToken).ConfigureAwait(false)).Reason is { } reason)
        {
            throw new ConflictException(reason);
        }
    }

    private async Task RequireTrialAsync(Guid userId, Guid organizationId, Guid jobId, CancellationToken cancellationToken)
    {
        if ((await FindTrialAsync(userId, organizationId, cancellationToken).ConfigureAwait(false))?.Id != jobId)
        {
            throw new ResourceNotFoundException("ai_job_not_found");
        }
    }
}
