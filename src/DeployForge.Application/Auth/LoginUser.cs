using DeployForge.Domain.Entities;

namespace DeployForge.Application.Auth;

public sealed class LoginUser(
    IUserRepository userRepository,
    IPasswordService passwordService,
    IAccessTokenService accessTokenService)
{
    public async Task<AuthResult?> ExecuteAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email) ||
            string.IsNullOrEmpty(password))
        {
            return null;
        }

        var user = await userRepository.GetByEmailAsync(
            User.NormalizeEmail(email),
            cancellationToken);

        if (user is null ||
            !passwordService.Verify(password, user.PasswordHash))
        {
            return null;
        }

        return new AuthResult(
            user.Id,
            user.Email,
            accessTokenService.Create(user));
    }
}
