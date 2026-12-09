using DeployForge.Application.Webhooks;
using Microsoft.AspNetCore.DataProtection;

namespace DeployForge.Infrastructure.Security;

public sealed class DataProtectionWebhookSecretProtector
    : IWebhookSecretProtector
{
    private const string Purpose = "DeployForge.PipelineWebhook.Secret.v1";

    private readonly IDataProtector _protector;

    public DataProtectionWebhookSecretProtector(
        IDataProtectionProvider provider)
    {
        _protector = provider.CreateProtector(Purpose);
    }

    public string Protect(string secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        return _protector.Protect(secret);
    }

    public string Unprotect(string protectedSecret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(protectedSecret);
        return _protector.Unprotect(protectedSecret);
    }
}
