using DeployForge.Domain.Entities;
using DeployForge.Domain.Enums;

namespace DeployForge.Application.PipelineRuns;

public interface IPipelineRunLogRepository
{
    Task AppendAsync(
        Guid runId,
        PipelineLogStream stream,
        string message,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PipelineRunLog>> GetAfterAsync(
        Guid runId,
        long afterSequence,
        int limit = 500,
        CancellationToken cancellationToken = default);
}
