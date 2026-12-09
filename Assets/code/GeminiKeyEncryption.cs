using System;
using System.Security.Cryptography;
using System.Text;

/// <summary>Portable, authenticated encryption for the project-level Gemini key file.</summary>
public static class GeminiKeyEncryption
{
    const int SaltSize = 16;
    const int IvSize = 16;
    const int MacSize = 32;
    const int Iterations = 150000;
    const string Prefix = "GEMINIKEY1:";
    public const string ProductPassphrase = "bladeofquiz";
    const string PassphraseVariable = "GEMINI_KEY_PASSPHRASE";
    static string runtimePassphrase;

    public static void SetPassphrase(string passphrase) { runtimePassphrase = passphrase; }
    public static bool HasEncryptedKeyFile()
    {
        string path = System.IO.Path.GetFullPath(System.IO.Path.Combine(UnityEngine.Application.dataPath, "..", "gemini_key.enc"));
        return System.IO.File.Exists(path);
    }

    public static string Encrypt(string plainText, string passphrase)
    {
        if (string.IsNullOrEmpty(plainText)) throw new ArgumentException("Gemini key is empty.");
        if (string.IsNullOrEmpty(passphrase)) throw new ArgumentException("Passphrase is empty.");
        byte[] salt = RandomBytes(SaltSize), iv = RandomBytes(IvSize), cipher;
        byte[] keys = Derive(passphrase, salt);
        using (Aes aes = Aes.Create())
        {
            aes.KeySize = 256; aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7;
            aes.Key = Slice(keys, 0, 32); aes.IV = iv;
            using (ICryptoTransform encryptor = aes.CreateEncryptor())
                cipher = encryptor.TransformFinalBlock(Encoding.UTF8.GetBytes(plainText.Trim()), 0, Encoding.UTF8.GetByteCount(plainText.Trim()));
        }
        byte[] payload = Join(salt, iv, cipher);
        byte[] mac;
        using (var hmac = new HMACSHA256(Slice(keys, 32, 32))) mac = hmac.ComputeHash(payload);
        return Prefix + Convert.ToBase64String(Join(payload, mac));
    }

    public static string Decrypt(string encoded)
    {
        if (string.IsNullOrWhiteSpace(encoded)) return null;
        encoded = encoded.Trim();
        if (!encoded.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        string passphrase = runtimePassphrase;
        if (string.IsNullOrEmpty(passphrase)) passphrase = Environment.GetEnvironmentVariable(PassphraseVariable);
        if (string.IsNullOrEmpty(passphrase)) passphrase = ProductPassphrase;
        if (string.IsNullOrEmpty(passphrase)) return null;
        byte[] all = Convert.FromBase64String(encoded.Substring(Prefix.Length));
        if (all.Length <= SaltSize + IvSize + MacSize) return null;
        byte[] salt = Slice(all, 0, SaltSize), iv = Slice(all, SaltSize, IvSize);
        byte[] cipher = Slice(all, SaltSize + IvSize, all.Length - SaltSize - IvSize - MacSize);
        byte[] payload = Slice(all, 0, all.Length - MacSize), actualMac = Slice(all, all.Length - MacSize, MacSize);
        byte[] keys = Derive(passphrase, salt), expectedMac;
        using (var hmac = new HMACSHA256(Slice(keys, 32, 32))) expectedMac = hmac.ComputeHash(payload);
        if (!FixedTimeEquals(actualMac, expectedMac)) throw new CryptographicException("Gemini key authentication failed. Check GEMINI_KEY_PASSPHRASE.");
        using (Aes aes = Aes.Create())
        {
            aes.KeySize = 256; aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7;
            aes.Key = Slice(keys, 0, 32); aes.IV = iv;
            using (ICryptoTransform decryptor = aes.CreateDecryptor())
                return Encoding.UTF8.GetString(decryptor.TransformFinalBlock(cipher, 0, cipher.Length)).Trim();
        }
    }

    static byte[] Derive(string passphrase, byte[] salt)
    {
        using (var derive = new Rfc2898DeriveBytes(passphrase, salt, Iterations)) return derive.GetBytes(64);
    }
    static byte[] RandomBytes(int size) { byte[] b = new byte[size]; using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b); return b; }
    static byte[] Slice(byte[] b, int start, int count) { byte[] r = new byte[count]; Buffer.BlockCopy(b, start, r, 0, count); return r; }
    static byte[] Join(byte[] a, byte[] b) { byte[] r = new byte[a.Length + b.Length]; Buffer.BlockCopy(a, 0, r, 0, a.Length); Buffer.BlockCopy(b, 0, r, a.Length, b.Length); return r; }
    static byte[] Join(byte[] a, byte[] b, byte[] c) { return Join(Join(a, b), c); }
    static bool FixedTimeEquals(byte[] a, byte[] b) { if (a.Length != b.Length) return false; int d = 0; for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i]; return d == 0; }
}
