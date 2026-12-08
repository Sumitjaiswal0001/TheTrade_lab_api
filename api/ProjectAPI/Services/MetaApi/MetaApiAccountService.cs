using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Project;
using Project.MetaApi;

namespace ProjectAPI.Services.MetaApi
{
    public class ConnectAccountRequestDto
    {
        public string AccountName { get; set; }
        public string Login { get; set; }
        public string Password { get; set; } // Investor password
        public string Server { get; set; }
        public string Platform { get; set; } = "mt5";
        public string Region { get; set; } = "new-york";
        public byte AccountType { get; set; } = 3; // 1=Demo, 2=Live, 3=PropFirmEvaluation, 4=PropFirmFunded
        public decimal? InitialBalance { get; set; }
    }

    public class MetaApiAccountDto
    {
        public int TradingAccountId { get; set; }
        public string MetaApiAccountId { get; set; }
        public string AccountName { get; set; }
        public string Login { get; set; }
        public string Broker { get; set; }
        public string Server { get; set; }
        public string Platform { get; set; }
        public string Region { get; set; }
        public byte AccountType { get; set; }
        public string Currency { get; set; }
        public int Leverage { get; set; }
        public decimal InitialBalance { get; set; }
        public decimal CurrentBalance { get; set; }
        public decimal CurrentEquity { get; set; }
        public decimal Margin { get; set; }
        public decimal FreeMargin { get; set; }
        public decimal? MarginLevel { get; set; }
        public decimal FloatingProfit { get; set; }
        public string State { get; set; } // DRAFT, DEPLOYING, DEPLOYED, etc.
        public string ConnectionStatus { get; set; } // CONNECTED, DISCONNECTED
        public DateTime? LastSyncTimeUtc { get; set; }
        public string SyncStatus { get; set; }
        public string SyncMessage { get; set; }
        public byte Status { get; set; }
    }

    public class MetaApiAccountService
    {
        private readonly IMetaApiService _metaApiService;

        public MetaApiAccountService(IMetaApiService metaApiService = null)
        {
            _metaApiService = metaApiService ?? new MetaApiService();
        }

        public async Task<MetaApiAccountDto> ConnectAccountAsync(int staffLoginId, ConnectAccountRequestDto req)
        {
            if (staffLoginId <= 0) throw new UnauthorizedAccessException("Valid user identity required.");
            if (req == null) throw new ArgumentNullException(nameof(req));
            if (string.IsNullOrWhiteSpace(req.Login)) throw new ArgumentException("MT5 account login number is required.");
            if (string.IsNullOrWhiteSpace(req.Server)) throw new ArgumentException("Broker server name is required.");
            if (string.IsNullOrWhiteSpace(req.Password)) throw new ArgumentException("Investor password is required.");

            string loginClean = req.Login.Trim();
            string serverClean = req.Server.Trim();
            string regionClean = !string.IsNullOrWhiteSpace(req.Region) ? req.Region.Trim().ToLowerInvariant() : MetaApiConfiguration.GetDefaultRegion();
            string platformClean = !string.IsNullOrWhiteSpace(req.Platform) ? req.Platform.Trim().ToLowerInvariant() : "mt5";
            string nameClean = !string.IsNullOrWhiteSpace(req.AccountName) ? req.AccountName.Trim() : $"{serverClean} #{loginClean}";

            // 1. Provision account in MetaApi Cloud using Investor credentials
            var metaApiReq = new MetaApiCreateAccountRequest
            {
                Name = nameClean,
                Login = loginClean,
                Password = req.Password.Trim(),
                Server = serverClean,
                Platform = platformClean,
                Region = regionClean,
                Type = "cloud-g2"
            };

            MetaApiAccountResponse metaResponse = await _metaApiService.CreateAccountAsync(metaApiReq).ConfigureAwait(false);
            if (metaResponse == null || string.IsNullOrWhiteSpace(metaResponse.Id))
            {
                throw new InvalidOperationException("Failed to provision account with MetaApi Cloud provider.");
            }

            // Encrypt investor password using AES-256 authenticated encryption
            string encryptedPass = MetaApiCredentialCrypto.Encrypt(req.Password.Trim());

            // 2. Persist in Database with authenticated user ownership
            using (var db = new MyTradeLabContext())
            {
                // Check if TradingAccount exists for this user and login (or legacy unassigned record)
                var tradingAccount = db.TradingAccounts.FirstOrDefault(a => 
                    a.AccountNumber == loginClean && (a.CreatedBy == staffLoginId || a.CreatedBy == null) && a.Status == (byte)Project.Status.Active);

                if (tradingAccount == null)
                {
                    decimal initBal = req.InitialBalance.HasValue && req.InitialBalance.Value > 0 ? req.InitialBalance.Value : 0m;
                    tradingAccount = new TradingAccount
                    {
                        AccountName = nameClean,
                        Broker = serverClean,
                        AccountNumber = loginClean,
                        ServerName = serverClean,
                        AccountType = req.AccountType > 0 ? req.AccountType : (byte)3,
                        InitialBalance = initBal,
                        CurrentBalance = initBal,
                        CurrentEquity = initBal,
                        Currency = "USD",
                        Status = (byte)Project.Status.Active,
                        Provider = "MetaApi",
                        MetaApiAccountId = metaResponse.Id,
                        Platform = platformClean.ToUpperInvariant(),
                        Leverage = 100,
                        ConnectionStatus = metaResponse.ConnectionStatus ?? "DISCONNECTED",
                        CreatedBy = staffLoginId,
                        CreatedDate = DateTime.UtcNow,
                        UpdatedBy = staffLoginId,
                        UpdatedDate = DateTime.UtcNow
                    };
                    db.TradingAccounts.Add(tradingAccount);
                }
                else
                {
                    if (tradingAccount.CreatedBy == null)
                    {
                        tradingAccount.CreatedBy = staffLoginId;
                    }
                    tradingAccount.AccountName = nameClean;
                    tradingAccount.ServerName = serverClean;
                    tradingAccount.Provider = "MetaApi";
                    tradingAccount.MetaApiAccountId = metaResponse.Id;
                    tradingAccount.Platform = platformClean.ToUpperInvariant();
                    tradingAccount.ConnectionStatus = metaResponse.ConnectionStatus ?? "DISCONNECTED";
                    tradingAccount.UpdatedBy = staffLoginId;
                    tradingAccount.UpdatedDate = DateTime.UtcNow;
                }

                db.SaveChanges();

                // Create or update MetaApiAccount mapping record
                var metaAccount = db.MetaApiAccounts.FirstOrDefault(m => m.MetaApiAccountId == metaResponse.Id);
                if (metaAccount == null)
                {
                    metaAccount = new MetaApiAccount
                    {
                        MetaApiAccountId = metaResponse.Id,
                        TradingAccountId = tradingAccount.TradingAccountId,
                        StaffLoginId = staffLoginId,
                        AccountName = nameClean,
                        Login = loginClean,
                        Server = serverClean,
                        Platform = platformClean,
                        Region = regionClean,
                        EncryptedPassword = encryptedPass,
                        State = metaResponse.State ?? "DEPLOYING",
                        ConnectionStatus = metaResponse.ConnectionStatus ?? "DISCONNECTED",
                        Reliability = metaResponse.Reliability ?? "regular",
                        CreatedDateUtc = DateTime.UtcNow,
                        UpdatedDateUtc = DateTime.UtcNow
                    };
                    db.MetaApiAccounts.Add(metaAccount);
                }
                else
                {
                    metaAccount.TradingAccountId = tradingAccount.TradingAccountId;
                    metaAccount.StaffLoginId = staffLoginId;
                    metaAccount.AccountName = nameClean;
                    metaAccount.EncryptedPassword = encryptedPass;
                    metaAccount.State = metaResponse.State ?? "DEPLOYING";
                    metaAccount.ConnectionStatus = metaResponse.ConnectionStatus ?? "DISCONNECTED";
                    metaAccount.UpdatedDateUtc = DateTime.UtcNow;
                }

                db.SaveChanges();

                return MapToDto(tradingAccount, metaAccount);
            }
        }

        public async Task<List<MetaApiAccountDto>> GetAccountsForUserAsync(int staffLoginId, bool isSuperAdmin = false)
        {
            if (staffLoginId <= 0) return new List<MetaApiAccountDto>();

            using (var db = new MyTradeLabContext())
            {
                var query = from a in db.TradingAccounts
                            join m in db.MetaApiAccounts on a.TradingAccountId equals m.TradingAccountId into mj
                            from m in mj.DefaultIfEmpty()
                            where (isSuperAdmin || a.CreatedBy == staffLoginId) && a.Status == (byte)Project.Status.Active
                            select new { Account = a, Meta = m };

                var list = query.ToList();
                return list.Select(x => MapToDto(x.Account, x.Meta)).ToList();
            }
        }

        public async Task<MetaApiAccountDto> GetAccountDetailsAsync(int staffLoginId, int tradingAccountId, bool isSuperAdmin = false)
        {
            using (var db = new MyTradeLabContext())
            {
                var account = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == tradingAccountId);
                if (account == null) return null;
                if (!isSuperAdmin && account.CreatedBy != staffLoginId)
                {
                    throw new UnauthorizedAccessException("Access denied. You do not own this trading account.");
                }

                var meta = db.MetaApiAccounts.FirstOrDefault(m => m.TradingAccountId == tradingAccountId);
                return MapToDto(account, meta);
            }
        }

        public async Task<MetaApiAccountDto> VerifyConnectionStatusAsync(int staffLoginId, int tradingAccountId, bool isSuperAdmin = false)
        {
            using (var db = new MyTradeLabContext())
            {
                var account = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == tradingAccountId);
                if (account == null) throw new KeyNotFoundException("Trading account not found.");
                if (!isSuperAdmin && account.CreatedBy != staffLoginId)
                {
                    throw new UnauthorizedAccessException("Access denied. You do not own this trading account.");
                }

                var meta = db.MetaApiAccounts.FirstOrDefault(m => m.TradingAccountId == tradingAccountId);
                if (meta == null || string.IsNullOrWhiteSpace(meta.MetaApiAccountId))
                {
                    throw new InvalidOperationException("Account is not linked to MetaApi Cloud.");
                }

                try
                {
                    var metaDetails = await _metaApiService.GetAccountAsync(meta.MetaApiAccountId).ConfigureAwait(false);
                    if (metaDetails != null)
                    {
                        meta.State = metaDetails.State ?? meta.State;
                        meta.ConnectionStatus = metaDetails.ConnectionStatus ?? meta.ConnectionStatus;
                        meta.UpdatedDateUtc = DateTime.UtcNow;

                        account.ConnectionStatus = meta.ConnectionStatus;
                        account.UpdatedDate = DateTime.UtcNow;

                        // If deployed and connected, fetch live account metrics
                        if (meta.ConnectionStatus == "CONNECTED")
                        {
                            try
                            {
                                var info = await _metaApiService.GetAccountInformationAsync(meta.MetaApiAccountId, meta.Region).ConfigureAwait(false);
                                if (info != null)
                                {
                                    account.CurrentBalance = info.Balance;
                                    account.CurrentEquity = info.Equity;
                                    account.Margin = info.Margin;
                                    account.FreeMargin = info.FreeMargin;
                                    account.MarginLevel = info.MarginLevel;
                                    account.Leverage = info.Leverage;
                                    account.Currency = !string.IsNullOrWhiteSpace(info.Currency) ? info.Currency : account.Currency;
                                }
                            }
                            catch
                            {
                                // Account information may still be synchronizing on provider side
                            }
                        }

                        db.SaveChanges();
                    }
                }
                catch (Exception ex)
                {
                    meta.SyncStatus = "ERROR";
                    meta.SyncMessage = ex.Message;
                    db.SaveChanges();
                }

                return MapToDto(account, meta);
            }
        }

        public async Task<bool> DeployAccountAsync(int staffLoginId, int tradingAccountId, bool isSuperAdmin = false)
        {
            using (var db = new MyTradeLabContext())
            {
                var account = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == tradingAccountId);
                if (account == null) throw new KeyNotFoundException("Trading account not found.");
                if (!isSuperAdmin && account.CreatedBy != staffLoginId)
                {
                    throw new UnauthorizedAccessException("Access denied.");
                }

                var meta = db.MetaApiAccounts.FirstOrDefault(m => m.TradingAccountId == tradingAccountId);
                if (meta == null || string.IsNullOrWhiteSpace(meta.MetaApiAccountId))
                {
                    throw new InvalidOperationException("Account is not linked to MetaApi Cloud.");
                }

                await _metaApiService.DeployAccountAsync(meta.MetaApiAccountId).ConfigureAwait(false);
                meta.State = "DEPLOYING";
                meta.UpdatedDateUtc = DateTime.UtcNow;
                db.SaveChanges();
                return true;
            }
        }

        public async Task<bool> DisconnectAccountAsync(int staffLoginId, int tradingAccountId, bool isSuperAdmin = false)
        {
            using (var db = new MyTradeLabContext())
            {
                var account = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == tradingAccountId);
                if (account == null) throw new KeyNotFoundException("Trading account not found.");
                if (!isSuperAdmin && account.CreatedBy != staffLoginId)
                {
                    throw new UnauthorizedAccessException("Access denied.");
                }

                var meta = db.MetaApiAccounts.FirstOrDefault(m => m.TradingAccountId == tradingAccountId);
                if (meta != null && !string.IsNullOrWhiteSpace(meta.MetaApiAccountId))
                {
                    try
                    {
                        await _metaApiService.UndeployAccountAsync(meta.MetaApiAccountId).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Proceed with local deactivation even if cloud provider undeploy returns error
                    }

                    meta.State = "UNDEPLOYED";
                    meta.ConnectionStatus = "DISCONNECTED";
                    meta.UpdatedDateUtc = DateTime.UtcNow;
                }

                account.ConnectionStatus = "DISCONNECTED";
                account.UpdatedDate = DateTime.UtcNow;
                db.SaveChanges();
                return true;
            }
        }

        private static MetaApiAccountDto MapToDto(TradingAccount account, MetaApiAccount meta)
        {
            if (account == null) return null;
            return new MetaApiAccountDto
            {
                TradingAccountId = account.TradingAccountId,
                MetaApiAccountId = meta?.MetaApiAccountId ?? account.MetaApiAccountId,
                AccountName = account.AccountName,
                Login = account.AccountNumber,
                Broker = account.Broker,
                Server = account.ServerName,
                Platform = account.Platform ?? "MT5",
                Region = meta?.Region ?? "new-york",
                AccountType = account.AccountType,
                Currency = account.Currency,
                Leverage = account.Leverage ?? 100,
                InitialBalance = account.InitialBalance,
                CurrentBalance = account.CurrentBalance,
                CurrentEquity = account.CurrentEquity,
                Margin = account.Margin,
                FreeMargin = account.FreeMargin,
                MarginLevel = account.MarginLevel,
                FloatingProfit = account.FloatingProfit,
                State = meta?.State ?? "UNDEPLOYED",
                ConnectionStatus = account.ConnectionStatus ?? "DISCONNECTED",
                LastSyncTimeUtc = account.LastSyncTimeUtc,
                SyncStatus = meta?.SyncStatus,
                SyncMessage = meta?.SyncMessage,
                Status = account.Status
            };
        }
    }
}
