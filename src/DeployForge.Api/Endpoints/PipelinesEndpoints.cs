using DeployForge.Application.PipelineRuns;
using DeployForge.Application.Pipelines;
using DeployForge.Api.Security;
using System.Text.Json;

namespace DeployForge.Api.Endpoints;

public static class PipelinesEndpoints
{
    public static IEndpointRouteBuilder MapPipelinesEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/projects/{projectId:guid}")
            .RequireAuthorization()
            .AddEndpointFilter<ProjectOwnerFilter>();

        group.MapPost(
            "/pipelines",
            async (
                Guid projectId,
                CreatePipelineRequest request,
                CreatePipeline createPipeline,
                CancellationToken cancellationToken) =>
            {
                try
                {
                    var steps = request.Steps
                        .Select(step => new CreatePipelineStep(
                            step.Name,
                            step.Order,
                            step.Command))
                        .ToArray();

                    var pipeline = await createPipeline.ExecuteAsync(
                        projectId,
                        request.Name,
                        steps,
                        cancellationToken);

                    return Results.Created(
                        $"/api/projects/{projectId}/pipelines/{pipeline.Id}",
                        new
                        {
                            pipeline.Id,
                            pipeline.ProjectId,
                            pipeline.Name,
                            pipeline.CreatedAt,
                            Steps = pipeline.Steps
                                .Select(step => new
                                {
                                    step.Id,
                                    step.Name,
                                    step.Order,
                                    step.Command
                                })
                        });
                }
                catch (KeyNotFoundException exception)
                {
                    return Results.NotFound(new
                    {
                        error = exception.Message
                    });
                }
                catch (ArgumentException exception)
                {
                    return Results.ValidationProblem(
                        new Dictionary<string, string[]>
                        {
                            ["pipeline"] = [exception.Message]
                        });
                }
                catch (InvalidOperationException exception)
                {
                    return Results.ValidationProblem(
                        new Dictionary<string, string[]>
                        {
                            ["pipeline"] = [exception.Message]
                        });
                }
            })
            .WithName("CreatePipeline");
        group.MapGet(
            "/pipelines",
            async (
                Guid projectId,
                GetPipelinesByProject getPipelines,
                CancellationToken cancellationToken) =>
            {
                try
                {
                    var pipelines = await getPipelines.ExecuteAsync(
                        projectId,
                        cancellationToken);

                    return Results.Ok(pipelines.Select(pipeline => new
                    {
                        pipeline.Id,
                        pipeline.ProjectId,
                        pipeline.Name,
                        pipeline.CreatedAt,
                        Steps = pipeline.Steps.Select(step => new
                        {
                            step.Id,
                            step.Name,
                            step.Order,
                            step.Command
                        })
                    }));
                }
                catch (KeyNotFoundException exception)
                {
                    return Results.NotFound(new { error = exception.Message });
                }
            })
            .WithName("GetPipelinesByProject");
        group.MapGet(
            "/pipelines/{pipelineId:guid}",
            async (
                Guid projectId,
                Guid pipelineId,
                GetPipelineById getPipeline,
                CancellationToken cancellationToken) =>
            {
                var pipeline = await getPipeline.ExecuteAsync(
                    projectId,
                    pipelineId,
                    cancellationToken);

                if (pipeline is null)
                    return Results.NotFound();

                return Results.Ok(new
                {
                    pipeline.Id,
                    pipeline.ProjectId,
                    pipeline.Name,
                    pipeline.CreatedAt,
                    Steps = pipeline.Steps.Select(step => new
                    {
                        step.Id,
                        step.Name,
                        step.Order,
                        step.Command
                    })
                });
            })
            .WithName("GetPipelineById");
        group.MapDelete(
            "/pipelines/{pipelineId:guid}",
            async (
                Guid projectId,
                Guid pipelineId,
                DeletePipeline deletePipeline,
                CancellationToken cancellationToken) =>
            {
                var deleted = await deletePipeline.ExecuteAsync(
                    projectId,
                    pipelineId,
                    cancellationToken);

                return deleted
                    ? Results.NoContent()
                    : Results.NotFound();
            });
        group.MapPost(
            "/pipelines/{pipelineId:guid}/runs",
            async (
                Guid projectId,
                Guid pipelineId,
                CreatePipelineRun createPipelineRun,
                GetPipelineById getPipelineById,
                CancellationToken cancellationToken) =>
            {
                var pipeline = await getPipelineById.ExecuteAsync(
                    projectId,
                    pipelineId,
                    cancellationToken);

                if (pipeline is null)
                    return Results.NotFound();

                var pipelineRun = await createPipelineRun.ExecuteAsync(
                    pipelineId,
                    cancellationToken);

                return Results.Created(
                    $"/api/projects/{projectId}/pipelines/{pipelineId}/runs/{pipelineRun.Id}",
                    new
                    {
                        pipelineRun.Id,
                        pipelineRun.PipelineId,
                        Status = pipelineRun.Status.ToString(),
                        pipelineRun.CreatedAt,
                        pipelineRun.StartedAt,
                        pipelineRun.FinishedAt,
                        pipelineRun.CancellationRequestedAt,
                        pipelineRun.AttemptCount,
                        Steps = pipelineRun.StepRuns.Select(ToStepRunResponse)
                    });
            });
        group.MapGet(
            "/pipelines/{pipelineId:guid}/runs",
            async (
                Guid projectId,
                Guid pipelineId,
                GetPipelineRuns getPipelineRuns,
                GetPipelineById getPipelineById,
                CancellationToken cancellationToken) =>
            {
                var pipeline = await getPipelineById.ExecuteAsync(
                    projectId,
                    pipelineId,
                    cancellationToken);

                if (pipeline is null)
                    return Results.NotFound();

                var runs = await getPipelineRuns.ExecuteAsync(
                    pipelineId,
                    cancellationToken);

                return Results.Ok(runs.Select(run => new
                {
                    run.Id,
                    run.PipelineId,
                    Status = run.Status.ToString(),
                    run.CreatedAt,
                    run.StartedAt,
                    run.FinishedAt,
                    run.CancellationRequestedAt,
                    run.FailureMessage,
                    run.AttemptCount,
                    Steps = run.StepRuns.Select(ToStepRunResponse)
                }));
            });
        group.MapGet(
            "/pipelines/{pipelineId:guid}/runs/{runId:guid}",
            async (
                Guid projectId,
                Guid pipelineId,
                Guid runId,
                GetPipelineRunById getPipelineRunById,
                GetPipelineById getPipelineById,
                CancellationToken cancellationToken) =>
            {
                var pipeline = await getPipelineById.ExecuteAsync(
                    projectId,
                    pipelineId,
                    cancellationToken);

                if (pipeline is null)
                    return Results.NotFound();

                var run = await getPipelineRunById.ExecuteAsync(
                    pipelineId,
                    runId,
                    cancellationToken);

                if (run is null)
                    return Results.NotFound();

                return Results.Ok(new
                {
                    run.Id,
                    run.PipelineId,
                    Status = run.Status.ToString(),
                    run.CreatedAt,
                    run.StartedAt,
                    run.FinishedAt,
                    run.CancellationRequestedAt,
                    run.FailureMessage,
                    run.AttemptCount,
                    Steps = run.StepRuns.Select(ToStepRunResponse)
                });
            });

        group.MapPost(
            "/pipelines/{pipelineId:guid}/runs/{runId:guid}/cancel",
            async (
                Guid projectId,
                Guid pipelineId,
                Guid runId,
                CancelPipelineRun command,
                CancellationToken cancellationToken) =>
            {
                var run = await command.ExecuteAsync(
                    pipelineId,
                    runId,
                    cancellationToken);

                return run is null
                    ? Results.NotFound()
                    : Results.Accepted(
                        $"/api/projects/{projectId}/pipelines/{pipelineId}/runs/{runId}",
                        new
                        {
                            run.Id,
                            Status = run.Status.ToString(),
                            run.CancellationRequestedAt
                        });
            });

        group.MapGet(
            "/pipelines/{pipelineId:guid}/runs/{runId:guid}/logs",
            async (
                Guid pipelineId,
                Guid runId,
                long? afterSequence,
                GetPipelineRunById getRun,
                IPipelineRunLogRepository logs,
                CancellationToken cancellationToken) =>
            {
                var run = await getRun.ExecuteAsync(
                    pipelineId,
                    runId,
                    cancellationToken);

                if (run is null)
                    return Results.NotFound();

                var items = await logs.GetAfterAsync(
                    runId,
                    afterSequence ?? 0,
                    cancellationToken: cancellationToken);

                return Results.Ok(items.Select(log => new
                {
                    log.Sequence,
                    Stream = log.Stream.ToString(),
                    log.Message,
                    log.CreatedAt
                }));
            });

        group.MapGet(
            "/pipelines/{pipelineId:guid}/runs/{runId:guid}/logs/stream",
            async (
                Guid pipelineId,
                Guid runId,
                long? afterSequence,
                GetPipelineRunById getRun,
                IPipelineRunRepository runs,
                IPipelineRunLogRepository logs,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                if (await getRun.ExecuteAsync(
                        pipelineId,
                        runId,
                        cancellationToken) is null)
                {
                    httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }

                httpContext.Response.ContentType = "text/event-stream";
                httpContext.Response.Headers.CacheControl = "no-cache";
                const int batchSize = 500;
                var sequence = afterSequence ?? 0;

                while (!cancellationToken.IsCancellationRequested)
                {
                    // Observe completion before reading the final batch so a concurrent
                    // last append cannot be skipped between the two queries.
                    var run = await runs.GetByIdAsync(runId, cancellationToken);
                    var batch = await logs.GetAfterAsync(
                        runId,
                        sequence,
                        batchSize,
                        cancellationToken: cancellationToken);

                    foreach (var log in batch)
                    {
                        var data = JsonSerializer.Serialize(new
                        {
                            log.Sequence,
                            Stream = log.Stream.ToString(),
                            log.Message,
                            log.CreatedAt
                        });
                        await httpContext.Response.WriteAsync(
                            $"id: {log.Sequence}\nevent: log\ndata: {data}\n\n",
                            cancellationToken);
                        sequence = log.Sequence;
                    }

                    await httpContext.Response.Body.FlushAsync(cancellationToken);

                    if (run is null || (run.IsTerminal && batch.Count < batchSize))
                        break;

                    if (batch.Count < batchSize)
                        await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
                }
            });
        return app;
    }

    private static object ToStepRunResponse(
        Domain.Entities.PipelineStepRun step)
    {
        return new
        {
            step.Id,
            step.PipelineStepId,
            step.Name,
            step.Order,
            Status = step.Status.ToString(),
            step.ExitCode,
            step.StartedAt,
            step.FinishedAt
        };
    }
}

public sealed record CreatePipelineRequest(
    string Name,
    List<CreatePipelineStepRequest> Steps);

public sealed record CreatePipelineStepRequest(
    string Name,
    int Order,
    string Command);
