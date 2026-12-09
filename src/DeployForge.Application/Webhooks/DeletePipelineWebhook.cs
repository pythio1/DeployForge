using DeployForge.Application.Pipelines;

namespace DeployForge.Application.Webhooks;

public sealed class DeletePipelineWebhook(
    IPipelineRepository pipelineRepository,
    IPipelineWebhookRepository webhookRepository)
{
    public async Task<bool> ExecuteAsync(
        Guid projectId,
        Guid pipelineId,
        CancellationToken cancellationToken = default)
    {
        var pipeline = await pipelineRepository.GetByIdAsync(
            pipelineId,
            cancellationToken);

        if (pipeline is null || pipeline.ProjectId != projectId)
            throw new KeyNotFoundException("Pipeline was not found.");

        var webhook = await webhookRepository.GetByPipelineIdAsync(
            pipelineId,
            forUpdate: true,
            cancellationToken);

        if (webhook is null)
            return false;

        await webhookRepository.DeleteAsync(webhook, cancellationToken);
        return true;
    }
}
