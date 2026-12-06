using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using InfraPulse.Application.Common;
using InfraPulse.Domain.Entities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace InfraPulse.Infrastructure.Identity;

public sealed class JwtOptions
{
    public const string Section = "Jwt";
    public string Issuer { get; set; } = "InfraPulse";
    public string Audience { get; set; } = "InfraPulse.Web";

    /// <summary>HMAC-SHA256 signing key, at least 32 bytes. Supplied via environment/secret store, never committed.</summary>
    public string SigningKey { get; set; } = "";
    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 7;

    public SymmetricSecurityKey GetKey()
    {
        var bytes = Encoding.UTF8.GetBytes(SigningKey);
        if (bytes.Length < 32)
            throw new InvalidOperationException("Jwt:SigningKey must be configured with at least 32 bytes (set the Jwt__SigningKey environment variable).");
        return new SymmetricSecurityKey(bytes);
    }
}

/// <summary>Claim names shared by the API (JWT) and the Operations Portal (cookie).</summary>
public static class AppClaims
{
    public const string Subject = "sub";
    public const string Role = "role";
    public const string Name = "name";
    public const string Email = "email";
    public const string SecurityStamp = "sstamp";
    public const string MustChangePassword = "pwd_change";
}

public sealed class JwtTokenService(IOptions<JwtOptions> options, TimeProvider clock) : ITokenService
{
    private readonly JsonWebTokenHandler _handler = new();

    public TimeSpan RefreshTokenLifetime => TimeSpan.FromDays(options.Value.RefreshTokenDays);

    public AccessTokenResult CreateAccessToken(ApplicationUser user, string role)
    {
        var o = options.Value;
        var now = clock.GetUtcNow();
        var expires = now.AddMinutes(o.AccessTokenMinutes);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = o.Issuer,
            Audience = o.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(o.GetKey(), SecurityAlgorithms.HmacSha256),
            Subject = new ClaimsIdentity(
            [
                new Claim(AppClaims.Subject, user.Id.ToString()),
                new Claim(AppClaims.Role, role),
                new Claim(AppClaims.Name, user.FullName),
                new Claim(AppClaims.Email, user.Email ?? ""),
                new Claim(AppClaims.SecurityStamp, user.SecurityStamp ?? ""),
                new Claim(AppClaims.MustChangePassword, user.MustChangePassword ? "true" : "false"),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            ]),
        };
        return new AccessTokenResult(_handler.CreateToken(descriptor), expires);
    }

    public string CreateRefreshTokenValue() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(64));

    public string Hash(string refreshToken) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)));
}
