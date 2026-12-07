using DeployForge.Domain.Entities;

namespace DeployForge.Application.Auth;

public interface IAccessTokenService
{
    AccessToken Create(User user);
}

public sealed record AccessToken(
    string Token,
    DateTimeOffset ExpiresAt);
