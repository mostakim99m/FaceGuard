// PBKDF2-HMAC-SHA256 password hashes in the same "pbkdf2$<salt-hex>$<hash-hex>"
// format the Python FaceGuard used, so existing settings keep working.
using System;
using System.Security.Cryptography;
using System.Text;

namespace Suite.Core
{
    public static class PasswordHash
    {
        public const int Iterations = 260_000;

        public static string Hash(string plaintext)
        {
            byte[] salt = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(salt);
            byte[] dk = Pbkdf2(Encoding.UTF8.GetBytes(plaintext ?? ""), salt, Iterations, 32);
            return "pbkdf2$" + ToHex(salt) + "$" + ToHex(dk);
        }

        public static bool Verify(string plaintext, string stored)
        {
            try
            {
                if (string.IsNullOrEmpty(stored)) return false;
                if (!stored.StartsWith("pbkdf2$", StringComparison.Ordinal))
                    return FixedTimeEquals(Encoding.UTF8.GetBytes(plaintext ?? ""), Encoding.UTF8.GetBytes(stored));
                string[] parts = stored.Split('$');
                if (parts.Length != 3) return false;
                byte[] salt = FromHex(parts[1]);
                byte[] want = FromHex(parts[2]);
                byte[] dk = Pbkdf2(Encoding.UTF8.GetBytes(plaintext ?? ""), salt, Iterations, want.Length);
                return FixedTimeEquals(dk, want);
            }
            catch
            {
                return false;
            }
        }

        // ── RDP Locker format: separate hex salt + hex hash, 200 000 iterations ──
        public const int RdpIterations = 200_000;

        public static void HashSplit(string plaintext, out string saltHex, out string hashHex, int iterations = RdpIterations)
        {
            byte[] salt = new byte[16];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(salt);
            saltHex = ToHex(salt);
            hashHex = ToHex(Pbkdf2(Encoding.UTF8.GetBytes(plaintext ?? ""), salt, iterations, 32));
        }

        public static bool VerifySplit(string plaintext, string saltHex, string hashHex, int iterations = RdpIterations)
        {
            try
            {
                if (string.IsNullOrEmpty(saltHex) || string.IsNullOrEmpty(hashHex)) return false;
                byte[] want = FromHex(hashHex);
                byte[] dk = Pbkdf2(Encoding.UTF8.GetBytes(plaintext ?? ""), FromHex(saltHex), iterations, want.Length);
                return FixedTimeEquals(dk, want);
            }
            catch { return false; }
        }

        public static bool IsHashed(string stored) =>
            stored != null && stored.StartsWith("pbkdf2$", StringComparison.Ordinal);

        public static byte[] Pbkdf2(byte[] password, byte[] salt, int iterations, int length)
        {
#if NET
            return Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, length);
#else
            // .NET Framework 4.7.2+: built-in PBKDF2 with SHA-256 (same result as Pbkdf2Manual, faster)
            using (var kdf = new Rfc2898DeriveBytes(password, salt, iterations, HashAlgorithmName.SHA256))
                return kdf.GetBytes(length);
#endif
        }

        // RFC 8018 PBKDF2 with HMAC-SHA256, written out (fallback / reference implementation)
        public static byte[] Pbkdf2Manual(byte[] password, byte[] salt, int iterations, int length)
        {
            using (var hmac = new HMACSHA256(password))
            {
                int blocks = (length + 31) / 32;
                byte[] output = new byte[blocks * 32];
                byte[] intBlock = new byte[4];
                for (int b = 1; b <= blocks; b++)
                {
                    intBlock[0] = (byte)(b >> 24); intBlock[1] = (byte)(b >> 16);
                    intBlock[2] = (byte)(b >> 8); intBlock[3] = (byte)b;
                    byte[] first = new byte[salt.Length + 4];
                    Buffer.BlockCopy(salt, 0, first, 0, salt.Length);
                    Buffer.BlockCopy(intBlock, 0, first, salt.Length, 4);
                    byte[] u = hmac.ComputeHash(first);
                    byte[] t = (byte[])u.Clone();
                    for (int k = 1; k < iterations; k++)
                    {
                        u = hmac.ComputeHash(u);
                        for (int j = 0; j < t.Length; j++) t[j] ^= u[j];
                    }
                    Buffer.BlockCopy(t, 0, output, (b - 1) * 32, 32);
                }
                if (output.Length == length) return output;
                byte[] trimmed = new byte[length];
                Buffer.BlockCopy(output, 0, trimmed, 0, length);
                return trimmed;
            }
        }

        static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            int diff = 0;
            for (int k = 0; k < a.Length; k++) diff |= a[k] ^ b[k];
            return diff == 0;
        }

        public static string ToHex(byte[] data)
        {
            var sb = new StringBuilder(data.Length * 2);
            foreach (byte x in data) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        public static byte[] FromHex(string hex)
        {
            if (hex.Length % 2 != 0) throw new FormatException("Odd hex length");
            byte[] r = new byte[hex.Length / 2];
            for (int k = 0; k < r.Length; k++)
                r[k] = Convert.ToByte(hex.Substring(k * 2, 2), 16);
            return r;
        }
    }
}
