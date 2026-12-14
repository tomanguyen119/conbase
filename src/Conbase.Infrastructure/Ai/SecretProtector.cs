using System.Security.Cryptography;
using System.Text;
using Conbase.Application.Ai;
using Conbase.Infrastructure.Security;

namespace Conbase.Infrastructure.Ai;

public sealed class SecretOptions
{
    /// <summary>Base64 of 32 random bytes. When empty, a key is derived from Jwt:SigningKey (rotating that key then requires re-entering provider keys).</summary>
    public string SecretKey { get; set; } = "";

    /// <summary>
    /// Key rotation: earlier values of <see cref="SecretKey"/> (base64, 32 bytes). They only DECRYPT; everything is encrypted with
    /// the current key. Run <c>--rotate-secrets</c> once to re-encrypt stored values, then remove the old keys.
    /// </summary>
    public string[] PreviousSecretKeys { get; set; } = [];
}

/// <summary>
/// AES-256-GCM. Format: "v1:" + base64(nonce[12] | tag[16] | ciphertext). Holds a key ring: the current key encrypts,
/// the current and previous keys decrypt (the GCM tag tells a wrong key apart), so keys can be rotated without downtime.
/// </summary>
public sealed class AesGcmSecretProtector : ISecretProtector
{
    private const string Prefix = "v1:";
    private readonly byte[][] _keys; // [0] = current

    public AesGcmSecretProtector(SecretOptions options, JwtOptions jwt)
    {
        var keys = new List<byte[]>();
        if (!string.IsNullOrWhiteSpace(options.SecretKey))
            keys.Add(Decode(options.SecretKey, "Security:SecretKey"));
        else
        {
            if (string.IsNullOrEmpty(jwt.SigningKey)) throw new InvalidOperationException("Security:SecretKey or Jwt:SigningKey is required.");
            keys.Add(Derive(jwt.SigningKey));
        }
        keys.AddRange(options.PreviousSecretKeys.Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => Decode(k, "Security:PreviousSecretKeys")));
        // values written while no separate key was configured stay readable after a dedicated key is introduced or the JWT key rotates
        foreach (var jk in new[] { jwt.SigningKey }.Concat(jwt.PreviousSigningKeys).Where(k => !string.IsNullOrEmpty(k))) keys.Add(Derive(jk));
        _keys = keys.DistinctBy(Convert.ToBase64String).ToArray();
    }

    private static byte[] Decode(string b64, string name)
    {
        var key = Convert.FromBase64String(b64);
        if (key.Length != 32) throw new InvalidOperationException($"{name} must be base64 of exactly 32 bytes.");
        return key;
    }

    private static byte[] Derive(string signingKey) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(signingKey), 32, info: Encoding.UTF8.GetBytes("conbase:secret-protector:v1"));

    public string Protect(string plain)
    {
        var data = Encoding.UTF8.GetBytes(plain);
        var buffer = new byte[12 + 16 + data.Length];
        var nonce = buffer.AsSpan(0, 12);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_keys[0], 16);
        aes.Encrypt(nonce, data, buffer.AsSpan(28), buffer.AsSpan(12, 16));
        return Prefix + Convert.ToBase64String(buffer);
    }

    public string Unprotect(string protectedValue) => Open(protectedValue).Plain;

    /// <summary>Decrypts with the key ring; <c>Current</c> is false when an older key was needed (the value should be re-encrypted).</summary>
    public (string Plain, bool Current) Open(string protectedValue)
    {
        if (!protectedValue.StartsWith(Prefix, StringComparison.Ordinal)) throw new CryptographicException("Unknown secret format.");
        var buffer = Convert.FromBase64String(protectedValue[Prefix.Length..]);
        if (buffer.Length < 28) throw new CryptographicException("Secret too short.");
        var plain = new byte[buffer.Length - 28];
        for (var i = 0; i < _keys.Length; i++)
        {
            try
            {
                using var aes = new AesGcm(_keys[i], 16);
                aes.Decrypt(buffer.AsSpan(0, 12), buffer.AsSpan(28), buffer.AsSpan(12, 16), plain);
                return (Encoding.UTF8.GetString(plain), i == 0);
            }
            catch (AuthenticationTagMismatchException) { /* not this key – try the next one */ }
        }
        throw new CryptographicException("The secret cannot be decrypted with the configured keys.");
    }
}
