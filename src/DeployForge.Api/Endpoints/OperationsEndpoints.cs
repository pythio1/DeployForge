using DeployForge.Domain.Enums;
using DeployForge.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;

namespace DeployForge.Api.Endpoints;

public static class OperationsEndpoints
{
    public static void MapOperations(this WebApplication app)
    {
        app.MapGet("/health/live", () => Results.Ok());
        app.MapGet("/health/ready", async (AppDbContext db, ConnectionFactory broker, CancellationToken ct) =>
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                if (await db.Database.CanConnectAsync(deadline.Token))
                {
                    await using var connection = await broker.CreateConnectionAsync(deadline.Token);
                    return Results.Ok();
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Never include broker credentials or connection details in a probe.
            }
            return Results.StatusCode(503);
        }).RequireRateLimiting("probe");

        app.MapGet("/api/admin/status", async (AppDbContext db, ConnectionFactory broker, CancellationToken ct) =>
        {
            var pending = await db.OutboxMessages.CountAsync(x => x.ProcessedAt == null, ct);
            var stale = await db.PipelineRuns.CountAsync(x =>
                x.Status == PipelineRunStatus.Running && x.LeaseExpiresAt < DateTimeOffset.UtcNow, ct);
            uint? deadLetters = null;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                await using var connection = await broker.CreateConnectionAsync(deadline.Token);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: deadline.Token);
                deadLetters = await channel.MessageCountAsync("pipeline-runs.v2.dead-letter", deadline.Token);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // A missing queue or unavailable broker is distinct from an empty queue.
            }
            return Results.Ok(new { pending, stale, deadLetters });
        }).RequireAuthorization("operator");
    }
}
