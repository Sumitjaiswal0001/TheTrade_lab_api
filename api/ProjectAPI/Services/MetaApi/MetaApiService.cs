using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Project;
using Project.MetaApi;

namespace ProjectAPI.Services.MetaApi
{
    public class MetaApiService : IMetaApiService
    {
        private static readonly HttpClient HttpClient = new HttpClient();
        private readonly string _tokenOverride;

        static MetaApiService()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        public MetaApiService(string tokenOverride = null)
        {
            _tokenOverride = tokenOverride;
        }

        private string GetToken()
        {
            if (!string.IsNullOrWhiteSpace(_tokenOverride))
            {
                return _tokenOverride.Trim();
            }
            return MetaApiConfiguration.ValidateTokenOrThrow();
        }

        private HttpRequestMessage CreateRequest(HttpMethod method, string url)
        {
            ExecutionGuard.AssertExecutionProhibited();

            var request = new HttpRequestMessage(method, url);
            request.Headers.Add("auth-token", GetToken());
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            return request;
        }

        private async Task<string> SendWithRetryAsync(Func<HttpRequestMessage> requestFactory, int maxRetries = 3)
        {
            int delayMs = 1000;
            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                using (var req = requestFactory())
                {
                    HttpResponseMessage response = null;
                    try
                    {
                        response = await HttpClient.SendAsync(req).ConfigureAwait(false);

                        if (response.IsSuccessStatusCode)
                        {
                            return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        }

                        // Rate limit handling (HTTP 429) or transient server errors
                        if ((int)response.StatusCode == 429 || (int)response.StatusCode >= 500)
                        {
                            if (attempt == maxRetries)
                            {
                                string errorBody = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                                throw new HttpRequestException($"MetaApi request failed with status {(int)response.StatusCode} after {maxRetries} attempts: {SanitizeError(errorBody)}");
                            }

                            // Read Retry-After header if present
                            if (response.Headers.RetryAfter != null && response.Headers.RetryAfter.Delta.HasValue)
                            {
                                delayMs = (int)response.Headers.RetryAfter.Delta.Value.TotalMilliseconds;
                            }
                        }
                        else
                        {
                            string errContent = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                            throw new HttpRequestException($"MetaApi request returned error status {(int)response.StatusCode}: {SanitizeError(errContent)}");
                        }
                    }
                    catch (HttpRequestException)
                    {
                        if (attempt == maxRetries) throw;
                    }
                    catch (TaskCanceledException ex)
                    {
                        if (attempt == maxRetries)
                        {
                            throw new TimeoutException("MetaApi request timed out after multiple retry attempts.", ex);
                        }
                    }
                    finally
                    {
                        response?.Dispose();
                    }
                }

                await Task.Delay(delayMs).ConfigureAwait(false);
                delayMs *= 2; // Exponential backoff
            }

            throw new TimeoutException("MetaApi service request timed out.");
        }

        private string SanitizeError(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "No additional error information provided.";
            // Strip any tokens or authorization values that might appear in error bodies
            string sanitized = raw;
            string token = MetaApiConfiguration.GetToken();
            if (!string.IsNullOrEmpty(token) && token.Length > 6)
            {
                sanitized = sanitized.Replace(token, "[REDACTED]");
            }
            return sanitized.Length > 500 ? sanitized.Substring(0, 500) + "..." : sanitized;
        }

        // Provisioning API
        public async Task<MetaApiAccountResponse> CreateAccountAsync(MetaApiCreateAccountRequest request)
        {
            string url = $"{MetaApiConfiguration.GetProvisioningUrl()}/users/current/accounts";
            string payload = JsonConvert.SerializeObject(request);

            string responseJson = await SendWithRetryAsync(() =>
            {
                var req = CreateRequest(HttpMethod.Post, url);
                req.Content = new StringContent(payload, Encoding.UTF8, "application/json");
                return req;
            });

            return JsonConvert.DeserializeObject<MetaApiAccountResponse>(responseJson);
        }

        public async Task<MetaApiAccountResponse> GetAccountAsync(string accountId)
        {
            if (string.IsNullOrWhiteSpace(accountId)) throw new ArgumentNullException(nameof(accountId));
            string url = $"{MetaApiConfiguration.GetProvisioningUrl()}/users/current/accounts/{Uri.EscapeDataString(accountId)}";

            string responseJson = await SendWithRetryAsync(() => CreateRequest(HttpMethod.Get, url));
            return JsonConvert.DeserializeObject<MetaApiAccountResponse>(responseJson);
        }

        public async Task<List<MetaApiAccountResponse>> GetAccountsAsync()
        {
            string url = $"{MetaApiConfiguration.GetProvisioningUrl()}/users/current/accounts?limit=1000";

            string responseJson = await SendWithRetryAsync(() => CreateRequest(HttpMethod.Get, url));
            return JsonConvert.DeserializeObject<List<MetaApiAccountResponse>>(responseJson) ?? new List<MetaApiAccountResponse>();
        }

        public async Task DeployAccountAsync(string accountId)
        {
            if (string.IsNullOrWhiteSpace(accountId)) throw new ArgumentNullException(nameof(accountId));
            string url = $"{MetaApiConfiguration.GetProvisioningUrl()}/users/current/accounts/{Uri.EscapeDataString(accountId)}/deploy";

            await SendWithRetryAsync(() =>
            {
                var req = CreateRequest(HttpMethod.Post, url);
                req.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                return req;
            });
        }

        public async Task UndeployAccountAsync(string accountId)
        {
            if (string.IsNullOrWhiteSpace(accountId)) throw new ArgumentNullException(nameof(accountId));
            string url = $"{MetaApiConfiguration.GetProvisioningUrl()}/users/current/accounts/{Uri.EscapeDataString(accountId)}/undeploy";

            await SendWithRetryAsync(() =>
            {
                var req = CreateRequest(HttpMethod.Post, url);
                req.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                return req;
            });
        }

        // Client API
        public async Task<MetaApiAccountInformation> GetAccountInformationAsync(string accountId, string region = null)
        {
            if (string.IsNullOrWhiteSpace(accountId)) throw new ArgumentNullException(nameof(accountId));
            string baseUrl = MetaApiConfiguration.GetClientUrl(region);
            string url = $"{baseUrl}/users/current/accounts/{Uri.EscapeDataString(accountId)}/account-information";

            string responseJson = await SendWithRetryAsync(() => CreateRequest(HttpMethod.Get, url));
            return JsonConvert.DeserializeObject<MetaApiAccountInformation>(responseJson);
        }

        public async Task<List<MetaApiPositionDto>> GetPositionsAsync(string accountId, string region = null)
        {
            if (string.IsNullOrWhiteSpace(accountId)) throw new ArgumentNullException(nameof(accountId));
            string baseUrl = MetaApiConfiguration.GetClientUrl(region);
            string url = $"{baseUrl}/users/current/accounts/{Uri.EscapeDataString(accountId)}/positions";

            string responseJson = await SendWithRetryAsync(() => CreateRequest(HttpMethod.Get, url));
            return JsonConvert.DeserializeObject<List<MetaApiPositionDto>>(responseJson) ?? new List<MetaApiPositionDto>();
        }

        public async Task<List<MetaApiOrderDto>> GetOrdersAsync(string accountId, string region = null)
        {
            if (string.IsNullOrWhiteSpace(accountId)) throw new ArgumentNullException(nameof(accountId));
            string baseUrl = MetaApiConfiguration.GetClientUrl(region);
            string url = $"{baseUrl}/users/current/accounts/{Uri.EscapeDataString(accountId)}/orders";

            string responseJson = await SendWithRetryAsync(() => CreateRequest(HttpMethod.Get, url));
            return JsonConvert.DeserializeObject<List<MetaApiOrderDto>>(responseJson) ?? new List<MetaApiOrderDto>();
        }

        public async Task<List<MetaApiDealDto>> GetHistoricalDealsAsync(
            string accountId,
            string region,
            DateTime startTimeUtc,
            DateTime endTimeUtc,
            int offset = 0,
            int limit = 500)
        {
            if (string.IsNullOrWhiteSpace(accountId)) throw new ArgumentNullException(nameof(accountId));
            string baseUrl = MetaApiConfiguration.GetClientUrl(region);

            string startIso = startTimeUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
            string endIso = endTimeUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

            string url = $"{baseUrl}/users/current/accounts/{Uri.EscapeDataString(accountId)}/history-deals/time/{startIso}/{endIso}?offset={offset}&limit={limit}";

            string responseJson = await SendWithRetryAsync(() => CreateRequest(HttpMethod.Get, url));
            return JsonConvert.DeserializeObject<List<MetaApiDealDto>>(responseJson) ?? new List<MetaApiDealDto>();
        }

        public async Task<List<MetaApiOrderDto>> GetHistoricalOrdersAsync(
            string accountId,
            string region,
            DateTime startTimeUtc,
            DateTime endTimeUtc,
            int offset = 0,
            int limit = 500)
        {
            if (string.IsNullOrWhiteSpace(accountId)) throw new ArgumentNullException(nameof(accountId));
            string baseUrl = MetaApiConfiguration.GetClientUrl(region);

            string startIso = startTimeUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
            string endIso = endTimeUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

            string url = $"{baseUrl}/users/current/accounts/{Uri.EscapeDataString(accountId)}/history-orders/time/{startIso}/{endIso}?offset={offset}&limit={limit}";

            string responseJson = await SendWithRetryAsync(() => CreateRequest(HttpMethod.Get, url));
            return JsonConvert.DeserializeObject<List<MetaApiOrderDto>>(responseJson) ?? new List<MetaApiOrderDto>();
        }
    }
}
