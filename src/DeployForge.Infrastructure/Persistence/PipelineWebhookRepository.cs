using System.Text.Json;
using DeployForge.Application.PipelineRuns;
using DeployForge.Application.Webhooks;
using DeployForge.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DeployForge.Infrastructure.Persistence;

public sealed class PipelineWebhookRepository(AppDbContext dbContext)
    : IPipelineWebhookRepository
{
    public Task<PipelineWebhook?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        return dbContext.PipelineWebhooks
            .AsNoTracking()
            .FirstOrDefaultAsync(
                webhook => webhook.Id == id,
                cancellationToken);
    }

    public Task<PipelineWebhook?> GetByPipelineIdAsync(
        Guid pipelineId,
        bool forUpdate = false,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.PipelineWebhooks.AsQueryable();

        if (!forUpdate)
            query = query.AsNoTracking();

        return query.FirstOrDefaultAsync(
            webhook => webhook.PipelineId == pipelineId,
            cancellationToken);
    }

    public async Task AddAsync(
        PipelineWebhook webhook,
        CancellationToken cancellationToken = default)
    {
        await dbContext.PipelineWebhooks.AddAsync(webhook, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task SaveChangesAsync(
        CancellationToken cancellationToken = default)
    {
        return dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(
        PipelineWebhook webhook,
        CancellationToken cancellationToken = default)
    {
        dbContext.PipelineWebhooks.Remove(webhook);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> TryQueueRunAsync(
        WebhookDelivery delivery,
        PipelineRun pipelineRun,
        PipelineRunRequested message,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken);

        var inserted = await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "WebhookDeliveries"
                ("Id", "PipelineWebhookId", "DeliveryId", "EventName", "ReceivedAt")
            VALUES
                ({delivery.Id}, {delivery.PipelineWebhookId}, {delivery.DeliveryId},
                 {delivery.EventName}, {delivery.ReceivedAt})
            ON CONFLICT ("PipelineWebhookId", "DeliveryId") DO NOTHING
            """, cancellationToken);

        if (inserted == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        await dbContext.PipelineRuns.AddAsync(pipelineRun, cancellationToken);
        await dbContext.OutboxMessages.AddAsync(
            new OutboxMessage(
                nameof(PipelineRunRequested),
                JsonSerializer.Serialize(message)),
            cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
