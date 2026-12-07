using DeployForge.Application.Auth;

namespace DeployForge.Api.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("Authentication");

        group.MapPost("/register", async (
            AuthRequest request,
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
                    ToResponse(result));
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
            LoginUser command,
            CancellationToken cancellationToken) =>
        {
            var result = await command.ExecuteAsync(
                request.Email,
                request.Password,
                cancellationToken);

            return result is null
                ? Results.Unauthorized()
                : Results.Ok(ToResponse(result));
        }).AllowAnonymous();

        return app;
    }

    private static AuthResponse ToResponse(AuthResult result)
    {
        return new AuthResponse(
            result.UserId,
            result.Email,
            result.AccessToken.Token,
            result.AccessToken.ExpiresAt);
    }

    public sealed record AuthRequest(string Email, string Password);

    public sealed record AuthResponse(
        Guid UserId,
        string Email,
        string AccessToken,
        DateTimeOffset ExpiresAt);
}
