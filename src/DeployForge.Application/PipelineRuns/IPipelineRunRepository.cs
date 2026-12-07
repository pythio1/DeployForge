
using DeployForge.Domain.Entities;

namespace DeployForge.Application.PipelineRuns;

public interface IPipelineRunRepository
{
    Task AddWithOutboxAsync(
        PipelineRun pipelineRun,
        PipelineRunRequested message,
        CancellationToken cancellationToken = default);

    Task<PipelineRun?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<PipelineRun?> GetByIdForUpdateAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<PipelineRun?> TryAcquireLeaseAsync(
        Guid runId,
        Guid leaseId,
        DateTimeOffset now,
        TimeSpan duration,
        CancellationToken cancellationToken = default);

    Task<bool> RenewLeaseAsync(
        Guid runId,
        Guid leaseId,
        DateTimeOffset now,
        TimeSpan duration,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PipelineRun>> GetByPipelineIdAsync(
        Guid pipelineId,
        CancellationToken cancellationToken = default);

    Task SaveChangesAsync(
        CancellationToken cancellationToken = default);

    Task<bool> IsCancellationRequestedAsync(
        Guid runId,
        CancellationToken cancellationToken = default);
}
