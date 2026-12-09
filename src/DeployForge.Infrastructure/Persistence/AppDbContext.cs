using DeployForge.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DeployForge.Infrastructure.Persistence;

public sealed class AppDbContext(
    DbContextOptions<AppDbContext> options
) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<Project> Projects => Set<Project>();

    public DbSet<Pipeline> Pipelines => Set<Pipeline>();

    public DbSet<PipelineStep> PipelineSteps => Set<PipelineStep>();
    public DbSet<PipelineRun> PipelineRuns => Set<PipelineRun>();
    public DbSet<PipelineStepRun> PipelineStepRuns => Set<PipelineStepRun>();
    public DbSet<PipelineRunLog> PipelineRunLogs => Set<PipelineRunLog>();
    public DbSet<PipelineWebhook> PipelineWebhooks => Set<PipelineWebhook>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<RepositoryCredential> RepositoryCredentials =>
    Set<RepositoryCredential>();
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>()
            .HasIndex(user => user.Email)
            .IsUnique();

        modelBuilder.Entity<User>()
            .Property(user => user.Email)
            .HasMaxLength(320);

        modelBuilder.Entity<User>()
            .Property(user => user.PasswordHash)
            .HasMaxLength(512);

        modelBuilder.Entity<Project>()
            .HasIndex(project => project.OwnerId);

        modelBuilder.Entity<Project>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(project => project.OwnerId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Project>()
            .HasMany(project => project.Pipelines)
            .WithOne()
            .HasForeignKey(pipeline => pipeline.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Pipeline>()
            .HasMany(pipeline => pipeline.Steps)
            .WithOne()
            .HasForeignKey(step => step.PipelineId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Pipeline>()
            .HasIndex(pipeline => new
            {
                pipeline.ProjectId,
                pipeline.Name
            });

        modelBuilder.Entity<PipelineStep>()
            .HasIndex(step => new
            {
                step.PipelineId,
                step.Order
            })
            .IsUnique();
        modelBuilder.Entity<Pipeline>()
            .HasMany<PipelineRun>()
            .WithOne()
            .HasForeignKey(run => run.PipelineId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PipelineRun>()
            .HasMany(run => run.StepRuns)
            .WithOne()
            .HasForeignKey(step => step.PipelineRunId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PipelineStepRun>()
            .HasIndex(step => new { step.PipelineRunId, step.Order })
            .IsUnique();

        modelBuilder.Entity<PipelineRunLog>()
            .HasIndex(log => new { log.PipelineRunId, log.Sequence })
            .IsUnique();

        modelBuilder.Entity<PipelineRun>()
            .HasMany<PipelineRunLog>()
            .WithOne()
            .HasForeignKey(log => log.PipelineRunId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PipelineRunLog>()
            .Property(log => log.Message)
            .HasMaxLength(64_000);

        modelBuilder.Entity<Pipeline>()
            .HasOne<PipelineWebhook>()
            .WithOne()
            .HasForeignKey<PipelineWebhook>(webhook => webhook.PipelineId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PipelineWebhook>()
            .HasIndex(webhook => webhook.PipelineId)
            .IsUnique();

        modelBuilder.Entity<PipelineWebhook>()
            .Property(webhook => webhook.Provider)
            .HasMaxLength(50);

        modelBuilder.Entity<PipelineWebhook>()
            .Property(webhook => webhook.EncryptedSecret)
            .HasMaxLength(2000);

        modelBuilder.Entity<PipelineWebhook>()
            .HasMany<WebhookDelivery>()
            .WithOne()
            .HasForeignKey(delivery => delivery.PipelineWebhookId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<WebhookDelivery>()
            .HasIndex(delivery => new
            {
                delivery.PipelineWebhookId,
                delivery.DeliveryId
            })
            .IsUnique();

        modelBuilder.Entity<WebhookDelivery>()
            .Property(delivery => delivery.DeliveryId)
            .HasMaxLength(200);

        modelBuilder.Entity<WebhookDelivery>()
            .Property(delivery => delivery.EventName)
            .HasMaxLength(100);

        modelBuilder.Entity<OutboxMessage>()
            .HasIndex(message => new
            {
                message.ProcessedAt,
                message.NextAttemptAt
            });

        modelBuilder.Entity<OutboxMessage>()
            .Property(message => message.Type)
            .HasMaxLength(200);

        modelBuilder.Entity<OutboxMessage>()
            .Property(message => message.LastError)
            .HasMaxLength(2000);
        modelBuilder.Entity<Project>()
            .HasOne(project => project.RepositoryCredential)
            .WithOne()
            .HasForeignKey<RepositoryCredential>(
                credential => credential.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<RepositoryCredential>()
            .HasIndex(credential => credential.ProjectId)
            .IsUnique();

        modelBuilder.Entity<RepositoryCredential>()
            .Property(credential => credential.Provider)
            .HasMaxLength(50);
    }
}
