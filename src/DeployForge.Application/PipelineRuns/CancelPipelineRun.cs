namespace DeployForge.Application.PipelineRuns;

public sealed class CancelPipelineRun(
    IPipelineRunRepository pipelineRunRepository)
{
    public async Task<Domain.Entities.PipelineRun?> ExecuteAsync(
        Guid pipelineId,
        Guid runId,
        CancellationToken cancellationToken = default)
    {
        var run = await pipelineRunRepository.GetByIdForUpdateAsync(
            runId,
            cancellationToken);

        if (run is null || run.PipelineId != pipelineId)
            return null;

        run.RequestCancellation();
        await pipelineRunRepository.SaveChangesAsync(cancellationToken);
        return run;
    }
}
