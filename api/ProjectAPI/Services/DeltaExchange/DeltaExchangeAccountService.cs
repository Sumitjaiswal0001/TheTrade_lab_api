using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Project;
using Project.DeltaExchange;

namespace ProjectAPI.Services.DeltaExchange
{
    public class DeltaExchangeConnectRequest
    {
        public string AccountName { get; set; }
        public string ApiKey { get; set; }
        public string ApiSecret { get; set; }
        public string Environment { get; set; } // "IndiaProduction", "GlobalProduction", "Testnet"
        public string Currency { get; set; } = "INR";
        public decimal InitialBalance { get; set; } = 0m;
    }

    public class DeltaExchangeAccountSummaryDto
    {
        public int DeltaExchangeAccountId { get; set; }
        public int TradingAccountId { get; set; }
        public string AccountName { get; set; }
        public string ApiKeyMasked { get; set; }
        public string Environment { get; set; }
        public string BaseUrl { get; set; }
        public string DeltaUserId { get; set; }
        public string ConnectionStatus { get; set; }
        public DateTime? LastSyncTimeUtc { get; set; }
        public string SyncStatus { get; set; }
        public string SyncMessage { get; set; }
        public decimal CurrentBalance { get; set; }
        public decimal CurrentEquity { get; set; }
        public decimal FloatingProfit { get; set; }
        public string Currency { get; set; }
    }

    public class DeltaExchangeAccountService
    {
        private readonly Func<string, IDeltaExchangeService> _serviceFactory;

        public DeltaExchangeAccountService(Func<string, IDeltaExchangeService> serviceFactory = null)
        {
            ExecutionGuard.AssertExecutionProhibited();
            _serviceFactory = serviceFactory ?? (env => new DeltaExchangeService(env));
        }

        public async Task<DeltaExchangeAccountSummaryDto> ConnectAccountAsync(int staffLoginId, DeltaExchangeConnectRequest request, bool isSuperAdmin = false)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (string.IsNullOrWhiteSpace(request.ApiKey)) throw new ArgumentException("API Key is required.");
            if (string.IsNullOrWhiteSpace(request.ApiSecret)) throw new ArgumentException("API Secret is required.");

            string env = string.IsNullOrWhiteSpace(request.Environment) ? "IndiaProduction" : request.Environment.Trim();
            var deltaService = _serviceFactory(env);

            // 1. Validate credentials with Delta Exchange
            var valResult = await deltaService.ValidateConnectionAsync(request.ApiKey.Trim(), request.ApiSecret.Trim()).ConfigureAwait(false);
            if (!valResult.Success || valResult.Result == null)
            {
                string errMsg = valResult.Error?.Message ?? "Delta Exchange credentials validation failed. Please check your API Key and Secret.";
                throw new InvalidOperationException(errMsg);
            }

            string deltaUserId = !string.IsNullOrEmpty(valResult.Result.Id) ? valResult.Result.Id : null;
            string encryptedSecret = DeltaExchangeCredentialCrypto.Encrypt(request.ApiSecret.Trim());

            using (var db = new MyTradeLabContext())
            {
                // Check if account with same API key already exists for this user
                var existing = db.DeltaExchangeAccounts.FirstOrDefault(a => a.ApiKey == request.ApiKey.Trim() && a.StaffLoginId == staffLoginId);
                if (existing != null)
                {
                    existing.AccountName = string.IsNullOrWhiteSpace(request.AccountName) ? existing.AccountName : request.AccountName.Trim();
                    existing.EncryptedApiSecret = encryptedSecret;
                    existing.Environment = env;
                    existing.BaseUrl = deltaService.BaseUrl;
                    existing.DeltaUserId = deltaUserId;
                    existing.ConnectionStatus = "CONNECTED";
                    existing.UpdatedDateUtc = DateTime.UtcNow;

                    var masterAcc = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == existing.TradingAccountId);
                    if (masterAcc != null)
                    {
                        masterAcc.AccountName = existing.AccountName;
                        masterAcc.ConnectionStatus = "CONNECTED";
                        masterAcc.UpdatedDate = DateTime.UtcNow;
                    }

                    db.SaveChanges();
                    return MapToSummary(existing, masterAcc);
                }

                // 2. Create Master TradingAccount
                string cleanAccountName = string.IsNullOrWhiteSpace(request.AccountName)
                    ? $"Delta Exchange ({env})"
                    : request.AccountName.Trim();

                string currency = string.IsNullOrWhiteSpace(request.Currency)
                    ? (env.IndexOf("India", StringComparison.OrdinalIgnoreCase) >= 0 ? "INR" : "USDT")
                    : request.Currency.Trim().ToUpperInvariant();

                var tradingAccount = new TradingAccount
                {
                    AccountName = cleanAccountName,
                    Broker = env.IndexOf("India", StringComparison.OrdinalIgnoreCase) >= 0 ? "Delta Exchange India" : "Delta Exchange",
                    AccountNumber = deltaUserId ?? request.ApiKey.Substring(0, Math.Min(12, request.ApiKey.Length)),
                    ServerName = env,
                    AccountType = 1, // Live
                    InitialBalance = request.InitialBalance,
                    CurrentBalance = request.InitialBalance,
                    CurrentEquity = request.InitialBalance,
                    Currency = currency,
                    Status = (byte)Status.Active,
                    Provider = "DeltaExchange",
                    Platform = "DeltaExchange",
                    ConnectionStatus = "CONNECTED",
                    CreatedBy = staffLoginId,
                    CreatedDate = DateTime.UtcNow,
                    UpdatedBy = staffLoginId,
                    UpdatedDate = DateTime.UtcNow
                };

                db.TradingAccounts.Add(tradingAccount);
                db.SaveChanges();

                // 3. Create DeltaExchangeAccount record
                var deltaAccount = new DeltaExchangeAccount
                {
                    TradingAccountId = tradingAccount.TradingAccountId,
                    StaffLoginId = staffLoginId,
                    AccountName = cleanAccountName,
                    ApiKey = request.ApiKey.Trim(),
                    EncryptedApiSecret = encryptedSecret,
                    Environment = env,
                    BaseUrl = deltaService.BaseUrl,
                    WebSocketUrl = env.IndexOf("India", StringComparison.OrdinalIgnoreCase) >= 0 ? DeltaExchangeService.IndiaPrivateWsUrl : "wss://socket.delta.exchange",
                    DeltaUserId = deltaUserId,
                    ConnectionStatus = "CONNECTED",
                    SyncStatus = "IDLE",
                    CreatedDateUtc = DateTime.UtcNow,
                    UpdatedDateUtc = DateTime.UtcNow
                };

                db.DeltaExchangeAccounts.Add(deltaAccount);
                db.SaveChanges();

                return MapToSummary(deltaAccount, tradingAccount);
            }
        }

        public List<DeltaExchangeAccountSummaryDto> GetUserAccounts(int staffLoginId, bool isSuperAdmin = false)
        {
            using (var db = new MyTradeLabContext())
            {
                var query = from d in db.DeltaExchangeAccounts
                            join t in db.TradingAccounts on d.TradingAccountId equals t.TradingAccountId
                            where (isSuperAdmin || d.StaffLoginId == staffLoginId)
                            select new { Delta = d, Trading = t };

                var list = query.ToList();
                return list.Select(x => MapToSummary(x.Delta, x.Trading)).ToList();
            }
        }

        public DeltaExchangeAccountSummaryDto GetAccountDetails(int staffLoginId, int tradingAccountId, bool isSuperAdmin = false)
        {
            using (var db = new MyTradeLabContext())
            {
                var record = (from d in db.DeltaExchangeAccounts
                              join t in db.TradingAccounts on d.TradingAccountId equals t.TradingAccountId
                              where d.TradingAccountId == tradingAccountId && (isSuperAdmin || d.StaffLoginId == staffLoginId)
                              select new { Delta = d, Trading = t }).FirstOrDefault();

                if (record == null) return null;
                return MapToSummary(record.Delta, record.Trading);
            }
        }

        public bool DisconnectAccount(int staffLoginId, int tradingAccountId, bool isSuperAdmin = false)
        {
            using (var db = new MyTradeLabContext())
            {
                var deltaAccount = db.DeltaExchangeAccounts.FirstOrDefault(d => d.TradingAccountId == tradingAccountId);
                if (deltaAccount == null) return false;
                if (!isSuperAdmin && deltaAccount.StaffLoginId != staffLoginId)
                {
                    throw new UnauthorizedAccessException("Access denied. You do not own this exchange connection.");
                }

                deltaAccount.ConnectionStatus = "DISCONNECTED";
                deltaAccount.SyncStatus = "IDLE";
                deltaAccount.SyncMessage = "Disconnected by user.";
                deltaAccount.UpdatedDateUtc = DateTime.UtcNow;

                var tradingAccount = db.TradingAccounts.FirstOrDefault(t => t.TradingAccountId == tradingAccountId);
                if (tradingAccount != null)
                {
                    tradingAccount.ConnectionStatus = "DISCONNECTED";
                    tradingAccount.UpdatedDate = DateTime.UtcNow;
                }

                db.SaveChanges();
                return true;
            }
        }

        public static string MaskApiKey(string apiKey)
        {
            if (string.IsNullOrEmpty(apiKey)) return string.Empty;
            if (apiKey.Length <= 8) return "********";
            return apiKey.Substring(0, 4) + "..." + apiKey.Substring(apiKey.Length - 4);
        }

        private static DeltaExchangeAccountSummaryDto MapToSummary(DeltaExchangeAccount delta, TradingAccount trading)
        {
            return new DeltaExchangeAccountSummaryDto
            {
                DeltaExchangeAccountId = delta.DeltaExchangeAccountId,
                TradingAccountId = delta.TradingAccountId,
                AccountName = delta.AccountName,
                ApiKeyMasked = MaskApiKey(delta.ApiKey),
                Environment = delta.Environment,
                BaseUrl = delta.BaseUrl,
                DeltaUserId = delta.DeltaUserId,
                ConnectionStatus = delta.ConnectionStatus,
                LastSyncTimeUtc = delta.LastSyncTimeUtc,
                SyncStatus = delta.SyncStatus,
                SyncMessage = delta.SyncMessage,
                CurrentBalance = trading != null ? trading.CurrentBalance : 0m,
                CurrentEquity = trading != null ? trading.CurrentEquity : 0m,
                FloatingProfit = trading != null ? trading.FloatingProfit : 0m,
                Currency = trading?.Currency ?? "INR"
            };
        }
    }
}
