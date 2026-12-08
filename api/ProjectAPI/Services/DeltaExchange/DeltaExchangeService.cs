using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Project;
using Project.DeltaExchange;

namespace ProjectAPI.Services.DeltaExchange
{
    public class DeltaExchangeService : IDeltaExchangeService
    {
        private static readonly HttpClient HttpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(15)
        };

        private static long _serverTimeOffsetSeconds = 0;

        public const string IndiaProductionUrl = "https://api.india.delta.exchange";
        public const string GlobalProductionUrl = "https://api.delta.exchange";
        public const string TestnetUrl = "https://testnet-api.delta.exchange";

        public const string IndiaPublicWsUrl = "wss://public-socket.india.delta.exchange";
        public const string IndiaPrivateWsUrl = "wss://socket.india.delta.exchange";

        public string EnvironmentName { get; }
        public string BaseUrl { get; }

        public DeltaExchangeService(string environment = "IndiaProduction")
        {
            ExecutionGuard.AssertExecutionProhibited();
            EnvironmentName = string.IsNullOrWhiteSpace(environment) ? "IndiaProduction" : environment.Trim();

            switch (EnvironmentName.ToLowerInvariant())
            {
                case "global":
                case "globalproduction":
                    BaseUrl = GlobalProductionUrl;
                    break;
                case "testnet":
                case "demo":
                    BaseUrl = TestnetUrl;
                    break;
                case "india":
                case "indiaproduction":
                default:
                    BaseUrl = IndiaProductionUrl;
                    break;
            }
        }

        public static string ComputeSignature(string secret, string method, string timestamp, string path, string queryString, string body = "")
        {
            if (string.IsNullOrEmpty(secret)) return string.Empty;

            string cleanMethod = (method ?? "GET").Trim().ToUpperInvariant();
            string cleanTimestamp = (timestamp ?? "").Trim();
            string cleanPath = (path ?? "").Trim();
            string cleanQuery = (queryString ?? "").Trim();
            if (!string.IsNullOrEmpty(cleanQuery) && !cleanQuery.StartsWith("?"))
            {
                cleanQuery = "?" + cleanQuery;
            }
            string cleanBody = body ?? "";

            string message = cleanMethod + cleanTimestamp + cleanPath + cleanQuery + cleanBody;
            byte[] secretBytes = Encoding.UTF8.GetBytes(secret.Trim());
            byte[] messageBytes = Encoding.UTF8.GetBytes(message);

            using (var hmac = new HMACSHA256(secretBytes))
            {
                byte[] hash = hmac.ComputeHash(messageBytes);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash)
                {
                    sb.Append(b.ToString("x2"));
                }
                return sb.ToString();
            }
        }

        private static readonly System.Text.RegularExpressions.Regex TickerRegex =
            new System.Text.RegularExpressions.Regex(@"^/v2/tickers/[a-zA-Z0-9_\-\.]+$", System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static readonly System.Text.RegularExpressions.Regex L2OrderBookRegex =
            new System.Text.RegularExpressions.Regex(@"^/v2/l2orderbook/[a-zA-Z0-9_\-\.]+$", System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static readonly HashSet<string> ExactAllowedGetEndpoints = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "/v2/profile",
            "/v2/wallet/balances",
            "/v2/positions",
            "/v2/positions/margined",
            "/v2/orders",
            "/v2/orders/history",
            "/v2/fills",
            "/v2/products",
            "/v2/tickers",
            "/v2/chart/history",
            "/v2/history/candles"
        };

        public static bool IsEndpointAllowed(string path, string method)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string m = (method ?? "").Trim().ToUpperInvariant();
            if (m != "GET") return false;

            string p = path.Trim();
            int qIdx = p.IndexOf('?');
            if (qIdx >= 0) p = p.Substring(0, qIdx);
            p = p.TrimEnd('/');

            if (ExactAllowedGetEndpoints.Contains(p)) return true;
            if (TickerRegex.IsMatch(p)) return true;
            if (L2OrderBookRegex.IsMatch(p)) return true;

            return false;
        }

        public static void EnforceReadOnlyAllowlist(string path, string method)
        {
            string m = (method ?? "GET").Trim().ToUpperInvariant();
            if (m != "GET" || !IsEndpointAllowed(path, m))
            {
                ExecutionGuard.ThrowIfExecutionAttempted($"{m} {path}");
            }
        }

        private async Task<DeltaApiResponse<T>> SendRequestAsync<T>(
            string method,
            string path,
            string queryString = "",
            string apiKey = null,
            string apiSecret = null,
            int maxRetries = 3)
        {
            EnforceReadOnlyAllowlist(path, method);

            string cleanQuery = string.IsNullOrWhiteSpace(queryString) ? "" : (queryString.StartsWith("?") ? queryString : "?" + queryString);
            string fullUrl = BaseUrl + path + cleanQuery;

            int attempt = 0;
            int delayMs = 500;

            while (true)
            {
                attempt++;
                using (var request = new HttpRequestMessage(new HttpMethod(method), fullUrl))
                {
                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                    request.Headers.Add("User-Agent", "MyTradeLab-DeltaSync/1.0");

                    // Private authenticated requests
                    if (!string.IsNullOrWhiteSpace(apiKey) && !string.IsNullOrWhiteSpace(apiSecret))
                    {
                        long currentEpoch = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + _serverTimeOffsetSeconds;
                        string timestamp = currentEpoch.ToString();
                        string signature = ComputeSignature(apiSecret, method, timestamp, path, cleanQuery, "");

                        request.Headers.Add("api-key", apiKey.Trim());
                        request.Headers.Add("timestamp", timestamp);
                        request.Headers.Add("signature", signature);
                    }

                    try
                    {
                        var response = await HttpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead).ConfigureAwait(false);
                        string content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                        // Auto-sync server time offset from HTTP Date header
                        if (response.Headers.Date.HasValue)
                        {
                            _serverTimeOffsetSeconds = response.Headers.Date.Value.ToUnixTimeSeconds() - DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        }

                        // Rate limit handling (HTTP 429 Too Many Requests)
                        if (response.StatusCode == (HttpStatusCode)429)
                        {
                            if (attempt <= maxRetries)
                            {
                                await Task.Delay(delayMs).ConfigureAwait(false);
                                delayMs *= 2;
                                continue;
                            }
                            return new DeltaApiResponse<T>
                            {
                                Success = false,
                                Error = new DeltaApiError
                                {
                                    Code = "RATE_LIMIT_EXCEEDED",
                                    Message = "Delta Exchange rate limit reached (HTTP 429). Please wait before retrying."
                                }
                            };
                        }

                        // Unauthorized / Forbidden
                        if (response.StatusCode == HttpStatusCode.Unauthorized || response.StatusCode == HttpStatusCode.Forbidden)
                        {
                            DeltaApiResponse<T> errorDto = null;
                            try { errorDto = JsonConvert.DeserializeObject<DeltaApiResponse<T>>(content); } catch { }

                            // Self-healing clock drift correction from Delta expired_signature error context
                            if (errorDto?.Error?.Code == "expired_signature" && errorDto.Error.Context != null)
                            {
                                try
                                {
                                    var jobj = Newtonsoft.Json.Linq.JObject.FromObject(errorDto.Error.Context);
                                    if (jobj["server_time"] != null && long.TryParse(jobj["server_time"].ToString(), out long sTime) && sTime > 0)
                                    {
                                        _serverTimeOffsetSeconds = sTime - DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                                        if (attempt <= maxRetries)
                                        {
                                            await Task.Delay(100).ConfigureAwait(false);
                                            continue;
                                        }
                                    }
                                }
                                catch { }
                            }

                            string detailedMsg = errorDto?.Error?.Message ?? errorDto?.Error?.Code;
                            return new DeltaApiResponse<T>
                            {
                                Success = false,
                                Error = new DeltaApiError
                                {
                                    Code = errorDto?.Error?.Code ?? "AUTHENTICATION_FAILED",
                                    Message = !string.IsNullOrWhiteSpace(detailedMsg)
                                        ? $"Delta Exchange: {detailedMsg} (HTTP {(int)response.StatusCode})"
                                        : $"Authentication rejected by Delta Exchange (HTTP {(int)response.StatusCode}). Verify API Key, Secret, and IP whitelist permissions."
                                }
                            };
                        }

                        if (!response.IsSuccessStatusCode)
                        {
                            if (attempt <= maxRetries && (int)response.StatusCode >= 500)
                            {
                                await Task.Delay(delayMs).ConfigureAwait(false);
                                delayMs *= 2;
                                continue;
                            }

                            DeltaApiResponse<T> errorDto = null;
                            try { errorDto = JsonConvert.DeserializeObject<DeltaApiResponse<T>>(content); } catch { }

                            return new DeltaApiResponse<T>
                            {
                                Success = false,
                                Error = errorDto?.Error ?? new DeltaApiError
                                {
                                    Code = response.StatusCode.ToString(),
                                    Message = $"Delta Exchange HTTP Error {(int)response.StatusCode}: {content}"
                                }
                            };
                        }

                        return JsonConvert.DeserializeObject<DeltaApiResponse<T>>(content) ?? new DeltaApiResponse<T>
                        {
                            Success = true
                        };
                    }
                    catch (TaskCanceledException)
                    {
                        if (attempt <= maxRetries)
                        {
                            await Task.Delay(delayMs).ConfigureAwait(false);
                            delayMs *= 2;
                            continue;
                        }
                        return new DeltaApiResponse<T>
                        {
                            Success = false,
                            Error = new DeltaApiError
                            {
                                Code = "TIMEOUT",
                                Message = "Delta Exchange API request timed out."
                            }
                        };
                    }
                    catch (HttpRequestException httpEx)
                    {
                        if (attempt <= maxRetries)
                        {
                            await Task.Delay(delayMs).ConfigureAwait(false);
                            delayMs *= 2;
                            continue;
                        }
                        return new DeltaApiResponse<T>
                        {
                            Success = false,
                            Error = new DeltaApiError
                            {
                                Code = "NETWORK_ERROR",
                                Message = $"Network communication error with Delta Exchange: {httpEx.Message}"
                            }
                        };
                    }
                }
            }
        }

        public async Task<DeltaApiResponse<DeltaProfile>> ValidateConnectionAsync(string apiKey, string apiSecret)
        {
            if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(apiSecret))
            {
                return new DeltaApiResponse<DeltaProfile>
                {
                    Success = false,
                    Error = new DeltaApiError { Code = "INVALID_CREDENTIALS", Message = "API Key and API Secret are required." }
                };
            }

            return await SendRequestAsync<DeltaProfile>("GET", "/v2/profile", "", apiKey, apiSecret).ConfigureAwait(false);
        }

        public async Task<DeltaApiResponse<List<DeltaWalletBalance>>> GetBalancesAsync(string apiKey, string apiSecret)
        {
            return await SendRequestAsync<List<DeltaWalletBalance>>("GET", "/v2/wallet/balances", "", apiKey, apiSecret).ConfigureAwait(false);
        }

        public async Task<DeltaApiResponse<List<DeltaPosition>>> GetPositionsAsync(string apiKey, string apiSecret)
        {
            return await SendRequestAsync<List<DeltaPosition>>("GET", "/v2/positions/margined", "", apiKey, apiSecret).ConfigureAwait(false);
        }

        public async Task<DeltaApiResponse<List<DeltaOrder>>> GetOrdersAsync(
            string apiKey,
            string apiSecret,
            string state = "closed",
            int pageSize = 50,
            string after = null,
            string before = null)
        {
            int safePageSize = Math.Max(1, Math.Min(pageSize, 50)); // Delta enforces maximum 50 for history endpoints
            var queryParams = new List<string> { $"page_size={safePageSize}" };
            if (!string.IsNullOrWhiteSpace(state) && !string.Equals(state, "all", StringComparison.OrdinalIgnoreCase))
            {
                queryParams.Add($"state={state}");
            }
            if (!string.IsNullOrWhiteSpace(after)) queryParams.Add($"after={Uri.EscapeDataString(after)}");
            if (!string.IsNullOrWhiteSpace(before)) queryParams.Add($"before={Uri.EscapeDataString(before)}");

            string query = "?" + string.Join("&", queryParams);
            return await SendRequestAsync<List<DeltaOrder>>("GET", "/v2/orders/history", query, apiKey, apiSecret).ConfigureAwait(false);
        }

        public async Task<DeltaApiResponse<List<DeltaOrder>>> GetActiveOrdersAsync(string apiKey, string apiSecret)
        {
            var combined = await SendRequestAsync<List<DeltaOrder>>("GET", "/v2/orders", "?states=open,pending", apiKey, apiSecret).ConfigureAwait(false);
            if (combined != null && combined.Success && combined.Result != null)
            {
                return combined;
            }

            // Fallback in case endpoint rejects comma-separated states query
            var openResp = await SendRequestAsync<List<DeltaOrder>>("GET", "/v2/orders", "?state=open", apiKey, apiSecret).ConfigureAwait(false);
            var pendingResp = await SendRequestAsync<List<DeltaOrder>>("GET", "/v2/orders", "?state=pending", apiKey, apiSecret).ConfigureAwait(false);

            var merged = new List<DeltaOrder>();
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var list in new[] { openResp?.Result, pendingResp?.Result })
            {
                if (list == null) continue;
                foreach (var o in list)
                {
                    if (!string.IsNullOrWhiteSpace(o.Id) && !seenIds.Add(o.Id)) continue;
                    merged.Add(o);
                }
            }

            if (merged.Count > 0 || (openResp != null && openResp.Success) || (pendingResp != null && pendingResp.Success))
            {
                return new DeltaApiResponse<List<DeltaOrder>>
                {
                    Success = true,
                    Result = merged
                };
            }

            return openResp ?? combined;
        }

        public async Task<DeltaApiResponse<List<DeltaFill>>> GetFillsAsync(
            string apiKey,
            string apiSecret,
            string symbol = null,
            string after = null,
            string before = null,
            int pageSize = 50)
        {
            int safePageSize = Math.Max(1, Math.Min(pageSize, 50)); // Delta enforces maximum 50 for history endpoints
            var queryParams = new List<string> { $"page_size={safePageSize}" };
            if (!string.IsNullOrWhiteSpace(symbol)) queryParams.Add($"symbol={symbol.Trim().ToUpperInvariant()}");
            if (!string.IsNullOrWhiteSpace(after)) queryParams.Add($"after={Uri.EscapeDataString(after)}");
            if (!string.IsNullOrWhiteSpace(before)) queryParams.Add($"before={Uri.EscapeDataString(before)}");

            string query = "?" + string.Join("&", queryParams);
            return await SendRequestAsync<List<DeltaFill>>("GET", "/v2/fills", query, apiKey, apiSecret).ConfigureAwait(false);
        }

        public async Task<DeltaApiResponse<List<DeltaProduct>>> GetProductsAsync()
        {
            return await SendRequestAsync<List<DeltaProduct>>("GET", "/v2/products", "").ConfigureAwait(false);
        }

        public async Task<DeltaApiResponse<DeltaTicker>> GetTickerAsync(string symbol)
        {
            if (string.IsNullOrWhiteSpace(symbol)) return null;
            return await SendRequestAsync<DeltaTicker>("GET", $"/v2/tickers/{symbol.Trim().ToUpperInvariant()}", "").ConfigureAwait(false);
        }

        public async Task<DeltaApiResponse<List<DeltaTicker>>> GetAllTickersAsync()
        {
            return await SendRequestAsync<List<DeltaTicker>>("GET", "/v2/tickers", "").ConfigureAwait(false);
        }

        public async Task<DeltaApiResponse<DeltaL2OrderBook>> GetL2OrderBookAsync(string symbol)
        {
            if (string.IsNullOrWhiteSpace(symbol)) return null;
            return await SendRequestAsync<DeltaL2OrderBook>("GET", $"/v2/l2orderbook/{symbol.Trim().ToUpperInvariant()}", "").ConfigureAwait(false);
        }

        public class DeltaPublicCandleDto
        {
            [JsonProperty("time")]
            public long Time { get; set; }

            [JsonProperty("open")]
            public decimal Open { get; set; }

            [JsonProperty("high")]
            public decimal High { get; set; }

            [JsonProperty("low")]
            public decimal Low { get; set; }

            [JsonProperty("close")]
            public decimal Close { get; set; }

            [JsonProperty("volume")]
            public decimal Volume { get; set; }
        }

        public async Task<DeltaApiResponse<List<DeltaPublicCandleDto>>> GetPublicHistoryCandlesAsync(string symbol, string resolution, long start, long end)
        {
            string cleanSym = (symbol ?? "BTCUSD").Trim().ToUpperInvariant();
            string cleanRes = string.IsNullOrWhiteSpace(resolution) ? "15m" : resolution.Trim().ToLowerInvariant();
            string query = $"?resolution={Uri.EscapeDataString(cleanRes)}&symbol={Uri.EscapeDataString(cleanSym)}&start={start}&end={end}";
            return await SendRequestAsync<List<DeltaPublicCandleDto>>("GET", "/v2/history/candles", query).ConfigureAwait(false);
        }

        public async Task<string> GetCandlesAsync(string symbol, string resolution, long start, long end)
        {
            string cleanSym = (symbol ?? "BTCUSD").Trim().ToUpperInvariant();
            string query = $"?symbol={cleanSym}&resolution={resolution}&start={start}&end={end}";
            var response = await SendRequestAsync<object>("GET", "/v2/chart/history", query).ConfigureAwait(false);
            return JsonConvert.SerializeObject(response);
        }
    }
}
