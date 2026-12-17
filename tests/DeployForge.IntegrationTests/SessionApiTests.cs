using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DeployForge.IntegrationTests;

public class SessionApiTests(CustomWebApplicationFactory factory) : IClassFixture<CustomWebApplicationFactory>
{
    [Fact]
    public async Task Refresh_ShouldRotateOnceAndLogoutShouldRevoke()
    {
        using var client = factory.CreateClient();
        var session = await Register(client);
        var body = new { refreshToken = session.GetProperty("refreshToken").GetString() };
        var replies = await Task.WhenAll(Enumerable.Range(0, 2)
            .Select(_ => client.PostAsJsonAsync("/api/auth/refresh", body)));
        var success = Assert.Single(replies, r => r.IsSuccessStatusCode);
        Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Unauthorized);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/projects")).StatusCode);
        var next = await success.Content.ReadFromJsonAsync<JsonElement>();
        Authorize(client, next);
        (await client.GetAsync("/api/projects")).EnsureSuccessStatusCode();
        (await client.PostAsync("/api/auth/logout", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/projects")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/refresh",
            new { refreshToken = next.GetProperty("refreshToken").GetString() })).StatusCode);
    }

    [Fact]
    public async Task Reset_ShouldRequireOperatorAndRevokeAllSessions()
    {
        using var client = factory.CreateClient();
        var session = await Register(client);
        var id = session.GetProperty("userId").GetString();
        var url = $"/api/auth/reset/{id}";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(url, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/status")).StatusCode);
        factory.Services.GetRequiredService<IConfiguration>()["OperatorId"] = id;
        var status = await client.GetFromJsonAsync<JsonElement>("/api/admin/status");
        Assert.True(status.TryGetProperty("deadLetters", out _));
        Assert.True(status.GetProperty("stale").GetInt32() >= 0);
        var response = await client.PostAsync(url, null);
        var code = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();
        var body = new { code, password = "another-strong-password" };
        (await client.PostAsJsonAsync("/api/auth/reset", body)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/reset", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/projects")).StatusCode);
        (await client.PostAsJsonAsync("/api/auth/login",
            new { email = session.GetProperty("email").GetString(), body.password })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Throttle_ShouldLeaveLivenessAvailable()
    {
        using var isolated = new CustomWebApplicationFactory();
        using var client = isolated.CreateClient();
        for (var i = 0; i < 30; i++)
            await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = "invalid" });
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync(
            "/api/auth/refresh", new { refreshToken = "invalid" })).StatusCode);
        (await client.GetAsync("/health/live")).EnsureSuccessStatusCode();
    }

    private static async Task<JsonElement> Register(HttpClient client)
    {
        var result = await client.PostAsJsonAsync("/api/auth/register",
            new { email = $"{Guid.NewGuid()}@example.test", password = "test-password-long" });
        var session = await result.Content.ReadFromJsonAsync<JsonElement>();
        Authorize(client, session);
        return session;
    }

    private static void Authorize(HttpClient client, JsonElement session) =>
        client.DefaultRequestHeaders.Authorization = new("Bearer", session.GetProperty("accessToken").GetString());
}
