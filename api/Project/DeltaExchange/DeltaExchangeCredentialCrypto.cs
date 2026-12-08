using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

using Project.Security;

namespace Project.DeltaExchange
{
    /// <summary>
    /// Authenticated Encryption for Delta Exchange API Secrets at rest.
    /// Utilizes AES-256-CBC with PKCS7 padding and HMAC-SHA256 (Encrypt-then-MAC).
    /// Derives distinct encryption and MAC keys from a dedicated environment master key.
    /// Secrets are never logged and never exposed to the frontend.
    /// </summary>
    public static class DeltaExchangeCredentialCrypto
    {
        private const int IvSizeBytes = 16;  // 128 bits
        private const int MacSizeBytes = 32; // 256 bits

        private static byte[] DeriveMasterKey(string masterSecret)
        {
            using (var sha = SHA256.Create())
            {
                return sha.ComputeHash(Encoding.UTF8.GetBytes(masterSecret + "_DeltaExchangeSalt_v1"));
            }
        }

        private static void DeriveSubKeys(string masterSecret, out byte[] encKey, out byte[] macKey)
        {
            byte[] masterKey = DeriveMasterKey(masterSecret);
            using (var hmac = new HMACSHA256(masterKey))
            {
                encKey = hmac.ComputeHash(Encoding.UTF8.GetBytes("DELTA_ENCRYPTION_DERIVATION"));
                macKey = hmac.ComputeHash(Encoding.UTF8.GetBytes("DELTA_MAC_DERIVATION"));
            }
        }

        public static string Encrypt(string plainText)
        {
            if (string.IsNullOrEmpty(plainText))
            {
                return string.Empty;
            }

            // Dedicated DELTA_CREDENTIAL_KEY (or DeltaExchangeEncryptionKey) is strictly required for new encryption.
            string dedicatedSecret = SecretConfigurationResolver.GetDeltaCredentialKey();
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

            // Payload = IV || Ciphertext
            byte[] payload = new byte[iv.Length + cipherBytes.Length];
            Buffer.BlockCopy(iv, 0, payload, 0, iv.Length);
            Buffer.BlockCopy(cipherBytes, 0, payload, iv.Length, cipherBytes.Length);

            byte[] tag;
            using (var hmac = new HMACSHA256(macKey))
            {
                tag = hmac.ComputeHash(payload);
            }

            // Output = Base64( MAC[32] || IV[16] || Ciphertext )
            byte[] result = new byte[tag.Length + payload.Length];
            Buffer.BlockCopy(tag, 0, result, 0, tag.Length);
            Buffer.BlockCopy(payload, 0, result, tag.Length, payload.Length);

            return Convert.ToBase64String(result);
        }

        public static string Decrypt(string cipherText)
        {
            if (string.IsNullOrWhiteSpace(cipherText))
            {
                return string.Empty;
            }

            byte[] raw;
            try
            {
                raw = Convert.FromBase64String(cipherText);
            }
            catch (FormatException)
            {
                throw new CryptographicException("Delta credential cipher text is not valid Base64.");
            }

            if (raw.Length < MacSizeBytes + IvSizeBytes)
            {
                throw new CryptographicException("Delta credential payload is corrupted or truncated.");
            }

            string primarySecret = SecretConfigurationResolver.GetSecret("DELTA_CREDENTIAL_KEY", "DeltaExchangeEncryptionKey");
            string legacySecret = SecretConfigurationResolver.GetSecret("MYTRADELAB_AUTH_SIGNING_KEY", "AuthTokenSigningKey");

            if (string.IsNullOrWhiteSpace(primarySecret) && string.IsNullOrWhiteSpace(legacySecret))
            {
                throw new InvalidOperationException(
                    "CRITICAL CREDENTIAL SECURITY: No decryption key configured. " +
                    "Set environment variable 'DELTA_CREDENTIAL_KEY' (or legacy 'MYTRADELAB_AUTH_SIGNING_KEY' for existing records), " +
                    "or configure 'DeltaExchangeEncryptionKey' / 'AuthTokenSigningKey' in Web.config / secrets.config.");
            }

            if (!string.IsNullOrWhiteSpace(primarySecret) && TryDecryptWithSecret(raw, primarySecret, out string plainText))
            {
                return plainText;
            }

            if (!string.IsNullOrWhiteSpace(legacySecret) &&
                !string.Equals(legacySecret, primarySecret, StringComparison.Ordinal) &&
                TryDecryptWithSecret(raw, legacySecret, out string legacyPlainText))
            {
                return legacyPlainText;
            }

            throw new CryptographicException("Delta credential authentication failed: message authentication code mismatch.");
        }

        private static bool TryDecryptWithSecret(byte[] raw, string masterSecret, out string plainText)
        {
            plainText = null;
            DeriveSubKeys(masterSecret, out byte[] encKey, out byte[] macKey);

            byte[] expectedTag = new byte[MacSizeBytes];
            Buffer.BlockCopy(raw, 0, expectedTag, 0, MacSizeBytes);

            int payloadLen = raw.Length - MacSizeBytes;
            byte[] payload = new byte[payloadLen];
            Buffer.BlockCopy(raw, MacSizeBytes, payload, 0, payloadLen);

            // Constant-time HMAC comparison
            using (var hmac = new HMACSHA256(macKey))
            {
                byte[] actualTag = hmac.ComputeHash(payload);
                int diff = 0;
                for (int i = 0; i < MacSizeBytes; i++)
                {
                    diff |= expectedTag[i] ^ actualTag[i];
                }
                if (diff != 0)
                {
                    return false;
                }
            }

            byte[] iv = new byte[IvSizeBytes];
            Buffer.BlockCopy(payload, 0, iv, 0, IvSizeBytes);

            int cipherLen = payload.Length - IvSizeBytes;
            byte[] cipherBytes = new byte[cipherLen];
            Buffer.BlockCopy(payload, IvSizeBytes, cipherBytes, 0, cipherLen);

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
                using (var reader = new StreamReader(cs, Encoding.UTF8))
                {
                    plainText = reader.ReadToEnd();
                    return true;
                }
            }
        }
    }
}
