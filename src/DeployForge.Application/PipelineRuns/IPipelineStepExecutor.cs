using DeployForge.Domain.Entities;

namespace DeployForge.Application.PipelineRuns;

public interface IPipelineStepExecutor
{
    Task<PipelineExecutionResult> ExecuteAsync(
        string repositoryUrl,
        string? repositorySecret,
        IReadOnlyList<PipelineStep> steps,
        CancellationToken cancellationToken = default);
}
