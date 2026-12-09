using DeployForge.Application.Pipelines;
using DeployForge.Domain.Entities;

namespace DeployForge.Application.Webhooks;

public sealed class GetPipelineWebhook(
    IPipelineRepository pipelineRepository,
    IPipelineWebhookRepository webhookRepository)
{
    public async Task<PipelineWebhook?> ExecuteAsync(
        Guid projectId,
        Guid pipelineId,
        CancellationToken cancellationToken = default)
    {
        var pipeline = await pipelineRepository.GetByIdAsync(
            pipelineId,
            cancellationToken);

        if (pipeline is null || pipeline.ProjectId != projectId)
            throw new KeyNotFoundException("Pipeline was not found.");

        return await webhookRepository.GetByPipelineIdAsync(
            pipelineId,
            cancellationToken: cancellationToken);
    }
}
