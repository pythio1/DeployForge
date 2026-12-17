using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;
using System.Threading.RateLimiting;
using DeployForge.Infrastructure.Security;
using System.Text;
using DeployForge.Api.Security;
using DeployForge.Application.Auth;
using DeployForge.Application.PipelineRuns;
using DeployForge.Application.Pipelines;
using DeployForge.Api.Endpoints;
using DeployForge.Application.Projects;
using DeployForge.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using DeployForge.Infrastructure.Messaging;
using DeployForge.Application.RepositoryCredentials;
using DeployForge.Application.Webhooks;
using RabbitMQ.Client;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
var builder = WebApplication.CreateBuilder(args);
builder.ConfigureRuntime();
var keysDirectory = builder.Configuration[
    "DEPLOYFORGE_DATAPROTECTION_KEYS_PATH"]
    ?? throw new InvalidOperationException(
        "DEPLOYFORGE_DATAPROTECTION_KEYS_PATH is not configured.");

builder.Services.AddDeployForgeDataProtection(keysDirectory);
var jwtOptions = builder.Configuration.GetSection("Jwt").Get<JwtOptions>()
    ?? new JwtOptions();

if (Encoding.UTF8.GetByteCount(jwtOptions.SigningKey) < 32)
{
    throw new InvalidOperationException(
        "Jwt:SigningKey must be configured with at least 32 bytes.");
}

builder.Services.Configure<JwtOptions>(
    builder.Configuration.GetSection("Jwt"));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var user = context.Principal!;
                if (!Guid.TryParse(user.FindFirstValue("session_id"), out var id) ||
                    !Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var owner) ||
                    !await context.HttpContext.RequestServices.GetRequiredService<SessionStore>()
                        .Active(id, owner, context.HttpContext.RequestAborted))
                    context.Fail("Inactive session");
            }
        };
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });
builder.Services.AddScoped<SessionStore>();
builder.Services.AddAuthorization(options => options.AddPolicy("operator", policy =>
    policy.RequireAuthenticatedUser().RequireAssertion(context =>
        Guid.TryParse(builder.Configuration["OperatorId"], out var id) &&
        context.User.FindFirstValue(ClaimTypes.NameIdentifier) == id.ToString())));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.AddConcurrencyLimiter("probe", limiter => limiter.PermitLimit = 4);
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
});
var connectionString = builder.Configuration
    .GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException(
        "Connection string 'DefaultConnection' was not found.");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString));
builder.Services.AddScoped<IProjectRepository, ProjectRepository>();
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddSingleton<IPasswordService, Pbkdf2PasswordService>();
builder.Services.AddSingleton<IAccessTokenService, JwtAccessTokenService>();
builder.Services.AddScoped<RegisterUser>();
builder.Services.AddScoped<LoginUser>();
builder.Services.AddScoped<ProjectOwnerFilter>();
builder.Services.AddScoped<IPipelineRepository, PipelineRepository>();
builder.Services.AddScoped<CreateProject>();
builder.Services.AddScoped<GetProjects>();
// Add services to the container.
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddScoped<GetProjectById>();
builder.Services.AddScoped<CreatePipeline>();
builder.Services.AddScoped<GetPipelinesByProject>();
builder.Services.AddScoped<GetPipelineById>();
builder.Services.AddScoped<DeletePipeline>();
builder.Services.AddScoped<IPipelineRunRepository, PipelineRunRepository>();
builder.Services.AddScoped<IPipelineRunLogRepository, PipelineRunLogRepository>();
builder.Services.AddScoped<CreatePipelineRun>();
builder.Services.AddScoped<GetPipelineRuns>();
builder.Services.AddScoped<GetPipelineRunById>();
builder.Services.AddScoped<CancelPipelineRun>();
builder.Services.AddScoped<
    IRepositoryCredentialRepository,
    RepositoryCredentialRepository>();
builder.Services.AddScoped<SetRepositoryCredential>();
builder.Services.AddScoped<GetRepositoryCredential>();
builder.Services.AddScoped<DeleteRepositoryCredential>();
builder.Services.AddScoped<IPipelineWebhookRepository, PipelineWebhookRepository>();
builder.Services.AddScoped<SetPipelineWebhook>();
builder.Services.AddScoped<GetPipelineWebhook>();
builder.Services.AddScoped<DeletePipelineWebhook>();
builder.Services.AddScoped<HandleGitHubWebhook>();
builder.Services.AddSingleton(_ =>
    new ConnectionFactory
    {
        HostName = builder.Configuration["RabbitMQ:HostName"] ?? "localhost",
        Port = builder.Configuration.GetValue<int>("RabbitMQ:Port", 5672),
        UserName = builder.Configuration["RabbitMQ:UserName"] ?? "guest",
        Password = builder.Configuration["RabbitMQ:Password"] ?? "guest"
    });

builder.Services.AddSingleton<IPipelineRunQueue, RabbitMqPipelineRunQueue>();
builder.Services.AddHostedService<OutboxDispatcher>();
var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapOperations();
app.MapAuthEndpoints();
app.MapProjectsEndpoints();
app.MapPipelinesEndpoints();
app.MapRepositoryCredentialsEndpoints();
app.MapPipelineWebhooksEndpoints();
app.MapGitHubWebhooksEndpoints();
app.Run();
public partial class Program
{
}
