using System;
using System.Security.Cryptography;
using System.Text;

namespace Project.Security
{
    public static class PasswordSecurityService
    {
        public const int SaltByteSize = 16;
        public const int HashByteSize = 32;
        public const int Pbkdf2Iterations = 100000;
        public const int MinAllowedIterations = 1000;
        public const int MaxAllowedIterations = 500000;
        public const string Sha256Prefix = "$pbkdf2-sha256$";
        public const string Sha1Prefix = "$pbkdf2-sha1$";

        public static string HashPassword(string password)
        {
            if (string.IsNullOrEmpty(password))
                return string.Empty;

            byte[] salt = new byte[SaltByteSize];
            using (var rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(salt);
            }

            using (var pbkdf2 = new Rfc2898DeriveBytes(password, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256))
            {
                byte[] hash = pbkdf2.GetBytes(HashByteSize);
                return $"{Sha256Prefix}i={Pbkdf2Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
            }
        }

        public static bool VerifyPassword(string storedPassword, string providedPassword)
        {
            if (string.IsNullOrEmpty(storedPassword) || string.IsNullOrEmpty(providedPassword))
                return false;

            if (storedPassword.StartsWith("$pbkdf2"))
            {
                try
                {
                    var parts = storedPassword.Split('$');
                    if (parts.Length != 5)
                        return false;

                    string algorithmLabel = parts[1];
                    if (!parts[2].StartsWith("i=") || !int.TryParse(parts[2].Substring(2), out int iterations))
                        return false;

                    // Reject malformed or unreasonable iteration counts safely (DoS defense)
                    if (iterations < MinAllowedIterations || iterations > MaxAllowedIterations)
                        return false;

                    byte[] salt;
                    byte[] expectedHash;
                    try
                    {
                        salt = Convert.FromBase64String(parts[3]);
                        expectedHash = Convert.FromBase64String(parts[4]);
                    }
                    catch
                    {
                        return false;
                    }

                    if (salt.Length < 8 || salt.Length > 64 || expectedHash.Length < 16 || expectedHash.Length > 64)
                        return false;

                    if (algorithmLabel.Equals("pbkdf2-sha256", StringComparison.OrdinalIgnoreCase))
                    {
                        using (var pbkdf2 = new Rfc2898DeriveBytes(providedPassword, salt, iterations, HashAlgorithmName.SHA256))
                        {
                            byte[] actualHash = pbkdf2.GetBytes(expectedHash.Length);
                            return FixedTimeEquals(expectedHash, actualHash);
                        }
                    }
                    else if (algorithmLabel.Equals("pbkdf2-sha1", StringComparison.OrdinalIgnoreCase))
                    {
                        using (var pbkdf2 = new Rfc2898DeriveBytes(providedPassword, salt, iterations, HashAlgorithmName.SHA1))
                        {
                            byte[] actualHash = pbkdf2.GetBytes(expectedHash.Length);
                            return FixedTimeEquals(expectedHash, actualHash);
                        }
                    }

                    return false;
                }
                catch
                {
                    return false;
                }
            }

            // Safe backward compatibility: Constant-time comparison for legacy plaintext passwords
            byte[] storedBytes = Encoding.UTF8.GetBytes(storedPassword);
            byte[] providedBytes = Encoding.UTF8.GetBytes(providedPassword);
            return FixedTimeEquals(storedBytes, providedBytes);
        }

        public static bool IsLegacyPlaintext(string storedPassword)
        {
            if (string.IsNullOrEmpty(storedPassword))
                return false;
            return !storedPassword.StartsWith("$pbkdf2");
        }

        private static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null)
                return false;

            int diff = a.Length ^ b.Length;
            int minLength = Math.Min(a.Length, b.Length);
            for (int i = 0; i < minLength; i++)
            {
                diff |= (a[i] ^ b[i]);
            }
            return diff == 0;
        }
    }
}
