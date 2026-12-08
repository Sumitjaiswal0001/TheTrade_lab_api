using System;
using System.Configuration;

namespace Project.Security
{
    /// <summary>
    /// Centralized backward-compatible resolver for application secrets.
    /// Resolution order for each key:
    ///   1. Environment variable (highest priority).
    ///   2. Web.config appSettings key (local dev).
    ///   3. secrets.config external file (merged into appSettings by config system).
    /// No hardcoded fallback secrets are ever returned.
    /// </summary>
    public static class SecretConfigurationResolver
    {
        /// <summary>
        /// Returns the value of a secret by trying environment variable first, then appSettings.
        /// Returns null/empty if not found. Never throws.
        /// </summary>
        public static string GetSecret(string envVarName, string appSettingsKey)
        {
            if (!string.IsNullOrWhiteSpace(envVarName))
            {
                try
                {
                    string env = Environment.GetEnvironmentVariable(envVarName);
                    if (!string.IsNullOrWhiteSpace(env))
                        return env.Trim();
                }
                catch { }
            }

            if (!string.IsNullOrWhiteSpace(appSettingsKey))
            {
                try
                {
                    string cfg = ConfigurationManager.AppSettings[appSettingsKey];
                    if (!string.IsNullOrWhiteSpace(cfg))
                        return cfg.Trim();
                }
                catch { }
            }

            return null;
        }

        /// <summary>
        /// Returns a required secret or throws InvalidOperationException if missing/weak.
        /// minLength applies when the secret is a signing/encryption key.
        /// </summary>
        public static string GetRequiredSecret(string envVarName, string appSettingsKey, int minLength = 0, string description = null)
        {
            string value = GetSecret(envVarName, appSettingsKey);
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException(
                    $"Required secret missing: {description ?? appSettingsKey ?? envVarName}. " +
                    $"Configure environment variable '{envVarName}' or appSettings key '{appSettingsKey}'.");

            if (minLength > 0 && value.Length < minLength)
                throw new InvalidOperationException(
                    $"Required secret too short: {description ?? appSettingsKey ?? envVarName}. " +
                    $"Minimum {minLength} characters required.");

            return value;
        }

        public static string GetAuthTokenSigningKey()
        {
            return GetRequiredSecret("MYTRADELAB_AUTH_SIGNING_KEY", "AuthTokenSigningKey", 32, "Auth token signing key");
        }

        public static string GetDeltaCredentialKey()
        {
            return GetRequiredSecret("DELTA_CREDENTIAL_KEY", "DeltaExchangeEncryptionKey", 0, "Delta credential encryption key");
        }

        public static string GetMetaApiCredentialKey()
        {
            return GetRequiredSecret("METAAPI_CREDENTIAL_KEY", "METAAPI_ENCRYPTION_KEY", 0, "MetaApi credential encryption key");
        }

        public static string GetGeminiApiKey()
        {
            // env first, then config
            string v = GetSecret("GEMINI_API_KEY", "GeminiApiKey");
            // fail-closed only when actually used; return null here to preserve optional behavior
            return v;
        }

        public static string GetTwelveDataApiKey()
        {
            return GetSecret("TWELVE_DATA_API_KEY", "TwelveDataApiKey");
        }
    }
}