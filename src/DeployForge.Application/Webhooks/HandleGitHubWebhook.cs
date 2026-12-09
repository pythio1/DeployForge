using System.Text.Json;
using DeployForge.Application.PipelineRuns;
using DeployForge.Application.Pipelines;
using DeployForge.Application.Projects;
using DeployForge.Domain.Entities;

namespace DeployForge.Application.Webhooks;

public sealed class HandleGitHubWebhook(
    IPipelineWebhookRepository webhookRepository,
    IWebhookSecretProtector secretProtector,
    IPipelineRepository pipelineRepository,
    IProjectRepository projectRepository)
{
    public async Task<GitHubWebhookResult> ExecuteAsync(
        Guid webhookId,
        string deliveryId,
        string eventName,
        string signature,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(deliveryId) || deliveryId.Length > 200 ||
            string.IsNullOrWhiteSpace(eventName) || eventName.Length > 100)
        {
            return GitHubWebhookResult.Invalid("Required GitHub headers are invalid.");
        }

        var webhook = await webhookRepository.GetByIdAsync(
            webhookId,
            cancellationToken);

        if (webhook is null)
            return GitHubWebhookResult.NotFound();

        var secret = secretProtector.Unprotect(webhook.EncryptedSecret);

        if (!GitHubWebhookSignatureVerifier.Verify(
                payload.Span,
                signature,
                secret))
        {
            return GitHubWebhookResult.Unauthorized();
        }

        var normalizedEvent = eventName.Trim().ToLowerInvariant();

        if (normalizedEvent == "ping")
            return GitHubWebhookResult.Ping();

        if (normalizedEvent != "push")
            return GitHubWebhookResult.Ignored(normalizedEvent);

        string? repositoryUrl;

        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("repository", out var repository) ||
                repository.ValueKind != JsonValueKind.Object ||
                !repository.TryGetProperty("clone_url", out var cloneUrl) ||
                cloneUrl.ValueKind != JsonValueKind.String)
            {
                return GitHubWebhookResult.Invalid(
                    "Webhook payload does not contain repository.clone_url.");
            }

            repositoryUrl = cloneUrl.GetString();
        }
        catch (JsonException)
        {
            return GitHubWebhookResult.Invalid("Webhook payload is not valid JSON.");
        }

        var pipeline = await pipelineRepository.GetByIdAsync(
            webhook.PipelineId,
            cancellationToken);

        if (pipeline is null)
            return GitHubWebhookResult.Invalid("Configured pipeline was not found.");

        var project = await projectRepository.GetByIdAsync(
            pipeline.ProjectId,
            cancellationToken);

        if (project is null ||
            !RepositoryUrlsMatch(project.RepositoryUrl, repositoryUrl))
        {
            return GitHubWebhookResult.Invalid(
                "Webhook repository does not match the configured project.");
        }

        var run = new PipelineRun(pipeline.Id, pipeline.Steps);
        var message = new PipelineRunRequested(
            run.Id,
            pipeline.Id,
            DateTimeOffset.UtcNow);
        var delivery = new WebhookDelivery(
            webhook.Id,
            deliveryId,
            normalizedEvent);
        var queued = await webhookRepository.TryQueueRunAsync(
            delivery,
            run,
            message,
            cancellationToken);

        return queued
            ? GitHubWebhookResult.Queued(
                project.Id,
                pipeline.Id,
                run.Id)
            : GitHubWebhookResult.Duplicate();
    }

    internal static bool RepositoryUrlsMatch(string expected, string? actual)
    {
        return TryCanonicalizeRepositoryUrl(expected, out var expectedUrl) &&
               TryCanonicalizeRepositoryUrl(actual, out var actualUrl) &&
               string.Equals(
                   expectedUrl,
                   actualUrl,
                   StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryCanonicalizeRepositoryUrl(
        string? value,
        out string canonical)
    {
        canonical = string.Empty;

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            return false;
        }

        var path = uri.AbsolutePath.TrimEnd('/');

        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            path = path[..^4];

        canonical = uri.GetLeftPart(UriPartial.Authority).TrimEnd('/') + path;
        return true;
    }
}

public enum GitHubWebhookOutcome
{
    NotFound,
    Unauthorized,
    Invalid,
    Ping,
    Ignored,
    Duplicate,
    Queued
}

public sealed record GitHubWebhookResult(
    GitHubWebhookOutcome Outcome,
    string? Message = null,
    Guid? ProjectId = null,
    Guid? PipelineId = null,
    Guid? RunId = null)
{
    public static GitHubWebhookResult NotFound() =>
        new(GitHubWebhookOutcome.NotFound);

    public static GitHubWebhookResult Unauthorized() =>
        new(GitHubWebhookOutcome.Unauthorized);

    public static GitHubWebhookResult Invalid(string message) =>
        new(GitHubWebhookOutcome.Invalid, message);

    public static GitHubWebhookResult Ping() =>
        new(GitHubWebhookOutcome.Ping);

    public static GitHubWebhookResult Ignored(string eventName) =>
        new(GitHubWebhookOutcome.Ignored, $"Event '{eventName}' is ignored.");

    public static GitHubWebhookResult Duplicate() =>
        new(GitHubWebhookOutcome.Duplicate);

    public static GitHubWebhookResult Queued(
        Guid projectId,
        Guid pipelineId,
        Guid runId) =>
        new(
            GitHubWebhookOutcome.Queued,
            ProjectId: projectId,
            PipelineId: pipelineId,
            RunId: runId);
}
