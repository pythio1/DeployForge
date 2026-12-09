using System.Security.Cryptography;
using System.Text;
using DeployForge.Application.PipelineRuns;
using DeployForge.Application.Pipelines;
using DeployForge.Application.Webhooks;
using DeployForge.Domain.Entities;

namespace DeployForge.UnitTests;

public sealed class PipelineWebhookTests
{
    [Fact]
    public void SignatureVerifier_ShouldValidateExactPayloadBytes()
    {
        const string secret = "a-secure-webhook-secret";
        var payload = Encoding.UTF8.GetBytes("{\"ref\":\"refs/heads/main\"}");
        var hash = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret),
            payload);
        var signature = $"sha256={Convert.ToHexString(hash).ToLowerInvariant()}";

        Assert.True(GitHubWebhookSignatureVerifier.Verify(
            payload,
            signature,
            secret));
        Assert.False(GitHubWebhookSignatureVerifier.Verify(
            Encoding.UTF8.GetBytes("{\"ref\":\"refs/heads/dev\"}"),
            signature,
            secret));
        Assert.False(GitHubWebhookSignatureVerifier.Verify(
            payload,
            "sha256=invalid",
            secret));
    }

    [Fact]
    public void PipelineWebhook_ShouldNormalizeProviderAndRotateSecret()
    {
        var webhook = new PipelineWebhook(
            Guid.NewGuid(),
            " GitHub ",
            "protected-secret-one");
        var createdAt = webhook.CreatedAt;

        webhook.RotateSecret("protected-secret-two");

        Assert.Equal("github", webhook.Provider);
        Assert.Equal("protected-secret-two", webhook.EncryptedSecret);
        Assert.True(webhook.UpdatedAt >= createdAt);
    }

    [Fact]
    public async Task SetWebhook_ShouldCreateAndThenRotateStableConfiguration()
    {
        var pipeline = new Pipeline(Guid.NewGuid(), "CI");
        var pipelines = new StubPipelineRepository(pipeline);
        var webhooks = new StubWebhookRepository();
        var command = new SetPipelineWebhook(
            pipelines,
            webhooks,
            new StubSecretProtector());

        var created = await command.ExecuteAsync(
            pipeline.ProjectId,
            pipeline.Id,
            "first-webhook-secret");
        var rotated = await command.ExecuteAsync(
            pipeline.ProjectId,
            pipeline.Id,
            "second-webhook-secret");

        Assert.True(created.Created);
        Assert.False(rotated.Created);
        Assert.Equal(created.Webhook.Id, rotated.Webhook.Id);
        Assert.Equal(
            "protected:second-webhook-secret",
            rotated.Webhook.EncryptedSecret);
    }

    [Theory]
    [InlineData("")]
    [InlineData("too-short")]
    public async Task SetWebhook_ShouldRejectWeakSecret(string secret)
    {
        var pipeline = new Pipeline(Guid.NewGuid(), "CI");
        var command = new SetPipelineWebhook(
            new StubPipelineRepository(pipeline),
            new StubWebhookRepository(),
            new StubSecretProtector());

        await Assert.ThrowsAsync<ArgumentException>(() => command.ExecuteAsync(
            pipeline.ProjectId,
            pipeline.Id,
            secret));
    }

    private sealed class StubSecretProtector : IWebhookSecretProtector
    {
        public string Protect(string secret) => $"protected:{secret}";

        public string Unprotect(string protectedSecret) =>
            protectedSecret["protected:".Length..];
    }

    private sealed class StubPipelineRepository(Pipeline pipeline)
        : IPipelineRepository
    {
        public Task AddAsync(
            Pipeline value,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<Pipeline?> GetByIdAsync(
            Guid id,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<Pipeline?>(id == pipeline.Id ? pipeline : null);

        public Task<IReadOnlyList<Pipeline>> GetByProjectIdAsync(
            Guid projectId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Pipeline>>([pipeline]);

        public Task DeleteAsync(
            Pipeline value,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class StubWebhookRepository : IPipelineWebhookRepository
    {
        private PipelineWebhook? _webhook;

        public Task<PipelineWebhook?> GetByIdAsync(
            Guid id,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _webhook?.Id == id ? _webhook : null);

        public Task<PipelineWebhook?> GetByPipelineIdAsync(
            Guid pipelineId,
            bool forUpdate = false,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _webhook?.PipelineId == pipelineId ? _webhook : null);

        public Task AddAsync(
            PipelineWebhook webhook,
            CancellationToken cancellationToken = default)
        {
            _webhook = webhook;
            return Task.CompletedTask;
        }

        public Task SaveChangesAsync(
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task DeleteAsync(
            PipelineWebhook webhook,
            CancellationToken cancellationToken = default)
        {
            _webhook = null;
            return Task.CompletedTask;
        }

        public Task<bool> TryQueueRunAsync(
            WebhookDelivery delivery,
            PipelineRun pipelineRun,
            PipelineRunRequested message,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
