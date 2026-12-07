using System.Text.Json;
using DeployForge.Application.PipelineRuns;
using DeployForge.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DeployForge.Infrastructure.Messaging;

public sealed class OutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    ILogger<OutboxDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var handled = await DispatchNextAsync(stoppingToken);

                if (!handled)
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(
                    exception,
                    "Outbox dispatcher failed and will retry.");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task<bool> DispatchNextAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var queue = scope.ServiceProvider.GetRequiredService<IPipelineRunQueue>();
        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var message = await dbContext.OutboxMessages
            .FromSqlInterpolated($"""
                SELECT * FROM "OutboxMessages"
                WHERE "ProcessedAt" IS NULL
                  AND "NextAttemptAt" <= {now}
                ORDER BY "CreatedAt"
                FOR UPDATE SKIP LOCKED
                LIMIT 1
                """)
            .FirstOrDefaultAsync(cancellationToken);

        if (message is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        try
        {
            if (message.Type != nameof(PipelineRunRequested))
            {
                throw new InvalidOperationException(
                    $"Unsupported outbox message type '{message.Type}'.");
            }

            var payload = JsonSerializer.Deserialize<PipelineRunRequested>(
                message.Payload)
                ?? throw new InvalidOperationException(
                    "Outbox pipeline run payload is invalid.");

            await queue.PublishAsync(payload, cancellationToken);
            message.MarkProcessed();
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(
                exception,
                "Failed to dispatch outbox message {MessageId}.",
                message.Id);
            message.MarkFailed(exception);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
