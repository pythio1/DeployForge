namespace DeployForge.Api.Security;

public sealed class JwtOptions
{
    public string Issuer { get; set; } = "DeployForge";

    public string Audience { get; set; } = "DeployForge.Api";

    public string SigningKey { get; set; } = string.Empty;

    public int LifetimeMinutes { get; set; } = 60;
}
