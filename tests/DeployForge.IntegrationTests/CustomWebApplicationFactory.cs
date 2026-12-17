using DeployForge.Infrastructure.Persistence;
using DeployForge.Application.PipelineRuns;
using DeployForge.Domain.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace DeployForge.IntegrationTests;

public sealed class CustomWebApplicationFactory
    : WebApplicationFactory<Program>
{
    private static readonly SemaphoreSlim MigrationLock = new(1, 1);
    private static readonly string DataProtectionKeysPath = Path.Combine(
        Path.GetTempPath(),
        $"deployforge-integration-keys-{Environment.ProcessId}");

    private const string DefaultTestConnectionString =
        "Host=localhost;Port=5432;Database=deployforge_test;" +
        "Username=deployforge;Password=dev_password";
    private static string TestConnectionString =>
        Environment.GetEnvironmentVariable(
            "DEPLOYFORGE_TEST_CONNECTION_STRING") ??
        DefaultTestConnectionString;
    private const string TestJwtSigningKey =
        "deployforge-integration-test-signing-key-2026-change-me";

    public CustomWebApplicationFactory()
    {
        Directory.CreateDirectory(DataProtectionKeysPath);
        Environment.SetEnvironmentVariable(
            "DEPLOYFORGE_DATAPROTECTION_KEYS_PATH",
            DataProtectionKeysPath);
        Environment.SetEnvironmentVariable(
            "ConnectionStrings__DefaultConnection",
            TestConnectionString);
        Environment.SetEnvironmentVariable("Jwt__SigningKey", TestJwtSigningKey);
        Environment.SetEnvironmentVariable("Jwt__Issuer", "DeployForge.Tests");
        Environment.SetEnvironmentVariable("Jwt__Audience", "DeployForge.Tests.Api");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] =
                        TestConnectionString,
                    ["DEPLOYFORGE_DATAPROTECTION_KEYS_PATH"] =
                        DataProtectionKeysPath,
                    ["Jwt:SigningKey"] = TestJwtSigningKey,
                    ["Jwt:Issuer"] = "DeployForge.Tests",
                    ["Jwt:Audience"] = "DeployForge.Tests.Api"
                });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IPipelineRunQueue>();

            services.AddDbContext<AppDbContext>(options =>
                options.UseNpgsql(TestConnectionString));
            services.AddSingleton<IPipelineRunQueue, TestPipelineRunQueue>();
        });
    }

    public HttpClient CreateAuthenticatedClient()
    {
        var client = CreateClient();
        var session = Guid.NewGuid();
        var user = new User(
            $"integration-{Guid.NewGuid():N}@deployforge.test",
            "integration-test-password-hash");

        using (var scope = Services.CreateScope())
        {
            var dbContext = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();
            dbContext.Users.Add(user);
            dbContext.SaveChanges();
            dbContext.Database.ExecuteSql($"""
                INSERT INTO auth_tokens VALUES ({session}, {user.Id}, {session.ToString()}, false, now()+interval '1 hour')
                """);
        }

        var token = new JwtSecurityToken(
            issuer: "DeployForge.Tests",
            audience: "DeployForge.Tests.Api",
            claims:
            [
                new Claim("session_id", session.ToString()),
                new Claim(
                    ClaimTypes.NameIdentifier,
                    user.Id.ToString())
            ],
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(
                    Encoding.UTF8.GetBytes(TestJwtSigningKey)),
                SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer",
                new JwtSecurityTokenHandler().WriteToken(token));
        return client;
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);

        MigrationLock.Wait();

        try
        {
            using var scope = host.Services.CreateScope();

            var dbContext = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            dbContext.Database.Migrate();
        }
        finally
        {
            MigrationLock.Release();
        }

        return host;
    }

    private sealed class TestPipelineRunQueue : IPipelineRunQueue
    {
        public Task PublishAsync(
            PipelineRunRequested message,
            CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }
}
