using DeployForge.Api.Security;
using DeployForge.Application.Webhooks;
using DeployForge.Domain.Entities;

namespace DeployForge.Api.Endpoints;

public static class PipelineWebhooksEndpoints
{
    public static IEndpointRouteBuilder MapPipelineWebhooksEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(
                "/api/projects/{projectId:guid}/pipelines/{pipelineId:guid}/webhook")
            .WithTags("Pipeline webhooks")
            .RequireAuthorization()
            .AddEndpointFilter<ProjectOwnerFilter>();

        group.MapPut("/", async (
            Guid projectId,
            Guid pipelineId,
            SetPipelineWebhookRequest request,
            SetPipelineWebhook command,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var result = await command.ExecuteAsync(
                    projectId,
                    pipelineId,
                    request.Secret,
                    cancellationToken);
                var response = ToResponse(result.Webhook);

                return result.Created
                    ? Results.Created(response.CallbackPath, response)
                    : Results.Ok(response);
            }
            catch (KeyNotFoundException exception)
            {
                return Results.NotFound(new { error = exception.Message });
            }
            catch (ArgumentException exception)
            {
                return Results.ValidationProblem(
                    new Dictionary<string, string[]>
                    {
                        ["webhook"] = [exception.Message]
                    });
            }
        });

        group.MapGet("/", async (
            Guid projectId,
            Guid pipelineId,
            GetPipelineWebhook query,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var webhook = await query.ExecuteAsync(
                    projectId,
                    pipelineId,
                    cancellationToken);

                return webhook is null
                    ? Results.NotFound()
                    : Results.Ok(ToResponse(webhook));
            }
            catch (KeyNotFoundException exception)
            {
                return Results.NotFound(new { error = exception.Message });
            }
        });

        group.MapDelete("/", async (
            Guid projectId,
            Guid pipelineId,
            DeletePipelineWebhook command,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var deleted = await command.ExecuteAsync(
                    projectId,
                    pipelineId,
                    cancellationToken);

                return deleted
                    ? Results.NoContent()
                    : Results.NotFound();
            }
            catch (KeyNotFoundException exception)
            {
                return Results.NotFound(new { error = exception.Message });
            }
        });

        return app;
    }

    private static PipelineWebhookResponse ToResponse(
        PipelineWebhook webhook)
    {
        return new PipelineWebhookResponse(
            webhook.Id,
            webhook.PipelineId,
            webhook.Provider,
            $"/api/webhooks/github/{webhook.Id}",
            webhook.CreatedAt,
            webhook.UpdatedAt);
    }

    public sealed record SetPipelineWebhookRequest(string Secret);

    public sealed record PipelineWebhookResponse(
        Guid Id,
        Guid PipelineId,
        string Provider,
        string CallbackPath,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt);
}
