using DeployForge.Domain.Enums;
using DeployForge.Domain.Entities;

namespace DeployForge.Application.PipelineRuns;

public interface IPipelineStepExecutor
{
    Task<PipelineExecutionResult> ExecuteAsync(
        string repositoryUrl,
        string? repositorySecret,
        IReadOnlyList<PipelineStep> steps,
        Func<PipelineLogStream, string, CancellationToken, Task> appendLog,
        CancellationToken cancellationToken = default);
}
