using DeployForge.Api.Security;
using DeployForge.Application.Auth;

namespace DeployForge.Api.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("Authentication").RequireRateLimiting("auth");

        group.MapPost("/register", async (
            AuthRequest request,
            SessionStore sessions,
            RegisterUser command,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var result = await command.ExecuteAsync(
                    request.Email,
                    request.Password,
                    cancellationToken);

                return Results.Created(
                    "/api/auth/me",
                    await sessions.Open(result, cancellationToken));
            }
            catch (ArgumentException exception)
            {
                return Results.ValidationProblem(
                    new Dictionary<string, string[]>
                    {
                        ["credentials"] = [exception.Message]
                    });
            }
            catch (InvalidOperationException exception)
            {
                return Results.Conflict(new { error = exception.Message });
            }
        }).AllowAnonymous();

        group.MapPost("/login", async (
            AuthRequest request,
            SessionStore sessions,
            LoginUser command,
            CancellationToken cancellationToken) =>
        {
            var result = await command.ExecuteAsync(
                request.Email,
                request.Password,
                cancellationToken);

            return result is null
                ? Results.Unauthorized()
                : Results.Ok(await sessions.Open(result, cancellationToken));
        }).AllowAnonymous();

        group.MapPost("/refresh", (RefreshRequest request, SessionStore store, CancellationToken ct) =>
            store.Redeem(request.RefreshToken, null, ct));
        group.MapPost("/logout", async (HttpContext context, SessionStore store, CancellationToken ct) =>
        {
            await store.Logout(Guid.Parse(context.User.FindFirst("session_id")!.Value), ct);
            return Results.NoContent();
        }).RequireAuthorization();
        group.MapPost("/reset/{userId:guid}", (Guid userId, SessionStore store, CancellationToken ct) =>
            store.ResetCode(userId, ct)).RequireAuthorization("operator");
        group.MapPost("/reset", (ResetRequest request, SessionStore store, CancellationToken ct) =>
            store.Redeem(request.Code, request.Password ?? "", ct));
        return app;
    }

    public sealed record AuthRequest(string Email, string Password);
    public sealed record RefreshRequest(string RefreshToken);
    public sealed record ResetRequest(string Code, string Password);
}
