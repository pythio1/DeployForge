using DeployForge.Application.PipelineRuns;
using DeployForge.Domain.Entities;

namespace DeployForge.Application.Webhooks;

public interface IPipelineWebhookRepository
{
    Task<PipelineWebhook?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<PipelineWebhook?> GetByPipelineIdAsync(
        Guid pipelineId,
        bool forUpdate = false,
        CancellationToken cancellationToken = default);

    Task AddAsync(
        PipelineWebhook webhook,
        CancellationToken cancellationToken = default);

    Task SaveChangesAsync(
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        PipelineWebhook webhook,
        CancellationToken cancellationToken = default);

    Task<bool> TryQueueRunAsync(
        WebhookDelivery delivery,
        PipelineRun pipelineRun,
        PipelineRunRequested message,
        CancellationToken cancellationToken = default);
}
