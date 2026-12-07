using DeployForge.Application.Auth;
using DeployForge.Domain.Entities;
using DeployForge.Infrastructure.Security;

namespace DeployForge.UnitTests;

public sealed class AuthenticationTests
{
    [Fact]
    public async Task Register_ShouldNormalizeEmailAndIssueToken()
    {
        var repository = new InMemoryUserRepository();
        var command = new RegisterUser(
            repository,
            new Pbkdf2PasswordService(),
            new StubAccessTokenService());

        var result = await command.ExecuteAsync(
            "  OWNER@Example.COM ",
            "a-secure-password");

        Assert.Equal("owner@example.com", result.Email);
        Assert.Equal("test-access-token", result.AccessToken.Token);
        var user = await repository.GetByEmailAsync("owner@example.com");
        Assert.NotNull(user);
        Assert.NotEqual("a-secure-password", user.PasswordHash);
    }

    [Fact]
    public async Task Register_WhenEmailAlreadyExists_ShouldRejectDuplicate()
    {
        var repository = new InMemoryUserRepository();
        var service = new Pbkdf2PasswordService();
        await repository.AddAsync(new User(
            "owner@example.com",
            service.Hash("a-secure-password")));
        var command = new RegisterUser(
            repository,
            service,
            new StubAccessTokenService());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            command.ExecuteAsync(
                "OWNER@example.com",
                "another-secure-password"));
    }

    [Theory]
    [InlineData("not-an-email", "a-secure-password")]
    [InlineData("owner@example.com", "too-short")]
    [InlineData("", "a-secure-password")]
    public async Task Register_WhenCredentialsAreInvalid_ShouldReject(
        string email,
        string password)
    {
        var command = new RegisterUser(
            new InMemoryUserRepository(),
            new Pbkdf2PasswordService(),
            new StubAccessTokenService());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            command.ExecuteAsync(email, password));
    }

    [Fact]
    public async Task Login_ShouldAcceptCorrectPasswordAndRejectWrongPassword()
    {
        var repository = new InMemoryUserRepository();
        var passwords = new Pbkdf2PasswordService();
        await repository.AddAsync(new User(
            "owner@example.com",
            passwords.Hash("a-secure-password")));
        var command = new LoginUser(
            repository,
            passwords,
            new StubAccessTokenService());

        var accepted = await command.ExecuteAsync(
            "OWNER@example.com",
            "a-secure-password");
        var rejected = await command.ExecuteAsync(
            "owner@example.com",
            "wrong-password");

        Assert.NotNull(accepted);
        Assert.Null(rejected);
    }

    [Fact]
    public void PasswordService_ShouldUseSaltAndRejectMalformedHashes()
    {
        var service = new Pbkdf2PasswordService();

        var first = service.Hash("a-secure-password");
        var second = service.Hash("a-secure-password");

        Assert.NotEqual(first, second);
        Assert.True(service.Verify("a-secure-password", first));
        Assert.False(service.Verify("wrong-password", first));
        Assert.False(service.Verify("a-secure-password", "not-a-hash"));
    }

    private sealed class InMemoryUserRepository : IUserRepository
    {
        private readonly List<User> _users = [];

        public Task<User?> GetByEmailAsync(
            string normalizedEmail,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_users.FirstOrDefault(
                user => user.Email == normalizedEmail));
        }

        public Task AddAsync(
            User user,
            CancellationToken cancellationToken = default)
        {
            _users.Add(user);
            return Task.CompletedTask;
        }
    }

    private sealed class StubAccessTokenService : IAccessTokenService
    {
        public AccessToken Create(User user)
        {
            return new AccessToken(
                "test-access-token",
                DateTimeOffset.UtcNow.AddHours(1));
        }
    }
}
