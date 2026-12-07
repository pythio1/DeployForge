using DeployForge.Application.PipelineRuns;
using DeployForge.Domain.Entities;
using DeployForge.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace DeployForge.Infrastructure.Persistence;

public sealed class PipelineRunRepository(AppDbContext dbContext)
    : IPipelineRunRepository
{
    public async Task AddWithOutboxAsync(
        PipelineRun pipelineRun,
        PipelineRunRequested message,
        CancellationToken cancellationToken = default)
    {
        await dbContext.PipelineRuns.AddAsync(
            pipelineRun,
            cancellationToken);

        await dbContext.OutboxMessages.AddAsync(
            new OutboxMessage(
                nameof(PipelineRunRequested),
                JsonSerializer.Serialize(message)),
            cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task<PipelineRun?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        return dbContext.PipelineRuns
            .Include(run => run.StepRuns.OrderBy(step => step.Order))
            .AsNoTracking()
            .FirstOrDefaultAsync(
                run => run.Id == id,
                cancellationToken);
    }

    public Task<PipelineRun?> GetByIdForUpdateAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        return dbContext.PipelineRuns
            .Include(run => run.StepRuns.OrderBy(step => step.Order))
            .FirstOrDefaultAsync(
                run => run.Id == id,
                cancellationToken);
    }

    public async Task<PipelineRun?> TryAcquireLeaseAsync(
        Guid runId,
        Guid leaseId,
        DateTimeOffset now,
        TimeSpan duration,
        CancellationToken cancellationToken = default)
    {
        if (leaseId == Guid.Empty)
            throw new ArgumentException("Lease ID is required.", nameof(leaseId));

        if (duration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration));

        var leaseExpiresAt = now.Add(duration);
        var updated = await dbContext.PipelineRuns
            .Where(run =>
                run.Id == runId &&
                run.CancellationRequestedAt == null &&
                run.Status != PipelineRunStatus.Succeeded &&
                run.Status != PipelineRunStatus.Failed &&
                run.Status != PipelineRunStatus.Cancelled &&
                (run.Status == PipelineRunStatus.Queued ||
                 run.LeaseExpiresAt == null ||
                 run.LeaseExpiresAt <= now))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(run => run.Status, PipelineRunStatus.Running)
                .SetProperty(
                    run => run.StartedAt,
                    run => run.StartedAt ?? now)
                .SetProperty(run => run.LeaseId, leaseId)
                .SetProperty(run => run.HeartbeatAt, now)
                .SetProperty(run => run.LeaseExpiresAt, leaseExpiresAt)
                .SetProperty(
                    run => run.AttemptCount,
                    run => run.AttemptCount + 1),
                cancellationToken);

        return updated == 1
            ? await GetByIdForUpdateAsync(runId, cancellationToken)
            : null;
    }

    public async Task<bool> RenewLeaseAsync(
        Guid runId,
        Guid leaseId,
        DateTimeOffset now,
        TimeSpan duration,
        CancellationToken cancellationToken = default)
    {
        if (duration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration));

        var updated = await dbContext.PipelineRuns
            .Where(run =>
                run.Id == runId &&
                run.Status == PipelineRunStatus.Running &&
                run.LeaseId == leaseId &&
                run.CancellationRequestedAt == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(run => run.HeartbeatAt, now)
                .SetProperty(run => run.LeaseExpiresAt, now.Add(duration)),
                cancellationToken);

        return updated == 1;
    }


    public async Task<IReadOnlyList<PipelineRun>> GetByPipelineIdAsync(
        Guid pipelineId,
        CancellationToken cancellationToken = default)
    {
        return await dbContext.PipelineRuns
            .Include(run => run.StepRuns.OrderBy(step => step.Order))
            .AsNoTracking()
            .Where(run => run.PipelineId == pipelineId)
            .OrderByDescending(run => run.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public Task SaveChangesAsync(
        CancellationToken cancellationToken = default)
    {
        return dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task<bool> IsCancellationRequestedAsync(
        Guid runId,
        CancellationToken cancellationToken = default)
    {
        return dbContext.PipelineRuns.AsNoTracking().AnyAsync(
            run => run.Id == runId &&
                   run.CancellationRequestedAt != null,
            cancellationToken);
    }
}
