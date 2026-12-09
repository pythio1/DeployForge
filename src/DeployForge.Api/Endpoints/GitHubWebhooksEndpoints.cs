using DeployForge.Application.Webhooks;

namespace DeployForge.Api.Endpoints;

public static class GitHubWebhooksEndpoints
{
    private const int MaximumPayloadBytes = 1024 * 1024;

    public static IEndpointRouteBuilder MapGitHubWebhooksEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/webhooks/github/{webhookId:guid}", async (
            Guid webhookId,
            HttpRequest request,
            HandleGitHubWebhook command,
            CancellationToken cancellationToken) =>
        {
            byte[] payload;

            try
            {
                payload = await ReadPayloadAsync(request, cancellationToken);
            }
            catch (PayloadTooLargeException)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            var result = await command.ExecuteAsync(
                webhookId,
                request.Headers["X-GitHub-Delivery"].ToString(),
                request.Headers["X-GitHub-Event"].ToString(),
                request.Headers["X-Hub-Signature-256"].ToString(),
                payload,
                cancellationToken);

            return ToHttpResult(result);
        })
        .AllowAnonymous()
        .WithTags("GitHub webhooks");

        return app;
    }

    private static IResult ToHttpResult(GitHubWebhookResult result)
    {
        return result.Outcome switch
        {
            GitHubWebhookOutcome.NotFound => Results.NotFound(),
            GitHubWebhookOutcome.Unauthorized => Results.Unauthorized(),
            GitHubWebhookOutcome.Invalid => Results.BadRequest(new
            {
                error = result.Message
            }),
            GitHubWebhookOutcome.Ping => Results.Ok(new
            {
                message = "pong"
            }),
            GitHubWebhookOutcome.Ignored => Results.Accepted(value: new
            {
                ignored = true,
                message = result.Message
            }),
            GitHubWebhookOutcome.Duplicate => Results.Ok(new
            {
                duplicate = true
            }),
            GitHubWebhookOutcome.Queued => Results.Accepted(
                $"/api/projects/{result.ProjectId}/pipelines/{result.PipelineId}/runs/{result.RunId}",
                new
                {
                    queued = true,
                    result.ProjectId,
                    result.PipelineId,
                    result.RunId
                }),
            _ => Results.StatusCode(StatusCodes.Status500InternalServerError)
        };
    }

    private static async Task<byte[]> ReadPayloadAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ContentLength > MaximumPayloadBytes)
            throw new PayloadTooLargeException();

        await using var memory = new MemoryStream();
        var buffer = new byte[81920];

        while (true)
        {
            var read = await request.Body.ReadAsync(
                buffer,
                cancellationToken);

            if (read == 0)
                break;

            if (memory.Length + read > MaximumPayloadBytes)
                throw new PayloadTooLargeException();

            await memory.WriteAsync(
                buffer.AsMemory(0, read),
                cancellationToken);
        }

        return memory.ToArray();
    }

    private sealed class PayloadTooLargeException : Exception
    {
    }
}
