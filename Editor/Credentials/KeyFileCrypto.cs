using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace UnityAgent
{
    /// <summary>
    /// Passphrase-protected key files (.aikey) for sending the API key to a teammate once.
    /// PBKDF2-SHA256 -> AES-256-CBC + HMAC-SHA256 (encrypt-then-MAC).
    /// </summary>
    public static class KeyFileCrypto
    {
        public const string Extension = "aikey";
        public const int DefaultIterations = 600000;
        public const int MinIterations = 10000;
        public const int MinPassphraseLength = 12;
        const string Kdf = "PBKDF2-SHA256";

        public sealed class WrongPassphraseException : Exception
        {
            public WrongPassphraseException() : base("The passphrase is wrong, or the key file was changed.") { }
        }

        public static string Encrypt(string apiKey, string passphrase, int iterations = DefaultIterations)
        {
            if (string.IsNullOrEmpty(apiKey)) throw new ArgumentException("Key is empty");
            if (string.IsNullOrEmpty(passphrase)) throw new ArgumentException("Passphrase is empty");

            var salt = RandomBytes(16);
            var iv = RandomBytes(16);
            var keys = DeriveKeys(passphrase, salt, iterations);
            var encKey = Slice(keys, 0, 32);
            var macKey = Slice(keys, 32, 32);
            var plain = Encoding.UTF8.GetBytes(apiKey);
            try
            {
                byte[] ct;
                using (var aes = Aes.Create())
                {
                    aes.KeySize = 256;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.Key = encKey;
                    aes.IV = iv;
                    using (var enc = aes.CreateEncryptor())
                        ct = enc.TransformFinalBlock(plain, 0, plain.Length);
                }
                var mac = ComputeMac(macKey, iterations, salt, iv, ct);
                var env = new Dictionary<string, object>
                {
                    ["v"] = 1,
                    ["kdf"] = Kdf,
                    ["iter"] = iterations,
                    ["salt"] = Convert.ToBase64String(salt),
                    ["iv"] = Convert.ToBase64String(iv),
                    ["ct"] = Convert.ToBase64String(ct),
                    ["mac"] = Convert.ToBase64String(mac),
                };
                return Json.Serialize(env, pretty: true);
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
                Array.Clear(keys, 0, keys.Length);
                Array.Clear(encKey, 0, encKey.Length);
                Array.Clear(macKey, 0, macKey.Length);
            }
        }

        /// <summary>Decrypts an envelope. Throws <see cref="WrongPassphraseException"/> or <see cref="FormatException"/>.</summary>
        public static string Decrypt(string envelopeJson, string passphrase)
        {
            if (!Json.TryParse(envelopeJson, out var root) || !(root is Dictionary<string, object>))
                throw new FormatException("This isn't a key file.");
            if (Json.Num(root, "v") != 1 || Json.Str(root, "kdf") != Kdf)
                throw new FormatException("This key file was made by a different version of the tool.");

            var iterD = Json.Num(root, "iter") ?? 0;
            if (iterD < MinIterations || iterD > 10000000) throw new FormatException("This key file is damaged.");
            int iterations = (int)iterD;

            byte[] salt, iv, ct, mac;
            try
            {
                salt = Convert.FromBase64String(Json.Str(root, "salt") ?? "");
                iv = Convert.FromBase64String(Json.Str(root, "iv") ?? "");
                ct = Convert.FromBase64String(Json.Str(root, "ct") ?? "");
                mac = Convert.FromBase64String(Json.Str(root, "mac") ?? "");
            }
            catch (FormatException)
            {
                throw new FormatException("This key file is damaged.");
            }
            if (salt.Length < 8 || iv.Length != 16 || ct.Length == 0 || ct.Length % 16 != 0 || mac.Length != 32)
                throw new FormatException("This key file is damaged.");

            var keys = DeriveKeys(passphrase ?? string.Empty, salt, iterations);
            var encKey = Slice(keys, 0, 32);
            var macKey = Slice(keys, 32, 32);
            try
            {
                var expected = ComputeMac(macKey, iterations, salt, iv, ct);
                if (!FixedTimeEquals(expected, mac)) throw new WrongPassphraseException();

                using (var aes = Aes.Create())
                {
                    aes.KeySize = 256;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.Key = encKey;
                    aes.IV = iv;
                    using (var dec = aes.CreateDecryptor())
                    {
                        var plain = dec.TransformFinalBlock(ct, 0, ct.Length);
                        try { return Encoding.UTF8.GetString(plain); }
                        finally { Array.Clear(plain, 0, plain.Length); }
                    }
                }
            }
            finally
            {
                Array.Clear(keys, 0, keys.Length);
                Array.Clear(encKey, 0, encKey.Length);
                Array.Clear(macKey, 0, macKey.Length);
            }
        }

        public static string DecryptFile(string path, string passphrase) => Decrypt(File.ReadAllText(path, Encoding.UTF8), passphrase);

        static byte[] DeriveKeys(string passphrase, byte[] salt, int iterations)
        {
            using (var kdf = new Rfc2898DeriveBytes(passphrase, salt, iterations, HashAlgorithmName.SHA256))
                return kdf.GetBytes(64);
        }

        // The MAC covers every parameter that influences decryption, not just the ciphertext.
        static byte[] ComputeMac(byte[] macKey, int iterations, byte[] salt, byte[] iv, byte[] ct)
        {
            using (var hmac = new HMACSHA256(macKey))
            using (var ms = new MemoryStream())
            {
                var header = Encoding.ASCII.GetBytes("v1|" + Kdf + "|" + iterations + "|");
                ms.Write(header, 0, header.Length);
                ms.Write(salt, 0, salt.Length);
                ms.Write(iv, 0, iv.Length);
                ms.Write(ct, 0, ct.Length);
                return hmac.ComputeHash(ms.ToArray());
            }
        }

        public static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        static byte[] RandomBytes(int n)
        {
            var b = new byte[n];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            return b;
        }

        static byte[] Slice(byte[] src, int offset, int count)
        {
            var r = new byte[count];
            Buffer.BlockCopy(src, offset, r, 0, count);
            return r;
        }
    }
}
