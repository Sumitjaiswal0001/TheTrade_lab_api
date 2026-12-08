using System;
using System.Configuration;

namespace Project.MetaApi
{
    /// <summary>
    /// Centralized, secure configuration reader for MetaApi Cloud integration.
    /// Strictly backend-only; never exposes tokens to frontend or logs.
    /// </summary>
    public static class MetaApiConfiguration
    {
        public static string GetToken()
        {
            // 1. Process environment (inherited upon process start, or set in current execution context)
            string token = Environment.GetEnvironmentVariable("METAAPI_TOKEN", EnvironmentVariableTarget.Process);
            if (!string.IsNullOrWhiteSpace(token))
            {
                return token.Trim();
            }

            // 2. User environment (configured via Configure-MetaApiToken.ps1; accessible by IIS Express & developer workstation)
            token = Environment.GetEnvironmentVariable("METAAPI_TOKEN", EnvironmentVariableTarget.User);
            if (!string.IsNullOrWhiteSpace(token))
            {
                return token.Trim();
            }

            // 3. Machine environment (for server-wide / deployed IIS environment or Windows service)
            token = Environment.GetEnvironmentVariable("METAAPI_TOKEN", EnvironmentVariableTarget.Machine);
            if (!string.IsNullOrWhiteSpace(token))
            {
                return token.Trim();
            }

            // 4. Configuration appSettings (including secrets.config fallback)
            token = ConfigurationManager.AppSettings["METAAPI_TOKEN"] ?? ConfigurationManager.AppSettings["MetaApiToken"];
            if (!string.IsNullOrWhiteSpace(token))
            {
                return token.Trim();
            }

            return string.Empty;
        }

        /// <summary>
        /// Validates that a non-empty MetaApi token is configured across Process, User, Machine, or appSettings targets.
        /// Throws an informative exception if missing, without ever logging or exposing secret values.
        /// </summary>
        public static string ValidateTokenOrThrow()
        {
            string token = GetToken();
            if (string.IsNullOrWhiteSpace(token))
            {
                throw new InvalidOperationException("MetaApi authentication token is not configured. Please set the METAAPI_TOKEN environment variable (User, Process, or Machine target) or configuration setting.");
            }
            return token;
        }

        /// <summary>
        /// Checks whether the MetaApi token is present and non-empty.
        /// </summary>
        public static bool IsTokenConfigured()
        {
            return !string.IsNullOrWhiteSpace(GetToken());
        }

        public static string GetProvisioningUrl()
        {
            string url = Environment.GetEnvironmentVariable("METAAPI_PROVISIONING_URL");
            if (string.IsNullOrWhiteSpace(url))
            {
                url = ConfigurationManager.AppSettings["METAAPI_PROVISIONING_URL"] ?? ConfigurationManager.AppSettings["MetaApiProvisioningUrl"];
            }

            if (!string.IsNullOrWhiteSpace(url))
            {
                return url.Trim().TrimEnd('/');
            }

            return "https://mt-provisioning-api-v1.agiliumtrade.agiliumtrade.ai";
        }

        public static string GetClientUrl(string region = null)
        {
            string effectiveRegion = !string.IsNullOrWhiteSpace(region) ? region.Trim() : GetDefaultRegion();

            string url = Environment.GetEnvironmentVariable("METAAPI_CLIENT_URL");
            if (string.IsNullOrWhiteSpace(url))
            {
                url = ConfigurationManager.AppSettings["METAAPI_CLIENT_URL"] ?? ConfigurationManager.AppSettings["MetaApiClientUrl"];
            }

            if (!string.IsNullOrWhiteSpace(url))
            {
                url = url.Trim().TrimEnd('/');
                if (url.Contains("{0}"))
                {
                    return string.Format(url, effectiveRegion);
                }
                return url;
            }

            return $"https://mt-client-api-v1.{effectiveRegion}.agiliumtrade.ai";
        }

        public static string GetDefaultRegion()
        {
            string region = Environment.GetEnvironmentVariable("METAAPI_REGION");
            if (string.IsNullOrWhiteSpace(region))
            {
                region = ConfigurationManager.AppSettings["METAAPI_REGION"] ?? ConfigurationManager.AppSettings["MetaApiRegion"];
            }

            if (!string.IsNullOrWhiteSpace(region))
            {
                return region.Trim().ToLowerInvariant();
            }

            return "new-york";
        }

        public static int GetTimeoutSeconds()
        {
            string timeoutStr = Environment.GetEnvironmentVariable("METAAPI_TIMEOUT");
            if (string.IsNullOrWhiteSpace(timeoutStr))
            {
                timeoutStr = ConfigurationManager.AppSettings["METAAPI_TIMEOUT"] ?? ConfigurationManager.AppSettings["MetaApiTimeout"];
            }

            if (!string.IsNullOrWhiteSpace(timeoutStr) && int.TryParse(timeoutStr, out int val) && val > 0)
            {
                return val;
            }

            return 30; // 30 seconds default
        }

        public static int GetSyncIntervalSeconds()
        {
            string intervalStr = Environment.GetEnvironmentVariable("METAAPI_SYNC_INTERVAL");
            if (string.IsNullOrWhiteSpace(intervalStr))
            {
                intervalStr = ConfigurationManager.AppSettings["METAAPI_SYNC_INTERVAL"] ?? ConfigurationManager.AppSettings["MetaApiSyncInterval"];
            }

            if (!string.IsNullOrWhiteSpace(intervalStr) && int.TryParse(intervalStr, out int val) && val > 0)
            {
                return val;
            }

            return 60; // 60 seconds default
        }

        public static int GetHistoryPageSize()
        {
            string pageSizeStr = Environment.GetEnvironmentVariable("METAAPI_HISTORY_PAGE_SIZE");
            if (string.IsNullOrWhiteSpace(pageSizeStr))
            {
                pageSizeStr = ConfigurationManager.AppSettings["METAAPI_HISTORY_PAGE_SIZE"] ?? ConfigurationManager.AppSettings["MetaApiHistoryPageSize"];
            }

            if (!string.IsNullOrWhiteSpace(pageSizeStr) && int.TryParse(pageSizeStr, out int val) && val > 0 && val <= 1000)
            {
                return val;
            }

            return 500; // 500 items per page default (MetaApi max is 1000)
        }

        /// <summary>
        /// Masks an API token for safe diagnostic logging, showing only prefix and suffix.
        /// </summary>
        public static string MaskSecret(string secret)
        {
            if (string.IsNullOrEmpty(secret)) return "[NOT SET]";
            if (secret.Length <= 8) return "********";
            return secret.Substring(0, 4) + "..." + secret.Substring(secret.Length - 4);
        }
    }
}
