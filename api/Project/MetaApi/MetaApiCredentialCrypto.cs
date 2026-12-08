using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

using Project.Security;

namespace Project.MetaApi
{
    /// <summary>
    /// Authenticated encryption for sensitive broker investor credentials.
    /// Uses AES-256-CBC + HMAC-SHA256 (Encrypt-then-MAC) with cryptographically random IVs
    /// and a key sourced outside of the database (environment / machine configuration).
    /// </summary>
    public static class MetaApiCredentialCrypto
    {
        private const int KeySizeBytes = 32; // 256 bits
        private const int HmacSizeBytes = 32; // 256 bits
        private const int IvSizeBytes = 16;  // 128 bits

        private static byte[] DeriveMasterKey(string secret)
        {
            using (var sha = SHA256.Create())
            {
                return sha.ComputeHash(Encoding.UTF8.GetBytes(secret + "_BrokerCredentialSalt_v1"));
            }
        }

        private static void DeriveSubKeys(string secret, out byte[] encKey, out byte[] macKey)
        {
            byte[] masterKey = DeriveMasterKey(secret);
            // Derive separate encryption and MAC keys from master key
            using (var hmac = new HMACSHA256(masterKey))
            {
                encKey = hmac.ComputeHash(Encoding.UTF8.GetBytes("ENCRYPTION_KEY_DERIVATION"));
                macKey = hmac.ComputeHash(Encoding.UTF8.GetBytes("MAC_KEY_DERIVATION"));
            }
        }

        public static string Encrypt(string plainText)
        {
            if (string.IsNullOrEmpty(plainText))
            {
                return string.Empty;
            }

            // Dedicated METAAPI_CREDENTIAL_KEY (or METAAPI_ENCRYPTION_KEY) is strictly required for new encryption.
            string dedicatedSecret = SecretConfigurationResolver.GetMetaApiCredentialKey();
            DeriveSubKeys(dedicatedSecret, out byte[] encKey, out byte[] macKey);

            byte[] iv = new byte[IvSizeBytes];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(iv);
            }

            byte[] cipherBytes;
            using (var aes = Aes.Create())
            {
                aes.KeySize = 256;
                aes.BlockSize = 128;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = encKey;
                aes.IV = iv;

                using (var ms = new MemoryStream())
                {
                    using (var cs = new CryptoStream(ms, aes.CreateEncryptor(), CryptoStreamMode.Write))
                    {
                        byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
                        cs.Write(plainBytes, 0, plainBytes.Length);
                        cs.FlushFinalBlock();
                    }
                    cipherBytes = ms.ToArray();
                }
            }

            // Compute HMAC over IV + Ciphertext (Encrypt-then-MAC)
            byte[] payload = new byte[iv.Length + cipherBytes.Length];
            Buffer.BlockCopy(iv, 0, payload, 0, iv.Length);
            Buffer.BlockCopy(cipherBytes, 0, payload, iv.Length, cipherBytes.Length);

            byte[] tag;
            using (var hmac = new HMACSHA256(macKey))
            {
                tag = hmac.ComputeHash(payload);
            }

            // Output format: Base64( tag[32] || iv[16] || ciphertext )
            byte[] result = new byte[tag.Length + payload.Length];
            Buffer.BlockCopy(tag, 0, result, 0, tag.Length);
            Buffer.BlockCopy(payload, 0, result, tag.Length, payload.Length);

            return Convert.ToBase64String(result);
        }

        public static string Decrypt(string cipherText)
        {
            if (string.IsNullOrEmpty(cipherText))
            {
                return string.Empty;
            }

            byte[] allBytes = Convert.FromBase64String(cipherText);
            if (allBytes.Length < (HmacSizeBytes + IvSizeBytes))
            {
                throw new CryptographicException("Invalid ciphertext payload length.");
            }

            string primarySecret = SecretConfigurationResolver.GetSecret("METAAPI_CREDENTIAL_KEY", "METAAPI_ENCRYPTION_KEY");
            string legacySecret = SecretConfigurationResolver.GetSecret("MYTRADELAB_AUTH_SIGNING_KEY", "AuthTokenSigningKey");

            if (string.IsNullOrWhiteSpace(primarySecret) && string.IsNullOrWhiteSpace(legacySecret))
            {
                throw new InvalidOperationException(
                    "CRITICAL CREDENTIAL SECURITY: No decryption master key configured for MetaApi. " +
                    "Set environment variable 'METAAPI_CREDENTIAL_KEY' (or legacy 'MYTRADELAB_AUTH_SIGNING_KEY' for existing records), " +
                    "or configure 'METAAPI_ENCRYPTION_KEY' / 'AuthTokenSigningKey' in Web.config / secrets.config.");
            }

            if (!string.IsNullOrWhiteSpace(primarySecret) && TryDecryptWithSecret(allBytes, primarySecret, out string plainText))
            {
                return plainText;
            }

            if (!string.IsNullOrWhiteSpace(legacySecret) &&
                !string.Equals(legacySecret, primarySecret, StringComparison.Ordinal) &&
                TryDecryptWithSecret(allBytes, legacySecret, out string legacyPlainText))
            {
                return legacyPlainText;
            }

            throw new CryptographicException("Ciphertext authentication tag verification failed. Data has been tampered with or key is incorrect.");
        }

        private static bool TryDecryptWithSecret(byte[] allBytes, string secret, out string plainText)
        {
            plainText = null;
            DeriveSubKeys(secret, out byte[] encKey, out byte[] macKey);

            // Extract tag, iv, and ciphertext
            byte[] expectedTag = new byte[HmacSizeBytes];
            Buffer.BlockCopy(allBytes, 0, expectedTag, 0, HmacSizeBytes);

            int payloadLength = allBytes.Length - HmacSizeBytes;
            byte[] payload = new byte[payloadLength];
            Buffer.BlockCopy(allBytes, HmacSizeBytes, payload, 0, payloadLength);

            // Verify HMAC (Constant-time comparison)
            using (var hmac = new HMACSHA256(macKey))
            {
                byte[] actualTag = hmac.ComputeHash(payload);
                if (!FixedTimeEquals(expectedTag, actualTag))
                {
                    return false;
                }
            }

            byte[] iv = new byte[IvSizeBytes];
            Buffer.BlockCopy(payload, 0, iv, 0, IvSizeBytes);

            int cipherLength = payload.Length - IvSizeBytes;
            byte[] cipherBytes = new byte[cipherLength];
            Buffer.BlockCopy(payload, IvSizeBytes, cipherBytes, 0, cipherLength);

            using (var aes = Aes.Create())
            {
                aes.KeySize = 256;
                aes.BlockSize = 128;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = encKey;
                aes.IV = iv;

                using (var ms = new MemoryStream(cipherBytes))
                using (var cs = new CryptoStream(ms, aes.CreateDecryptor(), CryptoStreamMode.Read))
                using (var sr = new StreamReader(cs, Encoding.UTF8))
                {
                    plainText = sr.ReadToEnd();
                    return true;
                }
            }
        }

        private static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
            {
                return false;
            }
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
            {
                diff |= a[i] ^ b[i];
            }
            return diff == 0;
        }
    }
}
