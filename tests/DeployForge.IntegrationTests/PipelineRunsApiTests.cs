using System.Buffers.Binary;
using System.IO.Pipelines;
using System.Text;
using DeployForge.Infrastructure.Execution;
using Docker.DotNet;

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
    public async Task Logs_ShouldRoundTripLargeExternalMessages()
    {
        var projectId = await CreateProjectAsync();
        var pipelineId = await CreatePipelineAsync(projectId);
        var runId = await CreateRunAsync(projectId, pipelineId);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal("e", await db.Database.SqlQueryRaw<string>("""
            SELECT attstorage::text AS "Value" FROM pg_attribute
            WHERE attrelid = '"PipelineRunLogs"'::regclass AND attname = 'Message'
            """).SingleAsync());
        var payload = new string('я', 60_000);
        await scope.ServiceProvider.GetRequiredService<IPipelineRunLogRepository>()
            .AppendAsync(runId, PipelineLogStream.StandardOutput, payload);
        var saved = await _client.GetFromJsonAsync<JsonElement[]>(
            $"/api/projects/{projectId}/pipelines/{pipelineId}/runs/{runId}/logs");
        Assert.Equal(payload, Assert.Single(saved!).GetProperty("message").GetString());
    }

    [Fact]
    public async Task Logs_ShouldStreamBeforeExitAndResumeAfterDisconnect()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        var projectId = await CreateProjectAsync();
        var pipelineId = await CreatePipelineAsync(projectId);
        var runId = await CreateRunAsync(projectId, pipelineId);
        var runsUrl = $"/api/projects/{projectId}/pipelines/{pipelineId}/runs";
        var url = $"{runsUrl}/{runId}/logs";

        await using var scope = _factory.Services.CreateAsyncScope();
        var runs = scope.ServiceProvider.GetRequiredService<IPipelineRunRepository>();
        var logs = scope.ServiceProvider.GetRequiredService<IPipelineRunLogRepository>();
        var run = await runs.TryAcquireLeaseAsync(
            runId, Guid.NewGuid(), DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1), token);
        Assert.NotNull(run);

        var pipe = new Pipe();
        using var source = new MultiplexedStream(pipe.Reader.AsStream(), true);
        var reading = DockerLogReader.ReadAsync(source,
            (stream, line, ct) => logs.AppendAsync(runId, stream, line, ct), token);

        async Task WriteFrame(byte stream, byte[] payload)
        {
            var frame = new byte[8 + payload.Length];
            frame[0] = stream;
            BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(4), payload.Length);
            payload.CopyTo(frame, 8);
            await pipe.Writer.WriteAsync(frame, token);
        }

        var response = _client.GetAsync($"{url}/stream", HttpCompletionOption.ResponseHeadersRead, token);
        var marker = $"\u001eDEPLOYFORGE_STEP_START:{Guid.NewGuid()}";
        await WriteFrame(1, Encoding.UTF8.GetBytes(marker + "\n"));
        var bytes = Encoding.UTF8.GetBytes("готово\r\n");
        await WriteFrame(1, bytes[..1]);
        await WriteFrame(2, "warning\n"u8.ToArray());
        await WriteFrame(1, bytes[1..]);

        using (var live = await response)
        using (var reader = new StreamReader(await live.Content.ReadAsStreamAsync(token)))
        {
            foreach (var expected in new[] { "warning", "готово" })
            {
                Assert.StartsWith("id: ", await reader.ReadLineAsync(token));
                Assert.Equal("event: log", await reader.ReadLineAsync(token));
                var data = await reader.ReadLineAsync(token);
                using var json = JsonDocument.Parse(data!["data: ".Length..]);
                Assert.Equal(expected, json.RootElement.GetProperty("Message").GetString());
                Assert.Equal("", await reader.ReadLineAsync(token));
            }
            Assert.False(reading.IsCompleted);
        }

        await WriteFrame(2, "tail"u8.ToArray());
        await pipe.Writer.CompleteAsync();
        Assert.Equal(marker, (await reading.WaitAsync(token)).TrimEnd());
        run.Succeed();
        await logs.AppendAsync(runId, PipelineLogStream.System, "finished", token);

        var resumed = await _client.GetStringAsync($"{url}/stream?afterSequence=2", token);
        Assert.Contains("id: 3\n", resumed);
        Assert.Contains("tail", resumed);
        Assert.Contains("finished", resumed);
        Assert.Equal(2, resumed.Split("event: log").Length - 1);
        Assert.DoesNotContain("warning", resumed);
        var saved = await _client.GetFromJsonAsync<JsonElement[]>(url, token);
        Assert.Equal(new[] { "warning", "готово", "tail", "finished" },
            saved!.Select(row => row.GetProperty("message").GetString()));
        Assert.Equal(new[] { "StandardError", "StandardOutput", "StandardError", "System" },
            saved!.Select(row => row.GetProperty("stream").GetString()));
        var history = await _client.GetFromJsonAsync<JsonElement[]>(runsUrl, token);
        Assert.Equal("Succeeded", Assert.Single(history!).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Logs_ShouldHideHistoryAndStreamFromOtherUsers()
    {
        var projectId = await CreateProjectAsync();
        var pipelineId = await CreatePipelineAsync(projectId);
        var runId = await CreateRunAsync(projectId, pipelineId);
        var url = $"/api/projects/{projectId}/pipelines/{pipelineId}/runs/{runId}/logs";
        using var other = _factory.CreateAuthenticatedClient();
        using var anonymous = _factory.CreateClient();
        foreach (var path in new[] { url, $"{url}/stream" })
        {
            using var denied = await other.GetAsync(path, HttpCompletionOption.ResponseHeadersRead);
            using var unauthenticated = await anonymous.GetAsync(path, HttpCompletionOption.ResponseHeadersRead);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        }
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
