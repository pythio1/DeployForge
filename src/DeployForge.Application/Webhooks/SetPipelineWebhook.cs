using DeployForge.Application.Pipelines;
using DeployForge.Domain.Entities;

namespace DeployForge.Application.Webhooks;

public sealed class SetPipelineWebhook(
    IPipelineRepository pipelineRepository,
    IPipelineWebhookRepository webhookRepository,
    IWebhookSecretProtector secretProtector)
{
    public async Task<SetPipelineWebhookResult> ExecuteAsync(
        Guid projectId,
        Guid pipelineId,
        string secret,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(secret) || secret.Length < 16)
        {
            throw new ArgumentException(
                "Webhook secret must contain at least 16 characters.",
                nameof(secret));
        }

        var pipeline = await pipelineRepository.GetByIdAsync(
            pipelineId,
            cancellationToken);

        if (pipeline is null || pipeline.ProjectId != projectId)
            throw new KeyNotFoundException("Pipeline was not found.");

        var protectedSecret = secretProtector.Protect(secret);
        var webhook = await webhookRepository.GetByPipelineIdAsync(
            pipelineId,
            forUpdate: true,
            cancellationToken);

        if (webhook is null)
        {
            webhook = new PipelineWebhook(
                pipelineId,
                "github",
                protectedSecret);
            await webhookRepository.AddAsync(webhook, cancellationToken);
            return new SetPipelineWebhookResult(webhook, Created: true);
        }

        webhook.RotateSecret(protectedSecret);
        await webhookRepository.SaveChangesAsync(cancellationToken);
        return new SetPipelineWebhookResult(webhook, Created: false);
    }
}

public sealed record SetPipelineWebhookResult(
    PipelineWebhook Webhook,
    bool Created);
