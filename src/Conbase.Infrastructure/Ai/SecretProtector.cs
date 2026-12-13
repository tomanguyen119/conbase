using System.Security.Cryptography;
using System.Text;
using Conbase.Application.Ai;
using Conbase.Infrastructure.Security;

namespace Conbase.Infrastructure.Ai;

public sealed class SecretOptions
{
    /// <summary>Base64 of 32 random bytes. When empty, a key is derived from Jwt:SigningKey (rotating that key then requires re-entering provider keys).</summary>
    public string SecretKey { get; set; } = "";
}

/// <summary>AES-256-GCM. Format: "v1:" + base64(nonce[12] | tag[16] | ciphertext).</summary>
public sealed class AesGcmSecretProtector : ISecretProtector
{
    private const string Prefix = "v1:";
    private readonly byte[] _key;

    public AesGcmSecretProtector(SecretOptions options, JwtOptions jwt)
    {
        if (!string.IsNullOrWhiteSpace(options.SecretKey))
        {
            _key = Convert.FromBase64String(options.SecretKey);
            if (_key.Length != 32) throw new InvalidOperationException("Security:SecretKey must be base64 of exactly 32 bytes.");
        }
        else
        {
            if (string.IsNullOrEmpty(jwt.SigningKey)) throw new InvalidOperationException("Security:SecretKey or Jwt:SigningKey is required.");
            _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(jwt.SigningKey), 32,
                info: Encoding.UTF8.GetBytes("conbase:secret-protector:v1"));
        }
    }

    public string Protect(string plain)
    {
        var data = Encoding.UTF8.GetBytes(plain);
        var buffer = new byte[12 + 16 + data.Length];
        var nonce = buffer.AsSpan(0, 12);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_key, 16);
        aes.Encrypt(nonce, data, buffer.AsSpan(28), buffer.AsSpan(12, 16));
        return Prefix + Convert.ToBase64String(buffer);
    }

    public string Unprotect(string protectedValue)
    {
        if (!protectedValue.StartsWith(Prefix, StringComparison.Ordinal)) throw new CryptographicException("Unknown secret format.");
        var buffer = Convert.FromBase64String(protectedValue[Prefix.Length..]);
        if (buffer.Length < 28) throw new CryptographicException("Secret too short.");
        var plain = new byte[buffer.Length - 28];
        using var aes = new AesGcm(_key, 16);
        aes.Decrypt(buffer.AsSpan(0, 12), buffer.AsSpan(28), buffer.AsSpan(12, 16), plain);
        return Encoding.UTF8.GetString(plain);
    }
}
