using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Text;
using DeployForge.Application.Auth;
using DeployForge.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeployForge.Api.Security;

public sealed class SessionStore(AppDbContext db, IAccessTokenService tokens, IPasswordService passwords)
{
    private static string Digest(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private async Task<string> Issue(Guid owner, Guid id, bool reset, CancellationToken ct)
    {
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var expires = DateTimeOffset.UtcNow.AddMinutes(reset ? 15 : 43200);
        await db.Database.ExecuteSqlRawAsync("DELETE FROM auth_tokens WHERE expires <= now()", ct);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO auth_tokens VALUES ({id}, {owner}, {Digest(secret)}, {reset}, {expires})
            """, ct);
        return secret;
    }

    public async Task<object> Open(AuthResult result, CancellationToken ct)
    {
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(result.AccessToken.Token);
        var id = Guid.Parse(jwt.Payload["session_id"].ToString()!);
        var refreshToken = await Issue(result.UserId, id, false, ct);
        return new { result.UserId, result.Email, AccessToken = result.AccessToken.Token,
            result.AccessToken.ExpiresAt, refreshToken };
    }

    public Task<bool> Active(Guid id, Guid owner, CancellationToken ct) =>
        db.Database.SqlQuery<int>($"""
            SELECT 1 AS "Value" FROM auth_tokens WHERE id={id} AND owner_id={owner}
            AND NOT reset AND expires > now()
            """).AnyAsync(ct);

    public Task<int> Logout(Guid id, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"DELETE FROM auth_tokens WHERE id={id} AND NOT reset", ct);

    public async Task<IResult> ResetCode(Guid owner, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(u => u.Id == owner, ct))
            return Results.NotFound();
        return Results.Ok(new { code = await Issue(owner, Guid.NewGuid(), true, ct) });
    }

    public async Task<IResult> Redeem(string secret, string? newPassword, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(secret) || secret.Length != 64)
            return Results.Unauthorized();
        var reset = newPassword is not null;
        if (reset)
        {
            try { RegisterUser.ValidatePassword(newPassword!); }
            catch (ArgumentException) { return Results.BadRequest(); }
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var digest = Digest(secret);
        // Serialize refresh and password changes for this user, including concurrent replays.
        var owners = await db.Database.SqlQuery<Guid>($"""
            SELECT u."Id" AS "Value" FROM "Users" u JOIN auth_tokens t ON t.owner_id=u."Id"
            WHERE t.digest={digest} AND t.reset={reset} FOR UPDATE OF u
            """).ToListAsync(ct);
        if (owners.Count == 0 || await db.Database.ExecuteSqlAsync(
            $"DELETE FROM auth_tokens WHERE digest={digest} AND expires > now()", ct) != 1)
            return Results.Unauthorized();

        var owner = owners.Single();
        IResult response;
        if (reset)
        {
            var hash = passwords.Hash(newPassword!);
            await db.Users.Where(u => u.Id == owner)
                .ExecuteUpdateAsync(q => q.SetProperty(u => u.PasswordHash, hash), ct);
            await db.Database.ExecuteSqlAsync($"DELETE FROM auth_tokens WHERE owner_id={owner}", ct);
            response = Results.NoContent();
        }
        else
        {
            var user = await db.Users.SingleAsync(u => u.Id == owner, ct);
            response = Results.Ok(await Open(new AuthResult(owner, user.Email, tokens.Create(user)), ct));
        }
        await transaction.CommitAsync(ct);
        return response;
    }
}
