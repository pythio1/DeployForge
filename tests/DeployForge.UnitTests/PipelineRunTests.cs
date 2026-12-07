using DeployForge.Domain.Entities;
using DeployForge.Domain.Enums;

namespace DeployForge.UnitTests;

public sealed class PipelineRunTests
{
    [Fact]
    public void Constructor_ShouldCreateQueuedRun()
    {
        var pipelineId = Guid.NewGuid();

        var run = new PipelineRun(pipelineId);

        Assert.NotEqual(Guid.Empty, run.Id);
        Assert.Equal(pipelineId, run.PipelineId);
        Assert.Equal(PipelineRunStatus.Queued, run.Status);
        Assert.Null(run.StartedAt);
        Assert.Null(run.FinishedAt);
    }

    [Fact]
    public void Constructor_WhenPipelineIdIsEmpty_ShouldThrow()
    {
        Assert.Throws<ArgumentException>(
            () => new PipelineRun(Guid.Empty));
    }

    [Fact]
    public void Start_ShouldChangeStatusToRunning()
    {
        var run = new PipelineRun(Guid.NewGuid());

        run.Start();

        Assert.Equal(PipelineRunStatus.Running, run.Status);
        Assert.NotNull(run.StartedAt);
    }

    [Fact]
    public void Start_WhenAlreadyRunning_ShouldThrow()
    {
        var run = new PipelineRun(Guid.NewGuid());
        run.Start();

        Assert.Throws<InvalidOperationException>(
            () => run.Start());
    }

    [Fact]
    public void Succeed_ShouldCompleteRunSuccessfully()
    {
        var run = new PipelineRun(Guid.NewGuid());
        run.Start();

        run.Succeed();

        Assert.Equal(PipelineRunStatus.Succeeded, run.Status);
        Assert.NotNull(run.FinishedAt);
    }

    [Fact]
    public void Fail_ShouldCompleteRunWithFailure()
    {
        var run = new PipelineRun(Guid.NewGuid());
        run.Start();

        run.Fail();

        Assert.Equal(PipelineRunStatus.Failed, run.Status);
        Assert.NotNull(run.FinishedAt);
    }

    [Fact]
    public void Cancel_WhenQueued_ShouldCancelRun()
    {
        var run = new PipelineRun(Guid.NewGuid());

        run.Cancel();

        Assert.Equal(PipelineRunStatus.Cancelled, run.Status);
        Assert.NotNull(run.FinishedAt);
    }

    [Fact]
    public void Cancel_WhenRunning_ShouldCancelRun()
    {
        var run = new PipelineRun(Guid.NewGuid());
        run.Start();

        run.Cancel();

        Assert.Equal(PipelineRunStatus.Cancelled, run.Status);
        Assert.NotNull(run.FinishedAt);
    }

    [Fact]
    public void Succeed_WhenNotRunning_ShouldThrow()
    {
        var run = new PipelineRun(Guid.NewGuid());

        Assert.Throws<InvalidOperationException>(
            () => run.Succeed());
    }

    [Fact]
    public void Cancel_WhenAlreadyCompleted_ShouldBeIdempotent()
    {
        var run = new PipelineRun(Guid.NewGuid());
        run.Start();
        run.Succeed();

        run.Cancel();

        Assert.Equal(PipelineRunStatus.Succeeded, run.Status);
    }

    [Fact]
    public void Lease_ShouldPreventConcurrentExecutionAndAllowExpiredTakeover()
    {
        var run = new PipelineRun(Guid.NewGuid());
        var firstLease = Guid.NewGuid();
        var secondLease = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        Assert.True(run.TryAcquireLease(
            firstLease,
            now,
            TimeSpan.FromSeconds(30)));
        Assert.False(run.TryAcquireLease(
            secondLease,
            now.AddSeconds(10),
            TimeSpan.FromSeconds(30)));
        Assert.True(run.TryAcquireLease(
            secondLease,
            now.AddSeconds(31),
            TimeSpan.FromSeconds(30)));

        Assert.Equal(secondLease, run.LeaseId);
        Assert.Equal(2, run.AttemptCount);
        Assert.Equal(now, run.StartedAt);
    }

    [Fact]
    public void RenewLease_ShouldRequireOwnerAndPositiveDuration()
    {
        var run = new PipelineRun(Guid.NewGuid());
        var lease = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        run.TryAcquireLease(lease, now, TimeSpan.FromSeconds(30));

        Assert.False(run.RenewLease(
            Guid.NewGuid(),
            now.AddSeconds(10),
            TimeSpan.FromSeconds(30)));
        Assert.True(run.RenewLease(
            lease,
            now.AddSeconds(10),
            TimeSpan.FromSeconds(30)));
        Assert.Throws<ArgumentOutOfRangeException>(() => run.RenewLease(
            lease,
            now,
            TimeSpan.Zero));
    }

    [Fact]
    public void RequestCancellation_WhenQueued_ShouldCancelRunAndSteps()
    {
        var pipeline = CreatePipelineWithSteps();
        var run = new PipelineRun(pipeline.Id, pipeline.Steps);

        run.RequestCancellation();

        Assert.Equal(PipelineRunStatus.Cancelled, run.Status);
        Assert.NotNull(run.CancellationRequestedAt);
        Assert.All(run.StepRuns, step =>
            Assert.Equal(PipelineStepRunStatus.Cancelled, step.Status));
        Assert.False(run.TryAcquireLease(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void StepRuns_ShouldTrackIndividualResults()
    {
        var pipeline = CreatePipelineWithSteps();
        var run = new PipelineRun(pipeline.Id, pipeline.Steps);
        var lease = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        run.TryAcquireLease(lease, now, TimeSpan.FromSeconds(30));
        var firstStep = pipeline.Steps.OrderBy(step => step.Order).First();

        run.MarkStepStarted(firstStep.Id, now.AddSeconds(1));
        run.MarkStepCompleted(firstStep.Id, 1, now.AddSeconds(2));
        run.Fail("Build failed.");

        Assert.Equal(PipelineRunStatus.Failed, run.Status);
        Assert.Equal("Build failed.", run.FailureMessage);
        Assert.Equal(
            PipelineStepRunStatus.Failed,
            run.StepRuns.Single(step =>
                step.PipelineStepId == firstStep.Id).Status);
        Assert.Equal(
            PipelineStepRunStatus.Cancelled,
            run.StepRuns.OrderBy(step => step.Order).Last().Status);
        Assert.Null(run.LeaseId);
    }

    private static Pipeline CreatePipelineWithSteps()
    {
        var pipeline = new Pipeline(Guid.NewGuid(), "CI");
        pipeline.AddStep(new PipelineStep("Build", 1, "dotnet build"));
        pipeline.AddStep(new PipelineStep("Test", 2, "dotnet test"));
        return pipeline;
    }
}
