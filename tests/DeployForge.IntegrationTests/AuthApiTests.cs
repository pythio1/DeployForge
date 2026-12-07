using System.Net;
using System.Net.Http.Json;

namespace DeployForge.IntegrationTests;

public sealed class AuthApiTests(
    CustomWebApplicationFactory factory)
    : IClassFixture<CustomWebApplicationFactory>
{
    [Fact]
    public async Task ProtectedEndpoints_ShouldRejectAnonymousRequests()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/projects");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task RegisterAndLogin_ShouldIssueAccessTokens()
    {
        using var client = factory.CreateClient();
        var email = $"auth-{Guid.NewGuid():N}@deployforge.test";
        var request = new
        {
            Email = email,
            Password = "a-secure-password"
        };

        var registerResponse = await client.PostAsJsonAsync(
            "/api/auth/register",
            request);
        var loginResponse = await client.PostAsJsonAsync(
            "/api/auth/login",
            request);

        Assert.Equal(HttpStatusCode.Created, registerResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var registered = await registerResponse.Content
            .ReadFromJsonAsync<AuthResponse>();
        var loggedIn = await loginResponse.Content
            .ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(registered);
        Assert.NotNull(loggedIn);
        Assert.Equal(email, registered.Email);
        Assert.Equal(registered.UserId, loggedIn.UserId);
        Assert.False(string.IsNullOrWhiteSpace(registered.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(loggedIn.AccessToken));
    }

    [Fact]
    public async Task Login_ShouldRejectWrongPasswordAndRegistrationDuplicate()
    {
        using var client = factory.CreateClient();
        var email = $"duplicate-{Guid.NewGuid():N}@deployforge.test";
        var request = new
        {
            Email = email,
            Password = "a-secure-password"
        };
        (await client.PostAsJsonAsync("/api/auth/register", request))
            .EnsureSuccessStatusCode();

        var duplicate = await client.PostAsJsonAsync(
            "/api/auth/register",
            request);
        var rejected = await client.PostAsJsonAsync(
            "/api/auth/login",
            new { Email = email, Password = "wrong-password" });

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
    }

    private sealed record AuthResponse(
        Guid UserId,
        string Email,
        string AccessToken,
        DateTimeOffset ExpiresAt);
}
