using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Web.Http;
using Newtonsoft.Json;
using Project;
using Project.MetaApi;
using ProjectAPI.Security;
using ProjectAPI.Services.MetaApi;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/MetaApi")]
    public class MetaApiController : ApiController
    {
        private readonly MetaApiAccountService _accountService;
        private readonly MetaApiSyncService _syncService;

        public MetaApiController()
        {
            ExecutionGuard.AssertExecutionProhibited();
            var metaApiService = new MetaApiService();
            _accountService = new MetaApiAccountService(metaApiService);
            _syncService = new MetaApiSyncService(metaApiService);
        }

        public class MetaApiFilterRequestDto
        {
            public int TradingAccountId { get; set; }
            public string Symbol { get; set; }
            public DateTime? StartDate { get; set; }
            public DateTime? EndDate { get; set; }
            public bool ForceInitial { get; set; }
        }

        private T ParseRequest<T>(RequestModel requestModel) where T : class
        {
            if (requestModel == null || string.IsNullOrWhiteSpace(requestModel.request))
            {
                return null;
            }
            string decrypted = CryptoJs.Decrypt(requestModel.request, CryptoJs.key, CryptoJs.iv);
            return JsonConvert.DeserializeObject<T>(decrypted);
        }

        [HttpGet]
        [HttpPost]
        [Route("ValidateToken")]
        public async Task<HttpResponseMessage> ValidateToken()
        {
            try
            {
                bool isConfigured = MetaApiConfiguration.IsTokenConfigured();
                if (!isConfigured)
                {
                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = false,
                        Configured = false,
                        Authenticated = false,
                        Message = "MetaApi authentication token is not configured. Please set the METAAPI_TOKEN environment variable (User, Process, or Machine target) or configuration setting.",
                        StatusCode = 404
                    });
                }

                // Probe MetaApi Cloud provisioning API to verify token authenticity without creating any account
                var metaApiService = new MetaApiService();
                try
                {
                    var accounts = await metaApiService.GetAccountsAsync().ConfigureAwait(false);
                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        Configured = true,
                        Authenticated = true,
                        AccountsCount = accounts != null ? accounts.Count : 0,
                        Message = "MetaApi API token successfully validated and authenticated with MetaApi Cloud.",
                        StatusCode = 200
                    });
                }
                catch (HttpRequestException httpEx)
                {
                    bool isAuthError = httpEx.Message.Contains("401") || httpEx.Message.Contains("403");
                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = false,
                        Configured = true,
                        Authenticated = false,
                        IsAuthFailure = isAuthError,
                        Message = isAuthError
                            ? "MetaApi token was rejected by MetaApi Cloud (HTTP 401/403 Unauthorized). Verify token is active and valid."
                            : $"MetaApi Cloud communication failure: {httpEx.Message}",
                        StatusCode = isAuthError ? 401 : 502
                    });
                }
                catch (Exception ex)
                {
                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = false,
                        Configured = true,
                        Authenticated = false,
                        Message = $"Unexpected error during MetaApi token verification: {ex.Message}",
                        StatusCode = 500
                    });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new
                {
                    Success = false,
                    Message = ex.Message,
                    StatusCode = 500
                });
            }
        }

        [HttpPost]
        [Route("ConnectAccount")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> ConnectAccount(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized caller.", StatusCode = 401 });
                }

                var req = ParseRequest<ConnectAccountRequestDto>(requestModel);
                if (req == null)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Invalid request payload.", StatusCode = 400 });
                }

                var accountDto = await _accountService.ConnectAccountAsync(callerId, req).ConfigureAwait(false);

                // Asynchronously attempt immediate deployment and sync
                Task.Run(async () =>
                {
                    try
                    {
                        await _accountService.DeployAccountAsync(callerId, accountDto.TradingAccountId).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Background auto-deploy error handled via sync status
                    }
                });

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    Success = true,
                    Message = $"MT5 Account #{accountDto.Login} connected successfully. Cloud deployment initiated.",
                    Account = accountDto,
                    StatusCode = 200
                });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("Accounts")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> Accounts(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized caller.", StatusCode = 401 });
                }

                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                var accounts = await _accountService.GetAccountsForUserAsync(callerId, isSuperAdmin).ConfigureAwait(false);

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    Success = true,
                    Accounts = accounts,
                    Count = accounts.Count,
                    StatusCode = 200
                });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Message = ex.Message, StatusCode = 500 });
            }
        }

        [HttpPost]
        [Route("AccountDetails")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> AccountDetails(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized.", StatusCode = 401 });
                }

                var req = ParseRequest<MetaApiFilterRequestDto>(requestModel);
                if (req == null || req.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradingAccountId is required.", StatusCode = 400 });
                }

                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                var details = await _accountService.GetAccountDetailsAsync(callerId, req.TradingAccountId, isSuperAdmin).ConfigureAwait(false);

                if (details == null)
                {
                    return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Trading account not found.", StatusCode = 404 });
                }

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Account = details, StatusCode = 200 });
            }
            catch (UnauthorizedAccessException ex)
            {
                return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = ex.Message, StatusCode = 403 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("ConnectionStatus")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> ConnectionStatus(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized.", StatusCode = 401 });
                }

                var req = ParseRequest<MetaApiFilterRequestDto>(requestModel);
                if (req == null || req.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradingAccountId is required.", StatusCode = 400 });
                }

                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                var status = await _accountService.VerifyConnectionStatusAsync(callerId, req.TradingAccountId, isSuperAdmin).ConfigureAwait(false);

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Status = status, StatusCode = 200 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("DeployAccount")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> DeployAccount(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized.", StatusCode = 401 });
                }

                var req = ParseRequest<MetaApiFilterRequestDto>(requestModel);
                if (req == null || req.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradingAccountId is required.", StatusCode = 400 });
                }

                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                await _accountService.DeployAccountAsync(callerId, req.TradingAccountId, isSuperAdmin).ConfigureAwait(false);

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Message = "Deployment container started.", StatusCode = 200 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("DisconnectAccount")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> DisconnectAccount(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized.", StatusCode = 401 });
                }

                var req = ParseRequest<MetaApiFilterRequestDto>(requestModel);
                if (req == null || req.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradingAccountId is required.", StatusCode = 400 });
                }

                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                await _accountService.DisconnectAccountAsync(callerId, req.TradingAccountId, isSuperAdmin).ConfigureAwait(false);

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Message = "Account disconnected successfully.", StatusCode = 200 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("Sync")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> Sync(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized.", StatusCode = 401 });
                }

                var req = ParseRequest<MetaApiFilterRequestDto>(requestModel);
                if (req == null || req.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradingAccountId is required.", StatusCode = 400 });
                }

                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                var syncResult = await _syncService.SynchronizeAccountAsync(callerId, req.TradingAccountId, req.ForceInitial, isSuperAdmin).ConfigureAwait(false);

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Result = syncResult, StatusCode = 200 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("SyncStatus")]
        [JwtAuthentication]
        public HttpResponseMessage SyncStatus(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized.", StatusCode = 401 });
                }

                var req = ParseRequest<MetaApiFilterRequestDto>(requestModel);
                if (req == null || req.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradingAccountId is required.", StatusCode = 400 });
                }

                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                using (var db = new MyTradeLabContext())
                {
                    var account = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == req.TradingAccountId);
                    if (account == null) return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Account not found." });
                    if (!isSuperAdmin && account.CreatedBy != callerId)
                    {
                        return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied." });
                    }

                    var meta = db.MetaApiAccounts.FirstOrDefault(m => m.TradingAccountId == req.TradingAccountId);
                    var lastHistory = db.SyncHistories
                        .Where(h => h.TradingAccountId == req.TradingAccountId)
                        .OrderByDescending(h => h.StartTimeUtc)
                        .FirstOrDefault();

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        AccountConnectionStatus = account.ConnectionStatus,
                        LastSyncTime = account.LastSyncTimeUtc,
                        SyncStatus = meta?.SyncStatus ?? "IDLE",
                        SyncMessage = meta?.SyncMessage,
                        LastRun = lastHistory != null ? new
                        {
                            lastHistory.SyncType,
                            lastHistory.StartTimeUtc,
                            lastHistory.EndTimeUtc,
                            lastHistory.Status,
                            lastHistory.DealsFetched,
                            lastHistory.OrdersFetched,
                            lastHistory.TradesAggregated,
                            lastHistory.ErrorMessage
                        } : null,
                        StatusCode = 200
                    });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("SyncHistory")]
        [JwtAuthentication]
        public HttpResponseMessage SyncHistory(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized." });

                var req = ParseRequest<MetaApiFilterRequestDto>(requestModel);
                if (req == null || req.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradingAccountId is required." });
                }

                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                using (var db = new MyTradeLabContext())
                {
                    var account = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == req.TradingAccountId);
                    if (account == null) return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Account not found." });
                    if (!isSuperAdmin && account.CreatedBy != callerId) return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied." });

                    var history = db.SyncHistories
                        .Where(h => h.TradingAccountId == req.TradingAccountId)
                        .OrderByDescending(h => h.StartTimeUtc)
                        .Take(50)
                        .ToList();

                    return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, History = history, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("Positions")]
        [JwtAuthentication]
        public HttpResponseMessage Positions(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized." });

                var req = ParseRequest<MetaApiFilterRequestDto>(requestModel);
                if (req == null || req.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradingAccountId is required." });
                }

                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                using (var db = new MyTradeLabContext())
                {
                    var account = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == req.TradingAccountId);
                    if (account == null) return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Account not found." });
                    if (!isSuperAdmin && account.CreatedBy != callerId) return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied." });

                    var positions = db.Mt5Positions
                        .Where(p => p.TradingAccountId == req.TradingAccountId)
                        .OrderByDescending(p => p.OpenTimeUtc)
                        .ToList();

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        Positions = positions,
                        TotalFloatingProfit = positions.Sum(p => p.FloatingProfit),
                        StatusCode = 200
                    });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("Orders")]
        [JwtAuthentication]
        public HttpResponseMessage Orders(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized." });

                var req = ParseRequest<MetaApiFilterRequestDto>(requestModel);
                if (req == null || req.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradingAccountId is required." });
                }

                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                using (var db = new MyTradeLabContext())
                {
                    var account = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == req.TradingAccountId);
                    if (account == null) return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Account not found." });
                    if (!isSuperAdmin && account.CreatedBy != callerId) return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied." });

                    var orders = db.Mt5Orders
                        .Where(o => o.TradingAccountId == req.TradingAccountId)
                        .OrderByDescending(o => o.SetupTimeUtc)
                        .Take(100)
                        .ToList();

                    return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Orders = orders, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("HistoricalDeals")]
        [JwtAuthentication]
        public HttpResponseMessage HistoricalDeals(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized." });

                var req = ParseRequest<MetaApiFilterRequestDto>(requestModel);
                if (req == null || req.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradingAccountId is required." });
                }

                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                using (var db = new MyTradeLabContext())
                {
                    var account = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == req.TradingAccountId);
                    if (account == null) return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Account not found." });
                    if (!isSuperAdmin && account.CreatedBy != callerId) return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied." });

                    var query = db.Mt5Deals.Where(d => d.TradingAccountId == req.TradingAccountId);
                    if (!string.IsNullOrEmpty(req.Symbol)) query = query.Where(d => d.Symbol == req.Symbol);
                    if (req.StartDate.HasValue) query = query.Where(d => d.ExecutionTimeUtc >= req.StartDate.Value);
                    if (req.EndDate.HasValue) query = query.Where(d => d.ExecutionTimeUtc <= req.EndDate.Value);

                    var deals = query.OrderByDescending(d => d.ExecutionTimeUtc).Take(500).ToList();
                    return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Deals = deals, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("ConsolidatedTrades")]
        [JwtAuthentication]
        public HttpResponseMessage ConsolidatedTrades(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized." });

                var req = ParseRequest<MetaApiFilterRequestDto>(requestModel);
                if (req == null || req.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradingAccountId is required." });
                }

                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                using (var db = new MyTradeLabContext())
                {
                    var account = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == req.TradingAccountId);
                    if (account == null) return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Account not found." });
                    if (!isSuperAdmin && account.CreatedBy != callerId) return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied." });

                    var query = db.Trades.Where(t => t.TradingAccountId == req.TradingAccountId && t.Source == "MetaApi");
                    if (!string.IsNullOrEmpty(req.Symbol)) query = query.Where(t => t.Symbol == req.Symbol);
                    if (req.StartDate.HasValue) query = query.Where(t => t.OpenTime >= req.StartDate.Value);
                    if (req.EndDate.HasValue) query = query.Where(t => t.OpenTime <= req.EndDate.Value);

                    var trades = query.OrderByDescending(t => t.OpenTime).ToList();
                    return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Trades = trades, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("TradeDetails")]
        [JwtAuthentication]
        public HttpResponseMessage TradeDetails(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized." });

                var req = ParseRequest<MetaApiFilterRequestDto>(requestModel);
                if (req == null || req.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradingAccountId is required." });
                }

                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                using (var db = new MyTradeLabContext())
                {
                    var account = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == req.TradingAccountId);
                    if (account == null) return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Account not found." });
                    if (!isSuperAdmin && account.CreatedBy != callerId) return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied." });

                    var trade = db.Trades.FirstOrDefault(t => t.TradingAccountId == req.TradingAccountId && t.TradeId == req.TradingAccountId);
                    return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Trade = trade, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("AccountSnapshots")]
        [JwtAuthentication]
        public HttpResponseMessage AccountSnapshots(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized." });

                var req = ParseRequest<MetaApiFilterRequestDto>(requestModel);
                if (req == null || req.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradingAccountId is required." });
                }

                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                using (var db = new MyTradeLabContext())
                {
                    var account = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == req.TradingAccountId);
                    if (account == null) return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Account not found." });
                    if (!isSuperAdmin && account.CreatedBy != callerId) return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied." });

                    var snapshots = db.AccountSnapshots
                        .Where(s => s.TradingAccountId == req.TradingAccountId)
                        .OrderBy(s => s.SnapshotTimeUtc)
                        .ToList();

                    return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Snapshots = snapshots, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("Analytics")]
        [JwtAuthentication]
        public HttpResponseMessage Analytics(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized." });

                var req = ParseRequest<MetaApiFilterRequestDto>(requestModel);
                if (req == null || req.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradingAccountId is required." });
                }

                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                using (var db = new MyTradeLabContext())
                {
                    var account = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == req.TradingAccountId);
                    if (account == null) return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Account not found." });
                    if (!isSuperAdmin && account.CreatedBy != callerId) return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied." });

                    var query = db.Trades.Where(t => t.TradingAccountId == req.TradingAccountId);
                    if (!string.IsNullOrEmpty(req.Symbol)) query = query.Where(t => t.Symbol == req.Symbol);
                    if (req.StartDate.HasValue) query = query.Where(t => t.OpenTime >= req.StartDate.Value);
                    if (req.EndDate.HasValue) query = query.Where(t => t.OpenTime <= req.EndDate.Value);

                    var trades = query.ToList();
                    var snapshots = db.AccountSnapshots.Where(s => s.TradingAccountId == req.TradingAccountId).ToList();

                    var report = MetaApiAnalyticsEngine.GenerateReport(
                        trades,
                        snapshots,
                        account.InitialBalance,
                        account.CurrentBalance,
                        account.CurrentEquity,
                        account.FloatingProfit);

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        Account = new
                        {
                            account.TradingAccountId,
                            account.AccountName,
                            account.AccountNumber,
                            account.Broker,
                            account.ServerName,
                            account.Currency,
                            account.CurrentBalance,
                            account.CurrentEquity,
                            account.Margin,
                            account.FreeMargin,
                            account.FloatingProfit,
                            account.ConnectionStatus
                        },
                        Analytics = report,
                        StatusCode = 200
                    });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }
    }
}
