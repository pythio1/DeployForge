
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DeployForge.Application.PipelineRuns;
using DeployForge.Domain.Enums;
using DeployForge.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DeployForge.IntegrationTests;

public sealed class PipelineRunsApiTests
    : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;
    private readonly CustomWebApplicationFactory _factory;

    public PipelineRunsApiTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateAuthenticatedClient();
    }

    [Fact]
    public async Task Create_ShouldReturnCreatedRun()
    {
        var projectId = await CreateProjectAsync();
        var pipelineId = await CreatePipelineAsync(projectId);

        var response = await _client.PostAsync(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/runs",
            null);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var run = json.RootElement;

        Assert.Equal(
            pipelineId,
            run.GetProperty("pipelineId").GetGuid());

        Assert.Equal(
            "Queued",
            run.GetProperty("status").GetString());

        Assert.True(
            run.GetProperty("createdAt").GetDateTimeOffset() > DateTimeOffset.MinValue);

        Assert.Equal(
            JsonValueKind.Null,
            run.GetProperty("startedAt").ValueKind);

        Assert.Equal(
            JsonValueKind.Null,
            run.GetProperty("finishedAt").ValueKind);
    }

    [Fact]
    public async Task GetByPipeline_ShouldReturnRunHistory()
    {
        var projectId = await CreateProjectAsync();
        var pipelineId = await CreatePipelineAsync(projectId);

        await _client.PostAsync(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/runs",
            null);

        var response = await _client.GetAsync(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/runs");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var runs = json.RootElement.EnumerateArray().ToList();

        Assert.Single(runs);

        Assert.Equal(
            pipelineId,
            runs[0].GetProperty("pipelineId").GetGuid());

        Assert.Equal(
            "Queued",
            runs[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task GetById_ShouldReturnRun()
    {
        var projectId = await CreateProjectAsync();
        var pipelineId = await CreatePipelineAsync(projectId);

        var createResponse = await _client.PostAsync(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/runs",
            null);

        createResponse.EnsureSuccessStatusCode();

        using var createJson = JsonDocument.Parse(
            await createResponse.Content.ReadAsStringAsync());

        var runId = createJson.RootElement
            .GetProperty("id")
            .GetGuid();

        var response = await _client.GetAsync(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/runs/{runId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.Equal(
            runId,
            json.RootElement.GetProperty("id").GetGuid());

        Assert.Equal(
            pipelineId,
            json.RootElement.GetProperty("pipelineId").GetGuid());

        Assert.Equal(
            "Queued",
            json.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task GetById_WhenRunBelongsToAnotherPipeline_ShouldReturnNotFound()
    {
        var projectId = await CreateProjectAsync();

        var firstPipelineId = await CreatePipelineAsync(projectId);
        var secondPipelineId = await CreatePipelineAsync(projectId);

        var createResponse = await _client.PostAsync(
            $"/api/projects/{projectId}/pipelines/{firstPipelineId}/runs",
            null);

        createResponse.EnsureSuccessStatusCode();

        using var json = JsonDocument.Parse(
            await createResponse.Content.ReadAsStringAsync());

        var runId = json.RootElement.GetProperty("id").GetGuid();

        var response = await _client.GetAsync(
            $"/api/projects/{projectId}/pipelines/{secondPipelineId}/runs/{runId}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Create_ShouldPersistStepRunsAndTransactionalOutboxMessage()
    {
        var projectId = await CreateProjectAsync();
        var pipelineId = await CreatePipelineAsync(projectId);

        var response = await _client.PostAsync(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/runs",
            null);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
        var runId = json.RootElement.GetProperty("id").GetGuid();

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var run = await dbContext.PipelineRuns
            .Include(item => item.StepRuns)
            .SingleAsync(item => item.Id == runId);
        var hasOutboxMessage = await dbContext.OutboxMessages.AnyAsync(
            message => message.Payload.Contains(runId.ToString()));

        Assert.Equal(2, run.StepRuns.Count);
        Assert.All(run.StepRuns, step =>
            Assert.Equal(PipelineStepRunStatus.Queued, step.Status));
        Assert.True(hasOutboxMessage);
    }

    [Fact]
    public async Task Cancel_WhenRunIsQueued_ShouldPersistCancelledStatus()
    {
        var projectId = await CreateProjectAsync();
        var pipelineId = await CreatePipelineAsync(projectId);
        var runId = await CreateRunAsync(projectId, pipelineId);

        var response = await _client.PostAsync(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/runs/{runId}/cancel",
            null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/runs/{runId}",
            response.Headers.Location?.OriginalString);
        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
        Assert.Equal(
            "Cancelled",
            json.RootElement.GetProperty("status").GetString());
        Assert.NotEqual(
            JsonValueKind.Null,
            json.RootElement.GetProperty("cancellationRequestedAt").ValueKind);
    }

    [Fact]
    public async Task Logs_ShouldSupportIncrementalReadsAndServerSentEvents()
    {
        var projectId = await CreateProjectAsync();
        var pipelineId = await CreatePipelineAsync(projectId);
        var runId = await CreateRunAsync(projectId, pipelineId);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var logs = scope.ServiceProvider
                .GetRequiredService<IPipelineRunLogRepository>();
            await logs.AppendAsync(
                runId,
                PipelineLogStream.StandardOutput,
                "restore completed");
            await logs.AppendAsync(
                runId,
                PipelineLogStream.StandardError,
                "test warning");
        }
        (await _client.PostAsync(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/runs/{runId}/cancel",
            null)).EnsureSuccessStatusCode();

        var response = await _client.GetAsync(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/runs/{runId}/logs?afterSequence=1");
        var stream = await _client.GetAsync(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/runs/{runId}/logs/stream");

        response.EnsureSuccessStatusCode();
        stream.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
        var logsAfterFirst = json.RootElement.EnumerateArray().ToList();
        var eventStream = await stream.Content.ReadAsStringAsync();
        Assert.Single(logsAfterFirst);
        Assert.Equal(
            "test warning",
            logsAfterFirst[0].GetProperty("message").GetString());
        Assert.Equal("text/event-stream", stream.Content.Headers.ContentType?.MediaType);
        Assert.Contains("event: log", eventStream);
        Assert.Contains("restore completed", eventStream);
        Assert.Contains("test warning", eventStream);
    }

    [Fact]
    public async Task LeaseAcquisition_ShouldBeAtomicAndOwnerValidated()
    {
        var projectId = await CreateProjectAsync();
        var pipelineId = await CreatePipelineAsync(projectId);
        var runId = await CreateRunAsync(projectId, pipelineId);
        var firstLease = Guid.NewGuid();
        var secondLease = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        await using var firstScope = _factory.Services.CreateAsyncScope();
        await using var secondScope = _factory.Services.CreateAsyncScope();
        var firstRepository = firstScope.ServiceProvider
            .GetRequiredService<IPipelineRunRepository>();
        var secondRepository = secondScope.ServiceProvider
            .GetRequiredService<IPipelineRunRepository>();

        var acquired = await firstRepository.TryAcquireLeaseAsync(
            runId,
            firstLease,
            now,
            TimeSpan.FromSeconds(30));
        var rejected = await secondRepository.TryAcquireLeaseAsync(
            runId,
            secondLease,
            now,
            TimeSpan.FromSeconds(30));
        var wrongOwnerRenewed = await secondRepository.RenewLeaseAsync(
            runId,
            secondLease,
            now.AddSeconds(10),
            TimeSpan.FromSeconds(30));
        var ownerRenewed = await secondRepository.RenewLeaseAsync(
            runId,
            firstLease,
            now.AddSeconds(10),
            TimeSpan.FromSeconds(30));

        Assert.NotNull(acquired);
        Assert.Null(rejected);
        Assert.False(wrongOwnerRenewed);
        Assert.True(ownerRenewed);
        Assert.Equal(firstLease, acquired.LeaseId);
        Assert.Equal(1, acquired.AttemptCount);
    }

    private async Task<Guid> CreateProjectAsync()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/projects",
            new
            {
                Name = $"Test Project {Guid.NewGuid()}",
                RepositoryUrl = "https://github.com/example/test"
            });

        response.EnsureSuccessStatusCode();

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        return json.RootElement.GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreatePipelineAsync(Guid projectId)
    {
        var response = await _client.PostAsJsonAsync(
            $"/api/projects/{projectId}/pipelines",
            new
            {
                Name = $"Build Pipeline {Guid.NewGuid()}",
                Steps = new[]
                {
                    new
                    {
                        Name = "Build",
                        Order = 1,
                        Command = "dotnet build"
                    },
                    new
                    {
                        Name = "Test",
                        Order = 2,
                        Command = "dotnet test"
                    }
                }
            });

        response.EnsureSuccessStatusCode();

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        return json.RootElement.GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateRunAsync(Guid projectId, Guid pipelineId)
    {
        var response = await _client.PostAsync(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/runs",
            null);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }
}
