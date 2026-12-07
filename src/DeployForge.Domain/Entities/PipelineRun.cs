using DeployForge.Domain.Enums;

namespace DeployForge.Domain.Entities;

public sealed class PipelineRun
{
    public Guid Id { get; private set; }

    public Guid PipelineId { get; private set; }

    public PipelineRunStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? FinishedAt { get; private set; }

    public DateTimeOffset? CancellationRequestedAt { get; private set; }

    public string? FailureMessage { get; private set; }

    public Guid? LeaseId { get; private set; }

    public DateTimeOffset? LeaseExpiresAt { get; private set; }

    public DateTimeOffset? HeartbeatAt { get; private set; }

    public int AttemptCount { get; private set; }

    private readonly List<PipelineStepRun> _stepRuns = [];

    public IReadOnlyCollection<PipelineStepRun> StepRuns =>
        _stepRuns.AsReadOnly();

    private PipelineRun() { }

    public PipelineRun(
        Guid pipelineId,
        IEnumerable<PipelineStep>? steps = null)
    {
        if (pipelineId == Guid.Empty)
        {
            throw new ArgumentException(
                "Pipeline ID is required.",
                nameof(pipelineId));
        }

        Id = Guid.NewGuid();
        PipelineId = pipelineId;
        Status = PipelineRunStatus.Queued;
        CreatedAt = DateTimeOffset.UtcNow;

        if (steps is not null)
        {
            _stepRuns.AddRange(
                steps.OrderBy(step => step.Order)
                    .Select(step => new PipelineStepRun(Id, step)));
        }
    }

    public bool TryAcquireLease(
        Guid leaseId,
        DateTimeOffset now,
        TimeSpan duration)
    {
        if (leaseId == Guid.Empty)
            throw new ArgumentException("Lease ID is required.", nameof(leaseId));

        if (duration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration));

        if (IsTerminal || CancellationRequestedAt is not null)
            return false;

        if (Status == PipelineRunStatus.Running &&
            LeaseExpiresAt is not null &&
            LeaseExpiresAt > now)
        {
            return false;
        }

        Status = PipelineRunStatus.Running;
        StartedAt ??= now;
        LeaseId = leaseId;
        HeartbeatAt = now;
        LeaseExpiresAt = now.Add(duration);
        AttemptCount++;
        return true;
    }

    public bool RenewLease(
        Guid leaseId,
        DateTimeOffset now,
        TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration));

        if (Status != PipelineRunStatus.Running || LeaseId != leaseId)
            return false;

        HeartbeatAt = now;
        LeaseExpiresAt = now.Add(duration);
        return true;
    }

    public void Start()
    {
        if (Status != PipelineRunStatus.Queued)
        {
            throw new InvalidOperationException(
                "Only queued pipeline runs can be started.");
        }

        Status = PipelineRunStatus.Running;
        StartedAt = DateTimeOffset.UtcNow;
    }

    public void MarkStepStarted(Guid pipelineStepId, DateTimeOffset now)
    {
        _stepRuns.FirstOrDefault(step => step.PipelineStepId == pipelineStepId)
            ?.Start(now);
    }

    public void MarkStepCompleted(
        Guid pipelineStepId,
        int exitCode,
        DateTimeOffset now)
    {
        _stepRuns.FirstOrDefault(step => step.PipelineStepId == pipelineStepId)
            ?.Complete(exitCode, now);
    }

    public void RequestCancellation(DateTimeOffset? requestedAt = null)
    {
        if (IsTerminal)
            return;

        var now = requestedAt ?? DateTimeOffset.UtcNow;
        CancellationRequestedAt ??= now;

        if (Status == PipelineRunStatus.Queued)
            Cancel(now);
    }

    public void Succeed()
    {
        var now = DateTimeOffset.UtcNow;

        foreach (var step in _stepRuns)
        {
            if (step.Status == PipelineStepRunStatus.Queued)
                step.Start(now);

            if (step.Status == PipelineStepRunStatus.Running)
                step.Complete(0, now);
        }

        Complete(PipelineRunStatus.Succeeded, now);
    }

    public void Fail(string? message = null)
    {
        var now = DateTimeOffset.UtcNow;
        FailureMessage = string.IsNullOrWhiteSpace(message)
            ? null
            : message.Trim();

        var activeStep = _stepRuns.FirstOrDefault(
            step => step.Status == PipelineStepRunStatus.Running);
        activeStep?.Complete(-1, now);

        foreach (var step in _stepRuns.Where(
                     step => step.Status == PipelineStepRunStatus.Queued))
        {
            step.Cancel(now);
        }

        if (Status == PipelineRunStatus.Queued)
            Status = PipelineRunStatus.Running;

        Complete(PipelineRunStatus.Failed, now);
    }

    public void Cancel()
    {
        Cancel(DateTimeOffset.UtcNow);
    }

    public bool IsTerminal => Status is PipelineRunStatus.Succeeded or
        PipelineRunStatus.Failed or PipelineRunStatus.Cancelled;

    private void Cancel(DateTimeOffset now)
    {
        if (IsTerminal)
            return;

        foreach (var step in _stepRuns)
            step.Cancel(now);

        Status = PipelineRunStatus.Cancelled;
        FinishedAt = now;
        ClearLease();
    }

    private void Complete(PipelineRunStatus status, DateTimeOffset now)
    {
        if (Status != PipelineRunStatus.Running)
        {
            throw new InvalidOperationException(
                "Only running pipeline runs can be completed.");
        }

        Status = status;
        FinishedAt = now;
        ClearLease();
    }

    private void ClearLease()
    {
        LeaseId = null;
        LeaseExpiresAt = null;
        HeartbeatAt = null;
    }
}
