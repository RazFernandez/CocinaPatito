using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;
using MichiPey.Application.Abstractions;
using Microsoft.Extensions.Options;

namespace MichiPey.Infrastructure.Security;

/// <summary>An encrypted column value and the key version that encrypted it.</summary>
/// <param name="Data">nonce (12) | tag (16) | ciphertext.</param>
/// <param name="KeyVersion">Key version.</param>
internal sealed record EncryptedValue(byte[] Data, short KeyVersion);

/// <summary>
/// AES-256-GCM column encryption (encryption at rest, LFPDPPP and OWASP A04). The column name is used as
/// associated data, so a value copied into another column does not decrypt.
/// </summary>
internal sealed class FieldEncryptor
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly Dictionary<short, byte[]> _keys;
    private readonly short _currentVersion;

    public FieldEncryptor(IOptions<EncryptionOptions> options)
    {
        var value = options.Value;
        _keys = value.Keys.ToDictionary(
            k => short.Parse(k.Key, NumberStyles.None, CultureInfo.InvariantCulture),
            k => DecodeKey(k.Value, $"MichiPey:Encryption:Keys:{k.Key}"));
        _currentVersion = checked((short)value.CurrentKeyVersion);
        if (!_keys.ContainsKey(_currentVersion))
        {
            throw new InvalidOperationException($"MichiPey:Encryption:Keys:{_currentVersion} is not configured (run bootstrap.sh).");
        }
    }

    public EncryptedValue Encrypt(string plaintext, string purpose)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        var data = Encoding.UTF8.GetBytes(plaintext);
        var output = new byte[NonceSize + TagSize + data.Length];
        var nonce = output.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_keys[_currentVersion], TagSize);
        aes.Encrypt(nonce, data, output.AsSpan(NonceSize + TagSize), output.AsSpan(NonceSize, TagSize), Encoding.UTF8.GetBytes(purpose));
        return new EncryptedValue(output, _currentVersion);
    }

    public string Decrypt(EncryptedValue value, string purpose)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!_keys.TryGetValue(value.KeyVersion, out var key))
        {
            throw new CryptographicException($"Encryption key version {value.KeyVersion} is not configured.");
        }

        if (value.Data.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("Encrypted value is truncated.");
        }

        var plaintext = new byte[value.Data.Length - NonceSize - TagSize];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(value.Data.AsSpan(0, NonceSize), value.Data.AsSpan(NonceSize + TagSize), value.Data.AsSpan(NonceSize, TagSize), plaintext,
            Encoding.UTF8.GetBytes(purpose));
        return Encoding.UTF8.GetString(plaintext);
    }

    internal static byte[] DecodeKey(string base64, string name)
    {
        byte[] key;
        try
        {
            key = Convert.FromBase64String(base64);
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException($"{name} is not valid base64.", ex);
        }

        return key.Length == 32 ? key : throw new InvalidOperationException($"{name} must be 32 bytes (256 bits).");
    }
}

/// <summary>HMAC-SHA256 with a secret key: lookups by e-mail without storing it in clear, and IP hashes for the audit log.</summary>
internal sealed class KeyedHasher(IOptions<EncryptionOptions> options)
{
    private readonly byte[] _key = FieldEncryptor.DecodeKey(options.Value.HashKey, "MichiPey:Encryption:HashKey");

    public byte[] HashEmail(string email) => Hash("email:" + email.Trim().ToUpperInvariant());

    public byte[]? HashIp(string? ip) => string.IsNullOrWhiteSpace(ip) ? null : Hash("ip:" + ip.Trim());

    /// <summary>Hash of a device key (installation id or client address), so the raw id is never stored.</summary>
    /// <param name="deviceKey">Device key, for example <c>device:3f2c…</c>.</param>
    /// <returns>HMAC-SHA256.</returns>
    public byte[] HashDevice(string deviceKey)
    {
        ArgumentNullException.ThrowIfNull(deviceKey);
        return Hash("device-key:" + deviceKey);
    }

    private byte[] Hash(string value) => HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(value));
}

/// <summary>
/// Argon2id (OWASP password storage): 64 MiB, 3 iterations, 1 lane, 16-byte salt, 32-byte hash, stored as
/// a PHC string <c>$argon2id$v=19$m=65536,t=3,p=1$salt$hash</c>.
/// </summary>
internal sealed class Argon2idPasswordHasher : IPasswordHasher
{
    private const int MemoryKib = 65536;
    private const int Iterations = 3;
    private const int Lanes = 1;
    private const int SaltSize = 16;
    private const int HashSize = 32;
    private static readonly byte[] DummySalt = new byte[SaltSize];

    public string Hash(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Compute(password, salt, MemoryKib, Iterations, Lanes);
        return string.Create(CultureInfo.InvariantCulture,
            $"$argon2id$v=19$m={MemoryKib},t={Iterations},p={Lanes}${ToB64(salt)}${ToB64(hash)}");
    }

    public bool Verify(string password, string encodedHash)
    {
        ArgumentNullException.ThrowIfNull(password);
        var parts = (encodedHash ?? string.Empty).Split('$');
        if (parts.Length != 6 || parts[1] != "argon2id" || parts[2] != "v=19")
        {
            return false;
        }

        var parameters = parts[3].Split(',').Select(p => p.Split('=')).ToDictionary(p => p[0], p => int.Parse(p[1], CultureInfo.InvariantCulture));
        var salt = FromB64(parts[4]);
        var expected = FromB64(parts[5]);
        var actual = Compute(password, salt, parameters["m"], parameters["t"], parameters["p"], expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    public void VerifyDummy(string password) => Compute(password ?? string.Empty, DummySalt, MemoryKib, Iterations, Lanes);

    private static byte[] Compute(string password, byte[] salt, int memoryKib, int iterations, int lanes, int size = HashSize)
    {
        using var argon = new Argon2id(Encoding.UTF8.GetBytes(password))
        {
            Salt = salt,
            MemorySize = memoryKib,
            Iterations = iterations,
            DegreeOfParallelism = lanes,
        };
        return argon.GetBytes(size);
    }

    private static string ToB64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=');

    private static byte[] FromB64(string value) => Convert.FromBase64String(value.PadRight(value.Length + ((4 - (value.Length % 4)) % 4), '='));
}

/// <summary>Opaque refresh tokens: 32 random bytes in base64url; only their SHA-256 is stored.</summary>
internal sealed class RefreshTokenFactory : IRefreshTokenFactory
{
    public (string Token, byte[] Hash) Create()
    {
        var token = Base64Url(RandomNumberGenerator.GetBytes(32));
        return (token, Hash(token));
    }

    public byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token ?? string.Empty));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
