using DeployForge.Application.PipelineRuns;
using DeployForge.Domain.Entities;
using DeployForge.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace DeployForge.Infrastructure.Persistence;

public sealed class PipelineRunLogRepository(AppDbContext dbContext)
    : IPipelineRunLogRepository
{
    public async Task AppendAsync(
        Guid runId,
        PipelineLogStream stream,
        string message,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        var sequence = (await dbContext.PipelineRunLogs
            .Where(log => log.PipelineRunId == runId)
            .MaxAsync(log => (long?)log.Sequence, cancellationToken) ?? 0) + 1;

        var entry = dbContext.PipelineRunLogs.Add(
            new PipelineRunLog(runId, sequence, stream, message));
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            // Avoid retaining the whole log or retrying a cancelled insert on the next save.
            entry.State = EntityState.Detached;
        }
    }

    public async Task<IReadOnlyList<PipelineRunLog>> GetAfterAsync(
        Guid runId,
        long afterSequence,
        int limit = 500,
        CancellationToken cancellationToken = default)
    {
        return await dbContext.PipelineRunLogs
            .AsNoTracking()
            .Where(log => log.PipelineRunId == runId &&
                          log.Sequence > afterSequence)
            .OrderBy(log => log.Sequence)
            .Take(Math.Clamp(limit, 1, 1000))
            .ToListAsync(cancellationToken);
    }
}
