using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DeployForge.IntegrationTests;

public sealed class PipelineWebhooksApiTests(
    CustomWebApplicationFactory factory)
    : IClassFixture<CustomWebApplicationFactory>
{
    private const string WebhookSecret = "integration-webhook-secret";

    [Fact]
    public async Task Configuration_ShouldExposeMetadataButNeverSecret()
    {
        using var client = factory.CreateAuthenticatedClient();
        var projectId = await CreateProjectAsync(client);
        var pipelineId = await CreatePipelineAsync(client, projectId);

        var createResponse = await client.PutAsJsonAsync(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/webhook",
            new { Secret = WebhookSecret });
        var getResponse = await client.GetAsync(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/webhook");

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        var content = await getResponse.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(content);
        var root = json.RootElement;
        Assert.Equal("github", root.GetProperty("provider").GetString());
        Assert.Equal(
            $"/api/webhooks/github/{root.GetProperty("id").GetGuid()}",
            root.GetProperty("callbackPath").GetString());
        Assert.DoesNotContain(WebhookSecret, content);
        Assert.DoesNotContain("encryptedSecret", content);
    }

    [Fact]
    public async Task SignedPush_ShouldQueueExactlyOneRunForDuplicateDelivery()
    {
        using var owner = factory.CreateAuthenticatedClient();
        using var sender = factory.CreateClient();
        var projectId = await CreateProjectAsync(owner);
        var pipelineId = await CreatePipelineAsync(owner, projectId);
        var callbackPath = await ConfigureWebhookAsync(
            owner,
            projectId,
            pipelineId);
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            repository = new
            {
                clone_url = "https://github.com/example/webhook-test.git"
            }
        });

        var first = await SendWebhookAsync(
            sender,
            callbackPath,
            "delivery-1",
            "push",
            payload,
            WebhookSecret);
        var duplicate = await SendWebhookAsync(
            sender,
            callbackPath,
            "delivery-1",
            "push",
            payload,
            WebhookSecret);
        var runs = await owner.GetFromJsonAsync<List<RunResponse>>(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/runs");

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        Assert.Contains(
            "\"duplicate\":true",
            await duplicate.Content.ReadAsStringAsync());
        Assert.NotNull(runs);
        Assert.Single(runs);
        Assert.Equal("Queued", runs[0].Status);
    }

    [Fact]
    public async Task InvalidSignatureOrRepository_ShouldNotQueueRun()
    {
        using var owner = factory.CreateAuthenticatedClient();
        using var sender = factory.CreateClient();
        var projectId = await CreateProjectAsync(owner);
        var pipelineId = await CreatePipelineAsync(owner, projectId);
        var callbackPath = await ConfigureWebhookAsync(
            owner,
            projectId,
            pipelineId);
        var matchingPayload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            repository = new
            {
                clone_url = "https://github.com/example/webhook-test"
            }
        });
        var wrongRepositoryPayload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            repository = new
            {
                clone_url = "https://github.com/example/another-repository"
            }
        });

        var invalidSignature = await SendWebhookAsync(
            sender,
            callbackPath,
            "delivery-invalid-signature",
            "push",
            matchingPayload,
            "wrong-webhook-secret");
        var wrongRepository = await SendWebhookAsync(
            sender,
            callbackPath,
            "delivery-wrong-repository",
            "push",
            wrongRepositoryPayload,
            WebhookSecret);
        var runs = await owner.GetFromJsonAsync<List<RunResponse>>(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/runs");

        Assert.Equal(HttpStatusCode.Unauthorized, invalidSignature.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, wrongRepository.StatusCode);
        Assert.NotNull(runs);
        Assert.Empty(runs);
    }

    [Fact]
    public async Task PingAndIgnoredEvents_ShouldBeAcknowledgedWithoutRun()
    {
        using var owner = factory.CreateAuthenticatedClient();
        using var sender = factory.CreateClient();
        var projectId = await CreateProjectAsync(owner);
        var pipelineId = await CreatePipelineAsync(owner, projectId);
        var callbackPath = await ConfigureWebhookAsync(
            owner,
            projectId,
            pipelineId);
        var payload = "{}"u8.ToArray();

        var ping = await SendWebhookAsync(
            sender,
            callbackPath,
            "delivery-ping",
            "ping",
            payload,
            WebhookSecret);
        var ignored = await SendWebhookAsync(
            sender,
            callbackPath,
            "delivery-pull-request",
            "pull_request",
            payload,
            WebhookSecret);
        var runs = await owner.GetFromJsonAsync<List<RunResponse>>(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/runs");

        Assert.Equal(HttpStatusCode.OK, ping.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, ignored.StatusCode);
        Assert.NotNull(runs);
        Assert.Empty(runs);
    }

    [Fact]
    public async Task MalformedPushPayload_ShouldReturnBadRequestWithoutRun()
    {
        using var owner = factory.CreateAuthenticatedClient();
        using var sender = factory.CreateClient();
        var projectId = await CreateProjectAsync(owner);
        var pipelineId = await CreatePipelineAsync(owner, projectId);
        var callbackPath = await ConfigureWebhookAsync(
            owner,
            projectId,
            pipelineId);

        var malformed = await SendWebhookAsync(
            sender,
            callbackPath,
            "delivery-malformed",
            "push",
            "{not-json"u8.ToArray(),
            WebhookSecret);
        var missingRepository = await SendWebhookAsync(
            sender,
            callbackPath,
            "delivery-missing-repository",
            "push",
            "{}"u8.ToArray(),
            WebhookSecret);
        var runs = await owner.GetFromJsonAsync<List<RunResponse>>(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/runs");

        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missingRepository.StatusCode);
        Assert.NotNull(runs);
        Assert.Empty(runs);
    }

    private static async Task<Guid> CreateProjectAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(
            "/api/projects",
            new
            {
                Name = $"Webhook Project {Guid.NewGuid():N}",
                RepositoryUrl = "https://github.com/example/webhook-test"
            });
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreatePipelineAsync(
        HttpClient client,
        Guid projectId)
    {
        var response = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/pipelines",
            new
            {
                Name = $"Webhook Pipeline {Guid.NewGuid():N}",
                Steps = new[]
                {
                    new
                    {
                        Name = "Build",
                        Order = 1,
                        Command = "dotnet build"
                    }
                }
            });
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<string> ConfigureWebhookAsync(
        HttpClient client,
        Guid projectId,
        Guid pipelineId)
    {
        var response = await client.PutAsJsonAsync(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/webhook",
            new { Secret = WebhookSecret });
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("callbackPath").GetString()!;
    }

    private static Task<HttpResponseMessage> SendWebhookAsync(
        HttpClient client,
        string callbackPath,
        string deliveryId,
        string eventName,
        byte[] payload,
        string secret)
    {
        var signature = Convert.ToHexString(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret),
            payload)).ToLowerInvariant();
        var request = new HttpRequestMessage(HttpMethod.Post, callbackPath)
        {
            Content = new ByteArrayContent(payload)
        };
        request.Content.Headers.ContentType = new("application/json");
        request.Headers.Add("X-GitHub-Delivery", deliveryId);
        request.Headers.Add("X-GitHub-Event", eventName);
        request.Headers.Add("X-Hub-Signature-256", $"sha256={signature}");
        return client.SendAsync(request);
    }

    private sealed record RunResponse(Guid Id, string Status);
}
