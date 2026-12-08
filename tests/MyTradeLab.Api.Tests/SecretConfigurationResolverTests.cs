using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Project.DeltaExchange;
using Project.MetaApi;
using Project.Security;
using ProjectAPI.Services;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    [CollectionDefinition("SecretConfigurationEnv", DisableParallelization = true)]
    public class SecretConfigurationEnvCollection
    {
    }

    [Collection("SecretConfigurationEnv")]
    public class SecretConfigurationResolverTests
    {
        private static void WithIsolatedEnv(Action action, params (string Key, string Value)[] overrides)
        {
            string[] trackedVars =
            {
                "MYTRADELAB_AUTH_SIGNING_KEY",
                "DELTA_CREDENTIAL_KEY",
                "METAAPI_CREDENTIAL_KEY",
                "TWELVE_DATA_API_KEY",
                "GEMINI_API_KEY",
                "UNIT_TEST_MISSING_SECRET"
            };

            var originals = new string[trackedVars.Length];
            for (int i = 0; i < trackedVars.Length; i++)
            {
                originals[i] = Environment.GetEnvironmentVariable(trackedVars[i]);
                Environment.SetEnvironmentVariable(trackedVars[i], null);
            }

            try
            {
                if (overrides != null)
                {
                    foreach (var item in overrides)
                    {
                        Environment.SetEnvironmentVariable(item.Key, item.Value);
                    }
                }

                action();
            }
            finally
            {
                for (int i = 0; i < trackedVars.Length; i++)
                {
                    Environment.SetEnvironmentVariable(trackedVars[i], originals[i]);
                }
            }
        }

        private static string EncryptUsingLegacyFormat(
            string plainText,
            string masterSecret,
            string saltSuffix,
            string encDerivationLabel,
            string macDerivationLabel)
        {
            byte[] masterKey;
            using (var sha = SHA256.Create())
            {
                masterKey = sha.ComputeHash(Encoding.UTF8.GetBytes(masterSecret + saltSuffix));
            }

            byte[] encKey;
            byte[] macKey;
            using (var hmac = new HMACSHA256(masterKey))
            {
                encKey = hmac.ComputeHash(Encoding.UTF8.GetBytes(encDerivationLabel));
                macKey = hmac.ComputeHash(Encoding.UTF8.GetBytes(macDerivationLabel));
            }

            byte[] iv = new byte[16];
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

            byte[] payload = new byte[iv.Length + cipherBytes.Length];
            Buffer.BlockCopy(iv, 0, payload, 0, iv.Length);
            Buffer.BlockCopy(cipherBytes, 0, payload, iv.Length, cipherBytes.Length);

            byte[] tag;
            using (var hmac = new HMACSHA256(macKey))
            {
                tag = hmac.ComputeHash(payload);
            }

            byte[] result = new byte[tag.Length + payload.Length];
            Buffer.BlockCopy(tag, 0, result, 0, tag.Length);
            Buffer.BlockCopy(payload, 0, result, tag.Length, payload.Length);

            return Convert.ToBase64String(result);
        }

        [Fact]
        public void GetSecret_EnvironmentVariableTakesPrecedenceOverAppSettings()
        {
            WithIsolatedEnv(() =>
            {
                string resolved = SecretConfigurationResolver.GetSecret("MYTRADELAB_AUTH_SIGNING_KEY", "AuthTokenSigningKey");
                Assert.Equal("EnvOverride_SuperSecureAuthKey_1234567890!", resolved);

                string signingKey = SecretConfigurationResolver.GetAuthTokenSigningKey();
                Assert.Equal("EnvOverride_SuperSecureAuthKey_1234567890!", signingKey);
            }, ("MYTRADELAB_AUTH_SIGNING_KEY", "  EnvOverride_SuperSecureAuthKey_1234567890!  "));
        }

        [Fact]
        public void GetSecret_FallsBackToLocalAppSettings_WhenEnvVarNotSet()
        {
            WithIsolatedEnv(() =>
            {
                // tests/MyTradeLab.Api.Tests/App.config defines AuthTokenSigningKey and DeltaExchangeEncryptionKey
                string authKey = SecretConfigurationResolver.GetAuthTokenSigningKey();
                Assert.False(string.IsNullOrWhiteSpace(authKey));
                Assert.True(authKey.Length >= 32);

                string deltaKey = SecretConfigurationResolver.GetDeltaCredentialKey();
                Assert.False(string.IsNullOrWhiteSpace(deltaKey));
            });
        }

        [Fact]
        public void GetRequiredSecret_ThrowsInvalidOperationException_WhenMissingOrTooShort()
        {
            WithIsolatedEnv(() =>
            {
                Assert.Null(SecretConfigurationResolver.GetSecret("UNIT_TEST_MISSING_SECRET", "MissingAppSettingKey_123"));

                Assert.Throws<InvalidOperationException>(() =>
                    SecretConfigurationResolver.GetRequiredSecret("UNIT_TEST_MISSING_SECRET", "MissingAppSettingKey_123", 32, "Missing test secret"));

                Environment.SetEnvironmentVariable("UNIT_TEST_MISSING_SECRET", "too_short");
                Assert.Throws<InvalidOperationException>(() =>
                    SecretConfigurationResolver.GetRequiredSecret("UNIT_TEST_MISSING_SECRET", "MissingAppSettingKey_123", 32, "Short test secret"));
            });
        }

        [Fact]
        public void MetaApiCredentialKey_RequiresDedicatedKey_DoesNotFallbackToAuthSigningKey()
        {
            WithIsolatedEnv(() =>
            {
                // Auth signing key is set in both env and App.config, but METAAPI_CREDENTIAL_KEY / METAAPI_ENCRYPTION_KEY are unset.
                Assert.Throws<InvalidOperationException>(() => SecretConfigurationResolver.GetMetaApiCredentialKey());
                Assert.Throws<InvalidOperationException>(() => MetaApiCredentialCrypto.Encrypt("InvestorPass#123"));
            }, ("MYTRADELAB_AUTH_SIGNING_KEY", "DedicatedAuthSigningKey_Only_1234567890123456"));
        }

        [Fact]
        public void DeltaCredentialCrypto_EncryptsWithDedicatedKey_AndPreservesLegacyDecryption()
        {
            const string legacyAuthKey = "LegacySharedAuthKey_2026_SecureAuthentication_HMACSHA256";
            const string dedicatedDeltaKey = "DedicatedDeltaCredentialKey_2026_Isolated_HMACSHA256";
            const string wrongDeltaKey = "WrongDedicatedDeltaKey_2026_Isolated_HMACSHA256";
            const string apiSecret = "delta_secret_value_abc_123";

            string legacyCiphertext = EncryptUsingLegacyFormat(
                apiSecret,
                legacyAuthKey,
                "_DeltaExchangeSalt_v1",
                "DELTA_ENCRYPTION_DERIVATION",
                "DELTA_MAC_DERIVATION");

            // 1. Existing ciphertext encrypted with legacy shared key still decrypts when dedicated key is also configured
            WithIsolatedEnv(() =>
            {
                string decryptedLegacy = DeltaExchangeCredentialCrypto.Decrypt(legacyCiphertext);
                Assert.Equal(apiSecret, decryptedLegacy);

                // 2. New encryption uses dedicated DELTA_CREDENTIAL_KEY
                string newCiphertext = DeltaExchangeCredentialCrypto.Encrypt(apiSecret);
                Assert.Equal(apiSecret, DeltaExchangeCredentialCrypto.Decrypt(newCiphertext));

                // 3. Ciphertext encrypted with dedicated key does NOT decrypt under wrong key + legacy auth key
                Environment.SetEnvironmentVariable("DELTA_CREDENTIAL_KEY", wrongDeltaKey);
                Assert.Throws<CryptographicException>(() => DeltaExchangeCredentialCrypto.Decrypt(newCiphertext));
            },
            ("MYTRADELAB_AUTH_SIGNING_KEY", legacyAuthKey),
            ("DELTA_CREDENTIAL_KEY", dedicatedDeltaKey));

            // 4. Existing ciphertext also decrypts when only legacy key is configured
            WithIsolatedEnv(() =>
            {
                string decryptedLegacyOnly = DeltaExchangeCredentialCrypto.Decrypt(legacyCiphertext);
                Assert.Equal(apiSecret, decryptedLegacyOnly);
            }, ("MYTRADELAB_AUTH_SIGNING_KEY", legacyAuthKey));
        }

        [Fact]
        public void MetaApiCredentialCrypto_EncryptsWithDedicatedKey_AndPreservesLegacyDecryption()
        {
            const string legacyAuthKey = "LegacySharedAuthKey_2026_SecureAuthentication_HMACSHA256";
            const string dedicatedMetaKey = "DedicatedMetaApiCredentialKey_2026_Isolated_HMACSHA256";
            const string wrongMetaKey = "WrongDedicatedMetaApiKey_2026_Isolated_HMACSHA256";
            const string investorPassword = "MetaApi_Investor_Password_#2026";

            string legacyCiphertext = EncryptUsingLegacyFormat(
                investorPassword,
                legacyAuthKey,
                "_BrokerCredentialSalt_v1",
                "ENCRYPTION_KEY_DERIVATION",
                "MAC_KEY_DERIVATION");

            // 1. Existing ciphertext encrypted with legacy shared key still decrypts when dedicated key is configured
            WithIsolatedEnv(() =>
            {
                string decryptedLegacy = MetaApiCredentialCrypto.Decrypt(legacyCiphertext);
                Assert.Equal(investorPassword, decryptedLegacy);

                // 2. New encryption uses dedicated METAAPI_CREDENTIAL_KEY
                string newCiphertext = MetaApiCredentialCrypto.Encrypt(investorPassword);
                Assert.Equal(investorPassword, MetaApiCredentialCrypto.Decrypt(newCiphertext));

                // 3. Ciphertext encrypted with dedicated key does NOT decrypt under wrong key + legacy auth key
                Environment.SetEnvironmentVariable("METAAPI_CREDENTIAL_KEY", wrongMetaKey);
                Assert.Throws<CryptographicException>(() => MetaApiCredentialCrypto.Decrypt(newCiphertext));
            },
            ("MYTRADELAB_AUTH_SIGNING_KEY", legacyAuthKey),
            ("METAAPI_CREDENTIAL_KEY", dedicatedMetaKey));

            // 4. Existing ciphertext also decrypts when only legacy key is configured
            WithIsolatedEnv(() =>
            {
                string decryptedLegacyOnly = MetaApiCredentialCrypto.Decrypt(legacyCiphertext);
                Assert.Equal(investorPassword, decryptedLegacyOnly);
            }, ("MYTRADELAB_AUTH_SIGNING_KEY", legacyAuthKey));
        }

        [Fact]
        public async Task TwelveDataResolver_UsesEnvironmentVariable_AndHasNoHardcodedFallback()
        {
            WithIsolatedEnv(() =>
            {
                Assert.Equal("env_twelvedata_test_key", SecretConfigurationResolver.GetTwelveDataApiKey());
                Assert.Equal("env_twelvedata_test_key", MarketDataService.ResolveApiKey());
            }, ("TWELVE_DATA_API_KEY", "  env_twelvedata_test_key  "));

            await WithIsolatedEnvAsync(async () =>
            {
                Assert.Null(SecretConfigurationResolver.GetTwelveDataApiKey());
                Assert.Null(MarketDataService.ResolveApiKey());

                var svc = new MarketDataService();
                var candles = await svc.GetTwelveDataCandlesAsync("XAUUSD", "15min", 10);
                Assert.NotNull(candles);
                Assert.Empty(candles);
            });
        }

        private static async Task WithIsolatedEnvAsync(Func<Task> action)
        {
            string originalTd = Environment.GetEnvironmentVariable("TWELVE_DATA_API_KEY");
            Environment.SetEnvironmentVariable("TWELVE_DATA_API_KEY", null);
            try
            {
                await action();
            }
            finally
            {
                Environment.SetEnvironmentVariable("TWELVE_DATA_API_KEY", originalTd);
            }
        }
    }
}
