using DeployForge.Domain.Enums;

namespace DeployForge.Domain.Entities;

public sealed class PipelineStepRun
{
    public Guid Id { get; private set; }

    public Guid PipelineRunId { get; private set; }

    public Guid PipelineStepId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public int Order { get; private set; }

    public PipelineStepRunStatus Status { get; private set; }

    public int? ExitCode { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? FinishedAt { get; private set; }

    private PipelineStepRun() { }

    internal PipelineStepRun(Guid pipelineRunId, PipelineStep step)
    {
        Id = Guid.NewGuid();
        PipelineRunId = pipelineRunId;
        PipelineStepId = step.Id;
        Name = step.Name;
        Order = step.Order;
        Status = PipelineStepRunStatus.Queued;
    }

    public void Start(DateTimeOffset now)
    {
        if (Status != PipelineStepRunStatus.Queued)
            return;

        Status = PipelineStepRunStatus.Running;
        StartedAt = now;
    }

    public void Complete(int exitCode, DateTimeOffset now)
    {
        if (Status == PipelineStepRunStatus.Queued)
            Start(now);

        if (Status != PipelineStepRunStatus.Running)
            return;

        ExitCode = exitCode;
        Status = exitCode == 0
            ? PipelineStepRunStatus.Succeeded
            : PipelineStepRunStatus.Failed;
        FinishedAt = now;
    }

    public void Cancel(DateTimeOffset now)
    {
        if (Status is PipelineStepRunStatus.Succeeded or
            PipelineStepRunStatus.Failed or
            PipelineStepRunStatus.Cancelled)
        {
            return;
        }

        Status = PipelineStepRunStatus.Cancelled;
        FinishedAt = now;
    }
}
