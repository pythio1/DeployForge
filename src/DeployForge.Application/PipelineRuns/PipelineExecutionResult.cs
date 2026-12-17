namespace DeployForge.Application.PipelineRuns;

public sealed record PipelineExecutionResult(
    IReadOnlyList<PipelineStepExecutionResult> Steps);

public sealed record PipelineStepExecutionResult(
    Guid PipelineStepId,
    int ExitCode,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt);
