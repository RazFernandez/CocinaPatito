using System.Security.Cryptography;
using System.Text;
using MichiPey.Application.Abstractions;
using MichiPey.Application.Auth;
using MichiPey.Infrastructure.Pey;
using MichiPey.Infrastructure.Security;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

namespace MichiPey.Infrastructure.Tests;

internal static class TestKeys
{
    public static EncryptionOptions Encryption() => new()
    {
        CurrentKeyVersion = 1,
        Keys = new() { ["1"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) },
        HashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
    };

    public static JwtOptions Jwt()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return new JwtOptions { SigningKeyPem = Convert.ToBase64String(Encoding.UTF8.GetBytes(ecdsa.ExportPkcs8PrivateKeyPem())) };
    }
}

public sealed class FieldEncryptorTests
{
    private readonly FieldEncryptor _encryptor = new(Options.Create(TestKeys.Encryption()));

    [Fact]
    public void Round_trip_returns_the_original_text()
    {
        var encrypted = _encryptor.Encrypt("{\"TYP\":19,\"ic\":{\"IDC\":\"35a13c183a\"}}", "codi_qr_attempt.qr_string");

        encrypted.KeyVersion.ShouldBe((short)1);
        _encryptor.Decrypt(encrypted, "codi_qr_attempt.qr_string").ShouldBe("{\"TYP\":19,\"ic\":{\"IDC\":\"35a13c183a\"}}");
    }

    [Fact]
    public void Same_text_encrypts_differently_each_time()
    {
        _encryptor.Encrypt("same", "p").Data.ShouldNotBe(_encryptor.Encrypt("same", "p").Data);
    }

    [Fact]
    public void A_value_moved_to_another_column_does_not_decrypt()
    {
        var encrypted = _encryptor.Encrypt("secret", "staff_user.email");

        Should.Throw<CryptographicException>(() => _encryptor.Decrypt(encrypted, "webhook_event.payload"));
    }

    [Fact]
    public void Tampered_data_is_rejected()
    {
        var encrypted = _encryptor.Encrypt("secret", "p");
        encrypted.Data[^1] ^= 0xFF;

        Should.Throw<CryptographicException>(() => _encryptor.Decrypt(encrypted, "p"));
    }

    [Fact]
    public void Missing_key_version_is_reported()
    {
        Should.Throw<InvalidOperationException>(() => new FieldEncryptor(Options.Create(new EncryptionOptions { CurrentKeyVersion = 2, Keys = TestKeys.Encryption().Keys })));
    }
}

public sealed class HashingTests
{
    [Fact]
    public void Email_hash_ignores_case_and_spaces()
    {
        var hasher = new KeyedHasher(Options.Create(TestKeys.Encryption()));

        hasher.HashEmail(" Caja@Example.com ").ShouldBe(hasher.HashEmail("caja@example.com"));
        hasher.HashIp(null).ShouldBeNull();
    }

    [Fact]
    public void Argon2id_verifies_the_right_password_only()
    {
        var hasher = new Argon2idPasswordHasher();
        var hash = hasher.Hash("una-contraseña-larga");

        hash.ShouldStartWith("$argon2id$v=19$m=65536,t=3,p=1$");
        hasher.Verify("una-contraseña-larga", hash).ShouldBeTrue();
        hasher.Verify("otra-contraseña", hash).ShouldBeFalse();
        hasher.Verify("x", "not-a-phc-string").ShouldBeFalse();
    }

    [Fact]
    public void Refresh_tokens_are_random_and_hashed()
    {
        var factory = new RefreshTokenFactory();
        var (token, hash) = factory.Create();

        token.Length.ShouldBe(43);
        factory.Hash(token).ShouldBe(hash);
        factory.Create().Token.ShouldNotBe(token);
    }
}

public sealed class JwtTests
{
    [Fact]
    public async Task Issued_token_validates_with_the_api_parameters()
    {
        var options = TestKeys.Jwt();
        var user = new StaffUser(Guid.CreateVersion7(), "Caja 1", "hash", true);
        var session = Guid.CreateVersion7();
        var token = new JwtAccessTokenIssuer(Options.Create(options), new AuthOptions()).Issue(user, session, DateTimeOffset.UtcNow);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Token, JwtKeys.ValidationParameters(options));

        result.IsValid.ShouldBeTrue();
        result.Claims[JwtRegisteredClaimNames.Sub].ShouldBe(user.Id.ToString());
        result.Claims[JwtRegisteredClaimNames.Sid].ShouldBe(session.ToString());
        ((JsonWebToken)result.SecurityToken).Alg.ShouldBe("ES256");
    }

    [Fact]
    public async Task Token_signed_with_another_key_is_rejected()
    {
        var token = new JwtAccessTokenIssuer(Options.Create(TestKeys.Jwt()), new AuthOptions())
            .Issue(new StaffUser(Guid.NewGuid(), "x", "h", true), Guid.NewGuid(), DateTimeOffset.UtcNow);

        (await new JsonWebTokenHandler().ValidateTokenAsync(token.Token, JwtKeys.ValidationParameters(TestKeys.Jwt()))).IsValid.ShouldBeFalse();
    }
}

public sealed class StandardWebhookVerifierTests
{
    // Reference example of the Standard Webhooks specification.
    private const string Secret = "whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw";
    private const string Id = "msg_p5jXN8AQM9LWM0D4loKWxJek";
    private const string Timestamp = "1614265330";
    private const string Body = "{\"test\": 2432232314}";
    private const string Signature = "v1,g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=";
    private static readonly DateTimeOffset SentAt = DateTimeOffset.FromUnixTimeSeconds(1614265330);

    private static StandardWebhookVerifier Verifier(string secret = Secret) => new(Options.Create(new PeyOptions { WebhookSecret = secret }));

    [Fact]
    public void Accepts_the_reference_signature()
    {
        Verifier().Verify(Id, Timestamp, Signature, Body, SentAt.AddSeconds(30)).ShouldBe(WebhookVerification.Valid);
    }

    [Fact]
    public void Accepts_when_one_of_several_signatures_matches()
    {
        Verifier().Verify(Id, Timestamp, "v1,AAAA " + Signature, Body, SentAt).ShouldBe(WebhookVerification.Valid);
    }

    [Fact]
    public void Rejects_a_modified_body()
    {
        Verifier().Verify(Id, Timestamp, Signature, "{\"test\": 1}", SentAt).ShouldBe(WebhookVerification.InvalidSignature);
    }

    [Theory]
    [InlineData(-301)]
    [InlineData(301)]
    public void Rejects_timestamps_outside_five_minutes(int offsetSeconds)
    {
        Verifier().Verify(Id, Timestamp, Signature, Body, SentAt.AddSeconds(offsetSeconds)).ShouldBe(WebhookVerification.TimestampOutOfRange);
    }

    [Fact]
    public void Rejects_missing_headers_and_missing_secret()
    {
        Verifier().Verify(null, Timestamp, Signature, Body, SentAt).ShouldBe(WebhookVerification.MissingHeaders);
        Verifier().Verify(Id, "abc", Signature, Body, SentAt).ShouldBe(WebhookVerification.MissingHeaders);
        Verifier(string.Empty).Verify(Id, Timestamp, Signature, Body, SentAt).ShouldBe(WebhookVerification.NotConfigured);
    }
}
