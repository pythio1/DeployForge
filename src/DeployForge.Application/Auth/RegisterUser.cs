using DeployForge.Domain.Entities;

namespace DeployForge.Application.Auth;

public sealed class RegisterUser(
    IUserRepository userRepository,
    IPasswordService passwordService,
    IAccessTokenService accessTokenService)
{
    public async Task<AuthResult> ExecuteAsync(
        string email,
        string password,
        CancellationToken cancellationToken = default)
    {
        ValidatePassword(password);

        if (string.IsNullOrWhiteSpace(email))
            throw new ArgumentException("A valid email is required.", nameof(email));

        var normalizedEmail = User.NormalizeEmail(email);

        if (!IsValidEmail(normalizedEmail))
            throw new ArgumentException("A valid email is required.", nameof(email));

        if (await userRepository.GetByEmailAsync(
                normalizedEmail,
                cancellationToken) is not null)
        {
            throw new InvalidOperationException(
                "A user with this email already exists.");
        }

        var user = new User(
            normalizedEmail,
            passwordService.Hash(password));

        await userRepository.AddAsync(user, cancellationToken);

        return new AuthResult(
            user.Id,
            user.Email,
            accessTokenService.Create(user));
    }

    internal static void ValidatePassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 12)
        {
            throw new ArgumentException(
                "Password must contain at least 12 characters.",
                nameof(password));
        }
    }

    private static bool IsValidEmail(string email)
    {
        return email.Contains('@') &&
               email.IndexOf('@') > 0 &&
               email.LastIndexOf('.') > email.IndexOf('@') + 1;
    }
}

public sealed record AuthResult(
    Guid UserId,
    string Email,
    AccessToken AccessToken);
