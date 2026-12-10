using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using MichiPey.Application.Abstractions;
using MichiPey.Application.Auth;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace MichiPey.Infrastructure.Security;

/// <summary>Loads the ES256 key pair configured in <see cref="JwtOptions.SigningKeyPem"/>.</summary>
public static class JwtKeys
{
    /// <summary>Key id published in the token header.</summary>
    public const string KeyId = "michipey-es256-v1";

    /// <summary>Reads the private key (base64 of a PEM document).</summary>
    /// <param name="options">JWT options.</param>
    /// <exception cref="InvalidOperationException">Missing or invalid key.</exception>
    public static ECDsaSecurityKey LoadSigningKey(JwtOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.SigningKeyPem))
        {
            throw new InvalidOperationException("MichiPey:Jwt:SigningKeyPem is not configured (run bootstrap.sh).");
        }

        var ecdsa = ECDsa.Create();
        try
        {
            ecdsa.ImportFromPem(Encoding.UTF8.GetString(Convert.FromBase64String(options.SigningKeyPem)));
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or CryptographicException)
        {
            ecdsa.Dispose();
            throw new InvalidOperationException("MichiPey:Jwt:SigningKeyPem is not a valid base64 PEM EC private key.", ex);
        }

        return new ECDsaSecurityKey(ecdsa) { KeyId = KeyId };
    }

    /// <summary>Token validation used by the API: signature, issuer, audience and lifetime, ES256 only.</summary>
    /// <param name="options">JWT options.</param>
    public static TokenValidationParameters ValidationParameters(JwtOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new TokenValidationParameters
        {
            ValidIssuer = options.Issuer,
            ValidAudience = options.Audience,
            IssuerSigningKey = LoadSigningKey(options),
            ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256],
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = JwtRegisteredClaimNames.Sub,
        };
    }
}

/// <summary>Issues ES256 access tokens. Scoped: created per request, like every login/logout service.</summary>
internal sealed class JwtAccessTokenIssuer(IOptions<JwtOptions> jwtOptions, AuthOptions authOptions) : IAccessTokenIssuer
{
    public AccessToken Issue(StaffUser user, Guid sessionId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(user);
        var options = jwtOptions.Value;
        var expires = now + authOptions.AccessTokenLifetime;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = options.Issuer,
            Audience = options.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Name, user.DisplayName),
                new Claim(JwtRegisteredClaimNames.Sid, sessionId.ToString()),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            ]),
            SigningCredentials = new SigningCredentials(JwtKeys.LoadSigningKey(options), SecurityAlgorithms.EcdsaSha256),
        };
        return new AccessToken(new JsonWebTokenHandler().CreateToken(descriptor), expires);
    }
}
