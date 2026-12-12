using System.Security.Cryptography;
using System.Text;

namespace Copia.Vault;

/// Key hierarchy (identical to the Mac app's VaultCrypto.swift):
///   master password ──PBKDF2-SHA256(600k)──▶ KEK ──AES-GCM──▶ wraps the random 256-bit vault key (VK)
///   VK ──AES-GCM──▶ encrypts the whole item list (and protected snippets)
/// Sealed blobs use CryptoKit's "combined" layout: 12-byte nonce ‖ ciphertext ‖ 16-byte tag.
public static class VaultCrypto
{
    public const int DefaultIterations = 600_000;
    public const int NonceSize = 12;
    public const int TagSize = 16;
    public const int KeySize = 32;

    public static byte[] RandomBytes(int count) => RandomNumberGenerator.GetBytes(count);

    public static byte[] DeriveKey(string password, byte[] salt, int iterations)
    {
        if (iterations <= 0) throw new CryptographicException("Key derivation failed.");
        var pw = Encoding.UTF8.GetBytes(password);
        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(pw, salt, iterations, HashAlgorithmName.SHA256, KeySize);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pw);
        }
    }

    /// AES-256-GCM. Returns nonce ‖ ciphertext ‖ tag.
    public static byte[] Seal(byte[] data, byte[] key, byte[] aad)
    {
        CheckKey(key);
        var combined = new byte[NonceSize + data.Length + TagSize];
        var nonce = combined.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, data, combined.AsSpan(NonceSize, data.Length), combined.AsSpan(NonceSize + data.Length, TagSize), aad);
        return combined;
    }

    /// Opens a combined blob. Throws CryptographicException (AuthenticationTagMismatchException) on a wrong key or tampering.
    public static byte[] Open(byte[] combined, byte[] key, byte[] aad)
    {
        CheckKey(key);
        if (combined.Length < NonceSize + TagSize) throw new CryptographicException("The sealed data is too short.");
        var length = combined.Length - NonceSize - TagSize;
        var plain = new byte[length];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(combined.AsSpan(0, NonceSize), combined.AsSpan(NonceSize, length),
            combined.AsSpan(NonceSize + length, TagSize), plain, aad);
        return plain;
    }

    private static void CheckKey(byte[] key)
    {
        if (key.Length != 16 && key.Length != 24 && key.Length != 32) throw new CryptographicException("Invalid key length.");
    }
}
