using System.Text.Json;
using DeployForge.Application.PipelineRuns;
using DeployForge.Application.Pipelines;
using DeployForge.Application.Projects;
using DeployForge.Application.RepositoryCredentials;
using DeployForge.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace DeployForge.Runner;

public sealed class Worker(
    ILogger<Worker> logger,
    ConnectionFactory connectionFactory,
    IServiceScopeFactory scopeFactory) : BackgroundService
{
    private const string QueueName = "pipeline-runs.v2";
    private const string DeadLetterQueueName = "pipeline-runs.v2.dead-letter";
    private const int MaxMessageAttempts = 3;
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var connection =
            await connectionFactory.CreateConnectionAsync(stoppingToken);
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(
                publisherConfirmationsEnabled: true,
                publisherConfirmationTrackingEnabled: true),
            stoppingToken);

        await channel.QueueDeclareAsync(
            queue: DeadLetterQueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-dead-letter-exchange"] = string.Empty,
                ["x-dead-letter-routing-key"] = DeadLetterQueueName
            },
            cancellationToken: stoppingToken);

        await channel.BasicQosAsync(
            prefetchSize: 0,
            prefetchCount: 1,
            global: false,
            cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, eventArgs) =>
        {
            var message = Deserialize(eventArgs.Body.Span);

            if (message is null)
            {
                await channel.BasicNackAsync(
                    eventArgs.DeliveryTag,
                    multiple: false,
                    requeue: false,
                    cancellationToken: CancellationToken.None);
                return;
            }

            try
            {
                var outcome = await ProcessAsync(message, stoppingToken);

                if (outcome == ProcessingOutcome.RetryActiveLease)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                    await RepublishAsync(channel, message, eventArgs.DeliveryTag);
                }
                else
                {
                    await channel.BasicAckAsync(
                        eventArgs.DeliveryTag,
                        multiple: false,
                        cancellationToken: CancellationToken.None);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // The channel closes without an ack and RabbitMQ redelivers the message.
            }
            catch (Exception exception)
            {
                logger.LogError(
                    exception,
                    "Failed to process pipeline run message {RunId} on attempt {Attempt}.",
                    message.RunId,
                    message.Attempt + 1);

                if (message.Attempt + 1 >= MaxMessageAttempts)
                {
                    await MarkExhaustedAsync(message.RunId, exception);
                    await channel.BasicNackAsync(
                        eventArgs.DeliveryTag,
                        multiple: false,
                        requeue: false,
                        cancellationToken: CancellationToken.None);
                }
                else
                {
                    await RepublishAsync(
                        channel,
                        message with { Attempt = message.Attempt + 1 },
                        eventArgs.DeliveryTag);
                }
            }
        };

        await channel.BasicConsumeAsync(
            queue: QueueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        logger.LogInformation(
            "Runner started. Listening to queue: {QueueName}",
            QueueName);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private PipelineRunRequested? Deserialize(ReadOnlySpan<byte> body)
    {
        try
        {
            return JsonSerializer.Deserialize<PipelineRunRequested>(body);
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "Invalid pipeline run message received.");
            return null;
        }
    }

    private async Task<ProcessingOutcome> ProcessAsync(
        PipelineRunRequested message,
        CancellationToken stoppingToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var repository = scope.ServiceProvider
            .GetRequiredService<IPipelineRunRepository>();
        var logs = scope.ServiceProvider
            .GetRequiredService<IPipelineRunLogRepository>();
        var existingRun = await repository.GetByIdAsync(
            message.RunId,
            stoppingToken);

        if (existingRun is null || existingRun.IsTerminal ||
            existingRun.CancellationRequestedAt is not null)
            return ProcessingOutcome.Completed;

        var leaseId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var pipelineRun = await repository.TryAcquireLeaseAsync(
            message.RunId,
            leaseId,
            now,
            LeaseDuration,
            stoppingToken);

        if (pipelineRun is null)
            return ProcessingOutcome.RetryActiveLease;

        await logs.AppendAsync(
            pipelineRun.Id,
            PipelineLogStream.System,
            $"Run acquired by worker with lease {leaseId} (attempt {pipelineRun.AttemptCount}).",
            stoppingToken);

        var pipelineRepository = scope.ServiceProvider
            .GetRequiredService<IPipelineRepository>();
        var pipeline = await pipelineRepository.GetByIdAsync(
            message.PipelineId,
            stoppingToken)
            ?? throw new InvalidOperationException(
                $"Pipeline {message.PipelineId} was not found.");

        var projectRepository = scope.ServiceProvider
            .GetRequiredService<IProjectRepository>();
        var project = await projectRepository.GetByIdAsync(
            pipeline.ProjectId,
            stoppingToken)
            ?? throw new InvalidOperationException(
                $"Project {pipeline.ProjectId} was not found.");

        var credentialRepository = scope.ServiceProvider
            .GetRequiredService<IRepositoryCredentialRepository>();
        var credential = await credentialRepository.GetByProjectIdAsync(
            project.Id,
            stoppingToken);
        string? repositorySecret = null;

        if (credential is not null)
        {
            repositorySecret = scope.ServiceProvider
                .GetRequiredService<IRepositorySecretProtector>()
                .Unprotect(credential.EncryptedSecret);
        }

        using var executionCts = CancellationTokenSource
            .CreateLinkedTokenSource(stoppingToken);
        var monitorTask = MonitorLeaseAndCancellationAsync(
            pipelineRun.Id,
            leaseId,
            executionCts,
            stoppingToken);

        try
        {
            var executor = scope.ServiceProvider
                .GetRequiredService<IPipelineStepExecutor>();
            var result = await executor.ExecuteAsync(
                project.RepositoryUrl,
                repositorySecret,
                pipeline.Steps.ToList(),
                executionCts.Token);

            await AppendOutputAsync(
                logs,
                pipelineRun.Id,
                PipelineLogStream.StandardOutput,
                result.StandardOutput,
                stoppingToken);
            await AppendOutputAsync(
                logs,
                pipelineRun.Id,
                PipelineLogStream.StandardError,
                result.StandardError,
                stoppingToken);

            foreach (var step in result.Steps)
            {
                pipelineRun.MarkStepStarted(step.PipelineStepId, step.StartedAt);
                pipelineRun.MarkStepCompleted(
                    step.PipelineStepId,
                    step.ExitCode,
                    step.FinishedAt);
            }

            if (await repository.IsCancellationRequestedAsync(
                    pipelineRun.Id,
                    stoppingToken))
            {
                pipelineRun.RequestCancellation();
                pipelineRun.Cancel();
            }
            else if (result.Steps.Any(step => step.ExitCode != 0))
            {
                pipelineRun.Fail("One or more pipeline steps failed.");
            }
            else
            {
                pipelineRun.Succeed();
            }

            await repository.SaveChangesAsync(stoppingToken);
            await logs.AppendAsync(
                pipelineRun.Id,
                PipelineLogStream.System,
                $"Run completed with status {pipelineRun.Status}.",
                stoppingToken);
        }
        catch (OperationCanceledException)
            when (!stoppingToken.IsCancellationRequested)
        {
            var cancellationRequested =
                await repository.IsCancellationRequestedAsync(
                    pipelineRun.Id,
                    CancellationToken.None);

            if (cancellationRequested)
            {
                pipelineRun.RequestCancellation();
                pipelineRun.Cancel();
            }
            else
            {
                pipelineRun.Fail("Execution lease was lost.");
            }

            await repository.SaveChangesAsync(CancellationToken.None);
            await logs.AppendAsync(
                pipelineRun.Id,
                PipelineLogStream.System,
                cancellationRequested
                    ? "Run cancelled by user."
                    : "Run failed because its execution lease was lost.",
                CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Pipeline run {RunId} failed during execution.",
                pipelineRun.Id);
            pipelineRun.Fail(exception.Message);
            await repository.SaveChangesAsync(CancellationToken.None);
            await logs.AppendAsync(
                pipelineRun.Id,
                PipelineLogStream.StandardError,
                exception.Message,
                CancellationToken.None);
        }
        finally
        {
            executionCts.Cancel();
            try
            {
                await monitorTask;
            }
            catch (OperationCanceledException)
            {
                // Expected when execution completes.
            }
        }

        return ProcessingOutcome.Completed;
    }

    private async Task MonitorLeaseAndCancellationAsync(
        Guid runId,
        Guid leaseId,
        CancellationTokenSource executionCts,
        CancellationToken stoppingToken)
    {
        while (!executionCts.IsCancellationRequested)
        {
            await Task.Delay(HeartbeatInterval, executionCts.Token);
            await using var scope = scopeFactory.CreateAsyncScope();
            var repository = scope.ServiceProvider
                .GetRequiredService<IPipelineRunRepository>();
            var renewed = await repository.RenewLeaseAsync(
                runId,
                leaseId,
                DateTimeOffset.UtcNow,
                LeaseDuration,
                stoppingToken);

            if (!renewed)
            {
                executionCts.Cancel();
                return;
            }
        }
    }

    private async Task RepublishAsync(
        IChannel channel,
        PipelineRunRequested message,
        ulong deliveryTag)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(message);
        await channel.BasicPublishAsync(
            exchange: string.Empty,
            routingKey: QueueName,
            mandatory: true,
            basicProperties: new BasicProperties
            {
                DeliveryMode = DeliveryModes.Persistent
            },
            body: body,
            cancellationToken: CancellationToken.None);
        await channel.BasicAckAsync(
            deliveryTag,
            multiple: false,
            cancellationToken: CancellationToken.None);
    }

    private async Task MarkExhaustedAsync(Guid runId, Exception exception)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var repository = scope.ServiceProvider
            .GetRequiredService<IPipelineRunRepository>();
        var logs = scope.ServiceProvider
            .GetRequiredService<IPipelineRunLogRepository>();
        var run = await repository.GetByIdForUpdateAsync(runId);

        if (run is not null && !run.IsTerminal)
        {
            run.Fail($"Message processing exhausted retries: {exception.Message}");
            await repository.SaveChangesAsync();
            await logs.AppendAsync(
                runId,
                PipelineLogStream.System,
                "Message moved to the dead-letter queue after retry exhaustion.");
        }
    }

    private static async Task AppendOutputAsync(
        IPipelineRunLogRepository logs,
        Guid runId,
        PipelineLogStream stream,
        string output,
        CancellationToken cancellationToken)
    {
        foreach (var line in output.Replace("\r\n", "\n").Split('\n'))
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                await logs.AppendAsync(
                    runId,
                    stream,
                    line.Length > 60_000 ? line[..60_000] : line,
                    cancellationToken);
            }
        }
    }

    private enum ProcessingOutcome
    {
        Completed,
        RetryActiveLease
    }
}
