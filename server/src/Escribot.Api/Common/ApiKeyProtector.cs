using System.Security.Cryptography;
using System.Text;
using Escribot.Api.Configuration;
using Microsoft.Extensions.Options;

namespace Escribot.Api.Common;

/// <summary>
/// Encrypts the provider API keys users save in Settings with AES-256-GCM. The key is the
/// SHA-256 of <c>App:EncryptionSecret</c>. The stored form is
/// <c>v2.{key id}:{nonce}:{tag}:{ciphertext}</c>: the key id names the secret it was made
/// with, so <c>App:PreviousEncryptionSecret</c> can still read it after a rotation, and the
/// user id and provider are bound in as associated data, so a stored key copied to another
/// account or provider does not decrypt. The original form, <c>{nonce}:{tag}:{ciphertext}</c>
/// without associated data, is always read, and is what is written until
/// <c>App:WriteV2ApiKeys</c> is on (see <see cref="AppOptions.WriteV2ApiKeys"/>), so a release
/// that only reads the original form can still be rolled back to.
/// </summary>
public sealed class ApiKeyProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const string Version = "v2";

    private readonly byte[] _key;
    private readonly string _keyId;
    private readonly byte[]? _previousKey;
    private readonly string? _previousKeyId;

    /// <summary>Whether <see cref="Encrypt"/> writes the v2 form; otherwise the original one.</summary>
    public bool WritesV2 { get; }

    public ApiKeyProtector(IOptions<AppOptions> options)
    {
        WritesV2 = options.Value.WriteV2ApiKeys;
        _key = DeriveKey(options.Value.EncryptionSecret);
        _keyId = KeyId(_key);
        if (options.Value.PreviousEncryptionSecret is { } previous && !string.IsNullOrWhiteSpace(previous))
        {
            _previousKey = DeriveKey(previous);
            _previousKeyId = KeyId(_previousKey);
        }
    }

    public string Encrypt(string plaintext, string userId, string provider)
    {
        var data = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        var encrypted = new byte[data.Length];

        using var aes = new AesGcm(_key, TagSize);
        if (!WritesV2)
        {
            aes.Encrypt(nonce, data, encrypted, tag);
            return $"{Convert.ToBase64String(nonce)}:{Convert.ToBase64String(tag)}:{Convert.ToBase64String(encrypted)}";
        }

        aes.Encrypt(nonce, data, encrypted, tag, AssociatedData(userId, provider));
        return $"{Version}.{_keyId}:{Convert.ToBase64String(nonce)}:{Convert.ToBase64String(tag)}:{Convert.ToBase64String(encrypted)}";
    }

    /// <summary>The saved key, or null when it cannot be read: tampered, or saved for another account or provider.</summary>
    public string? Decrypt(string? payload, string userId, string provider)
    {
        var parts = payload?.Split(':');
        return parts switch
        {
            [var header, var nonce, var tag, var encrypted] when header.StartsWith($"{Version}.", StringComparison.Ordinal)
                => KeyFor(header[(Version.Length + 1)..]) is { } key ? Open(key, nonce, tag, encrypted, AssociatedData(userId, provider)) : null,
            [var nonce, var tag, var encrypted] => Open(_key, nonce, tag, encrypted, null) ?? (_previousKey is { } previous ? Open(previous, nonce, tag, encrypted, null) : null),
            _ => null,
        };
    }

    /// <summary>
    /// Whether a stored value should be saved again: once v2 is written, any value in the
    /// original form or made with the previous secret. Before that, nothing is moved.
    /// </summary>
    public bool NeedsReencryption(string? payload) =>
        WritesV2 && payload is not null && !payload.StartsWith($"{Version}.{_keyId}:", StringComparison.Ordinal);

    public static string? Mask(string? key)
    {
        var trimmed = key?.Trim();
        if (trimmed is null || trimmed.Length < 6)
        {
            return null;
        }

        return trimmed.Length <= 10
            ? $"{trimmed[..3]}••••{trimmed[^2..]}"
            : $"{trimmed[..5]}••••••{trimmed[^4..]}";
    }

    private byte[]? KeyFor(string keyId) =>
        keyId == _keyId ? _key : keyId == _previousKeyId ? _previousKey : null;

    private static string? Open(byte[] key, string nonceText, string tagText, string encryptedText, byte[]? associatedData)
    {
        try
        {
            var nonce = Convert.FromBase64String(nonceText);
            var tag = Convert.FromBase64String(tagText);
            var encrypted = Convert.FromBase64String(encryptedText);
            if (nonce.Length != NonceSize || tag.Length != TagSize)
            {
                return null;
            }

            var data = new byte[encrypted.Length];
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, encrypted, tag, data, associatedData);
            return Encoding.UTF8.GetString(data);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return null;
        }
    }

    private static byte[] DeriveKey(string secret) => SHA256.HashData(Encoding.UTF8.GetBytes(secret.Trim()));

    private static string KeyId(byte[] key) => Convert.ToHexString(SHA256.HashData(key).AsSpan(0, 4)).ToLowerInvariant();

    private static byte[] AssociatedData(string userId, string provider) => Encoding.UTF8.GetBytes($"escribot/api-key/v2\n{userId}\n{provider}");
}
