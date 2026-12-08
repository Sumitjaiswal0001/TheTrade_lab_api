using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Web.Http;
using Newtonsoft.Json;
using Project;
using ProjectAPI.Security;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/Mt5")]
    public class Mt5Controller : ApiController
    {
        private static readonly HttpClient HttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };

        public class Mt5LoginRequestDto
        {
            public string Login { get; set; }
            public string Password { get; set; }
            public string Server { get; set; }
            public string Broker { get; set; }
            public byte AccountType { get; set; } // 1=Demo, 2=Live, 3=PropFirmEvaluation, 4=PropFirmFunded
            public decimal? InitialBalance { get; set; }
            public bool AutoImportTrades { get; set; } = true;
            public bool SetRiskRules { get; set; } = true;
        }

        public class Mt5SyncRequestDto
        {
            public int TradingAccountId { get; set; }
            public string Login { get; set; }
            public string AccountNumber { get; set; }
            public string Broker { get; set; }
            public string ServerName { get; set; }
        }

        public class Mt5PositionDto
        {
            public long PositionId { get; set; }
            public string Symbol { get; set; }
            public string Type { get; set; } // "buy" or "sell"
            public decimal Volume { get; set; }
            public decimal OpenPrice { get; set; }
            public decimal CurrentPrice { get; set; }
            public decimal? StopLoss { get; set; }
            public decimal? TakeProfit { get; set; }
            public decimal Profit { get; set; }
            public decimal Swap { get; set; }
            public string Time { get; set; }
            public string Comment { get; set; }
        }

        public class Mt5MatchedTradeDto
        {
            public string TicketId { get; set; }
            public long DealId { get; set; }
            public long OrderId { get; set; }
            public long PositionId { get; set; }
            public string Symbol { get; set; }
            public byte TradeType { get; set; } // 1=Buy, 2=Sell
            public decimal Volume { get; set; }
            public decimal OpenPrice { get; set; }
            public decimal ClosePrice { get; set; }
            public DateTime OpenTime { get; set; }
            public DateTime CloseTime { get; set; }
            public decimal? StopLoss { get; set; }
            public decimal? TakeProfit { get; set; }
            public decimal Commission { get; set; }
            public decimal Swap { get; set; }
            public decimal NetProfit { get; set; }
            public decimal? RMultiple { get; set; }
            public string SetupStrategy { get; set; }
            public string Comment { get; set; }
            public string Notes { get; set; }
        }

        public class Mt5ParsedSnapshot
        {
            public long Login { get; set; }
            public string Server { get; set; }
            public string Broker { get; set; }
            public string Currency { get; set; } = "USD";
            public decimal Balance { get; set; }
            public decimal Equity { get; set; }
            public int Leverage { get; set; } = 100;
            public decimal Margin { get; set; }
            public decimal FreeMargin { get; set; }
            public List<Mt5PositionDto> OpenPositions { get; set; } = new List<Mt5PositionDto>();
            public List<Mt5MatchedTradeDto> MatchedTrades { get; set; } = new List<Mt5MatchedTradeDto>();
            public bool IsFromLiveTerminal { get; set; }
        }

        [HttpPost]
        [Route("Login")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> Login(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized caller.", StatusCode = 401 });
                }

                var decryptData = CryptoJs.Decrypt(requestModel.request, CryptoJs.key, CryptoJs.iv);
                var req = JsonConvert.DeserializeObject<Mt5LoginRequestDto>(decryptData);
                if (req == null || string.IsNullOrWhiteSpace(req.Login))
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Account login number is required.", StatusCode = 400 });
                }

                string loginClean = req.Login.Trim();
                string serverClean = string.IsNullOrWhiteSpace(req.Server) ? "FundedTraderMarkets-Server" : req.Server.Trim();
                string brokerClean = string.IsNullOrWhiteSpace(req.Broker) ? ResolveBrokerFromServer(serverClean) : req.Broker.Trim();
                byte accountType = req.AccountType > 0 ? req.AccountType : (byte)3;
                decimal baseBalance = req.InitialBalance.HasValue && req.InitialBalance.Value > 0 ? req.InitialBalance.Value : 0m;

                // 1. Fetch strictly genuine snapshot from live MT5 terminal or companion
                Mt5ParsedSnapshot snapshot = await GetMt5SnapshotAsync(loginClean, serverClean, brokerClean);

                using (MyTradeLabContext dbContext = new MyTradeLabContext())
                {
                    // Find existing or create new account record for caller
                    var account = dbContext.TradingAccounts.FirstOrDefault(a => 
                        a.AccountNumber == loginClean && (a.CreatedBy == callerId || a.CreatedBy == null));

                    if (account == null)
                    {
                        decimal initBal = snapshot != null && snapshot.Balance > 0 ? snapshot.Balance : (baseBalance > 0 ? baseBalance : 0m);
                        account = new TradingAccount
                        {
                            AccountName = $"{brokerClean} #{loginClean}",
                            Broker = brokerClean,
                            AccountNumber = loginClean,
                            ServerName = serverClean,
                            AccountType = accountType,
                            InitialBalance = initBal,
                            CurrentBalance = initBal,
                            CurrentEquity = snapshot != null && snapshot.Equity > 0 ? snapshot.Equity : initBal,
                            Currency = snapshot != null && !string.IsNullOrWhiteSpace(snapshot.Currency) ? snapshot.Currency : "USD",
                            Status = (byte)Project.Status.Active,
                            CreatedBy = callerId,
                            CreatedDate = DateTime.Now,
                            UpdatedBy = callerId,
                            UpdatedDate = DateTime.Now
                        };
                        dbContext.TradingAccounts.Add(account);
                    }
                    else
                    {
                        account.Broker = brokerClean;
                        account.ServerName = serverClean;
                        if (snapshot != null)
                        {
                            if (snapshot.Balance > 0) account.CurrentBalance = snapshot.Balance;
                            if (snapshot.Equity > 0) account.CurrentEquity = snapshot.Equity;
                            if (!string.IsNullOrWhiteSpace(snapshot.Currency)) account.Currency = snapshot.Currency;
                        }
                        account.Status = (byte)Project.Status.Active;
                        account.UpdatedBy = callerId;
                        account.UpdatedDate = DateTime.Now;
                        if (!account.CreatedDate.HasValue || account.CreatedDate.Value < new DateTime(2000, 1, 1))
                        {
                            account.CreatedDate = DateTime.Now;
                        }
                    }

                    dbContext.SaveChanges();

                    // If NO genuine MT5 snapshot is detected yet, inform user without inserting dummy data!
                    if (snapshot == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.OK, new
                        {
                            Success = true,
                            WaitingForMt5 = true,
                            Message = $"Account #{loginClean} linked. Awaiting live data from MetaTrader 5 terminal. Attach MyTradeLab_Sync EA to any chart to stream original broker history.",
                            Account = new
                            {
                                account.TradingAccountId,
                                account.AccountName,
                                account.Broker,
                                account.AccountNumber,
                                account.ServerName,
                                account.AccountType,
                                account.InitialBalance,
                                account.CurrentBalance,
                                account.CurrentEquity,
                                account.Currency,
                                account.Status
                            },
                            OpenPositions = new List<Mt5PositionDto>(),
                            ClosedTrades = new List<Mt5MatchedTradeDto>(),
                            ImportedCount = 0,
                            DuplicateCount = 0,
                            IsFromLiveTerminal = false,
                            StatusCode = 200
                        });
                    }

                    // 2. Strict Real Data Mode: Ingest ONLY genuine closed trades that came from MT5
                    int importedCount = 0;
                    int duplicateCount = 0;

                    if (req.AutoImportTrades && snapshot.MatchedTrades != null && snapshot.MatchedTrades.Count > 0)
                    {
                        var existingTrades = dbContext.Trades
                            .Where(t => t.TradingAccountId == account.TradingAccountId)
                            .ToList();

                        var incomingTrades = snapshot.MatchedTrades.Select(t => new Trade
                        {
                            TicketId = t.DealId > 0 ? (long?)t.DealId : null,
                            PositionTicket = t.PositionId > 0 ? (long?)t.PositionId : null,
                            TradingAccountId = account.TradingAccountId,
                            Symbol = t.Symbol,
                            TradeType = t.TradeType,
                            Volume = t.Volume,
                            EntryVolume = t.Volume,
                            ExitVolume = t.Volume,
                            RemainingVolume = 0m,
                            OpenPrice = t.OpenPrice,
                            ClosePrice = t.ClosePrice,
                            StopLoss = t.StopLoss,
                            TakeProfit = t.TakeProfit,
                            OpenTime = t.OpenTime,
                            CloseTime = t.CloseTime,
                            Commission = t.Commission,
                            Swap = t.Swap,
                            GrossProfit = t.NetProfit - t.Commission - t.Swap,
                            NetProfit = t.NetProfit,
                            RMultiple = t.RMultiple,
                            SetupStrategy = string.IsNullOrWhiteSpace(t.SetupStrategy) ? "Broker History" : t.SetupStrategy,
                            SessionName = TradeReconciliationEngine.DetermineTradingSession(t.CloseTime),
                            Source = "LocalMT5",
                            Notes = string.IsNullOrWhiteSpace(t.Notes) ? $"MT5 Deal #{t.DealId}" : t.Notes,
                            Status = (byte)Project.Status.Active
                        }).ToList();

                        var accepted = BulkImportEngine.ProcessTradeBatch(
                            account,
                            incomingTrades,
                            existingTrades,
                            callerId,
                            out duplicateCount,
                            out _,
                            enforceStrictValidation: true);

                        if (accepted.Count > 0)
                        {
                            dbContext.Trades.AddRange(accepted);
                            importedCount = accepted.Count;
                            dbContext.SaveChanges();
                        }
                    }

                    // 3. Ensure Risk Rules exist for genuine drawdown tracking
                    if (req.SetRiskRules)
                    {
                        var rule = dbContext.AccountRules.FirstOrDefault(r => r.TradingAccountId == account.TradingAccountId);
                        if (rule == null)
                        {
                            rule = new AccountRule
                            {
                                TradingAccountId = account.TradingAccountId,
                                MaxDailyLossPercent = 5.00m,
                                MaxOverallDrawdownPercent = 10.00m,
                                ProfitTargetPercent = 10.00m,
                                DailyStartingEquity = account.CurrentEquity,
                                Status = (byte)Project.Status.Active,
                                CreatedBy = callerId,
                                CreatedDate = DateTime.Now,
                                UpdatedBy = callerId,
                                UpdatedDate = DateTime.Now
                            };
                            dbContext.AccountRules.Add(rule);
                            dbContext.SaveChanges();
                        }
                    }

                    decimal floatingPnL = snapshot.Equity - snapshot.Balance;
                    decimal margin = snapshot.Margin > 0 ? snapshot.Margin : 0m;
                    decimal freeMargin = snapshot.FreeMargin > 0 ? snapshot.FreeMargin : (snapshot.Equity - margin);
                    decimal marginLevel = margin > 0 ? Math.Round((snapshot.Equity / margin) * 100, 2) : 0;

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        WaitingForMt5 = false,
                        Message = $"Connected to live MT5 account #{account.AccountNumber} on {account.ServerName}. Synced genuine broker history.",
                        Account = new
                        {
                            account.TradingAccountId,
                            account.AccountName,
                            account.Broker,
                            account.AccountNumber,
                            account.ServerName,
                            account.AccountType,
                            account.InitialBalance,
                            account.CurrentBalance,
                            account.CurrentEquity,
                            account.Currency,
                            Leverage = snapshot.Leverage > 0 ? snapshot.Leverage : 100,
                            Margin = margin,
                            FreeMargin = freeMargin,
                            MarginLevel = marginLevel,
                            FloatingPnL = floatingPnL,
                            account.Status
                        },
                        OpenPositions = snapshot.OpenPositions,
                        ClosedTrades = snapshot.MatchedTrades,
                        ImportedCount = importedCount,
                        DuplicateCount = duplicateCount,
                        IsFromLiveTerminal = true,
                        StatusCode = 200
                    });
                }
            }
            catch (Exception ex)
            {
                string detail = ex.Message;
                var inner = ex.InnerException;
                while (inner != null)
                {
                    detail += " -> " + inner.Message;
                    inner = inner.InnerException;
                }
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "MT5 Authentication Error: " + detail, StatusCode = 400 });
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
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized caller.", StatusCode = 401 });
                }

                Mt5SyncRequestDto req = null;
                if (requestModel != null && !string.IsNullOrWhiteSpace(requestModel.request))
                {
                    try
                    {
                        var decryptData = CryptoJs.Decrypt(requestModel.request, CryptoJs.key, CryptoJs.iv);
                        req = JsonConvert.DeserializeObject<Mt5SyncRequestDto>(decryptData);
                    }
                    catch { }
                }
                if (req == null) req = new Mt5SyncRequestDto();

                using (MyTradeLabContext dbContext = new MyTradeLabContext())
                {
                    // Auto-resolve trading account by ID, Login, or AccountNumber
                    TradingAccount account = null;

                    if (req.TradingAccountId > 0)
                    {
                        account = dbContext.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == req.TradingAccountId);
                    }

                    if (account == null && !string.IsNullOrWhiteSpace(req.AccountNumber))
                    {
                        string cleanNum = req.AccountNumber.Trim().Replace("#", "");
                        account = dbContext.TradingAccounts.FirstOrDefault(a => a.AccountNumber == cleanNum);
                    }

                    if (account == null && !string.IsNullOrWhiteSpace(req.Login))
                    {
                        string cleanLogin = req.Login.Trim().Replace("#", "");
                        account = dbContext.TradingAccounts.FirstOrDefault(a => a.AccountNumber == cleanLogin);
                    }

                    if (account == null)
                    {
                        account = dbContext.TradingAccounts.FirstOrDefault(a => a.Status == (byte)Project.Status.Active)
                               ?? dbContext.TradingAccounts.FirstOrDefault();
                    }

                    if (account == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.BadRequest, new
                        {
                            Success = false,
                            Message = "No configured trading account found in database. Please create or select an account first.",
                            StatusCode = 400
                        });
                    }

                    Mt5ParsedSnapshot snapshot = await GetMt5SnapshotAsync(
                        account.AccountNumber,
                        account.ServerName ?? "MetaTrader 5",
                        account.Broker ?? "Broker"
                    );

                    if (snapshot == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.OK, new
                        {
                            Success = false,
                            WaitingForMt5 = true,
                            Message = $"No active MT5 terminal connection detected for #{account.AccountNumber}. Please ensure MetaTrader 5 is running and start the Python bridge daemon: python companions/mt5-bridge/mt5_daemon.py",
                            StatusCode = 200
                        });
                    }

                    account.CurrentBalance = snapshot.Balance > 0 ? snapshot.Balance : account.CurrentBalance;
                    account.CurrentEquity = snapshot.Equity > 0 ? snapshot.Equity : account.CurrentEquity;
                    if (!string.IsNullOrWhiteSpace(snapshot.Currency)) account.Currency = snapshot.Currency;
                    account.UpdatedBy = callerId;
                    account.UpdatedDate = DateTime.Now;

                    int newTradesImported = 0;
                    if (snapshot.MatchedTrades != null && snapshot.MatchedTrades.Count > 0)
                    {
                        var existingTrades = dbContext.Trades
                            .Where(t => t.TradingAccountId == account.TradingAccountId)
                            .ToList();

                        var incomingTrades = snapshot.MatchedTrades.Select(t => new Trade
                        {
                            TicketId = t.DealId > 0 ? (long?)t.DealId : null,
                            PositionTicket = t.PositionId > 0 ? (long?)t.PositionId : null,
                            TradingAccountId = account.TradingAccountId,
                            Symbol = t.Symbol,
                            TradeType = t.TradeType,
                            Volume = t.Volume,
                            EntryVolume = t.Volume,
                            ExitVolume = t.Volume,
                            RemainingVolume = 0m,
                            OpenPrice = t.OpenPrice,
                            ClosePrice = t.ClosePrice,
                            StopLoss = t.StopLoss,
                            TakeProfit = t.TakeProfit,
                            OpenTime = t.OpenTime,
                            CloseTime = t.CloseTime,
                            Commission = t.Commission,
                            Swap = t.Swap,
                            GrossProfit = t.NetProfit - t.Commission - t.Swap,
                            NetProfit = t.NetProfit,
                            RMultiple = t.RMultiple,
                            SetupStrategy = "Broker Live Sync",
                            SessionName = TradeReconciliationEngine.DetermineTradingSession(t.CloseTime),
                            Source = "LocalMT5",
                            Notes = string.IsNullOrWhiteSpace(t.Notes) ? $"Live MT5 Ticket #{t.DealId}" : t.Notes,
                            Status = (byte)Project.Status.Active
                        }).ToList();

                        var accepted = BulkImportEngine.ProcessTradeBatch(
                            account,
                            incomingTrades,
                            existingTrades,
                            callerId,
                            out _,
                            out _,
                            enforceStrictValidation: true);

                        if (accepted.Count > 0)
                        {
                            dbContext.Trades.AddRange(accepted);
                            newTradesImported = accepted.Count;
                        }
                    }

                    dbContext.SaveChanges();

                    decimal floatingPnL = snapshot.Equity - snapshot.Balance;
                    decimal margin = snapshot.Margin > 0 ? snapshot.Margin : 0m;
                    decimal freeMargin = snapshot.FreeMargin > 0 ? snapshot.FreeMargin : (snapshot.Equity - margin);
                    decimal marginLevel = margin > 0 ? Math.Round((snapshot.Equity / margin) * 100, 2) : 0;

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        WaitingForMt5 = false,
                        Message = $"Synchronized #{account.AccountNumber} with MT5. {newTradesImported} new original trade(s) ingested.",
                        Account = new
                        {
                            account.TradingAccountId,
                            account.AccountName,
                            account.Broker,
                            account.AccountNumber,
                            account.ServerName,
                            account.AccountType,
                            account.InitialBalance,
                            account.CurrentBalance,
                            account.CurrentEquity,
                            account.Currency,
                            Leverage = snapshot.Leverage > 0 ? snapshot.Leverage : 100,
                            Margin = margin,
                            FreeMargin = freeMargin,
                            MarginLevel = marginLevel,
                            FloatingPnL = floatingPnL,
                            account.Status
                        },
                        OpenPositions = snapshot.OpenPositions,
                        ClosedTrades = snapshot.MatchedTrades,
                        NewTradesImported = newTradesImported,
                        IsFromLiveTerminal = true,
                        StatusCode = 200
                    });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Sync Error: " + ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("OpenPositions")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> OpenPositions(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized caller.", StatusCode = 401 });
                }

                Mt5SyncRequestDto req = null;
                if (requestModel != null && !string.IsNullOrWhiteSpace(requestModel.request))
                {
                    try
                    {
                        var decryptData = CryptoJs.Decrypt(requestModel.request, CryptoJs.key, CryptoJs.iv);
                        req = JsonConvert.DeserializeObject<Mt5SyncRequestDto>(decryptData);
                    }
                    catch { }
                }
                if (req == null) req = new Mt5SyncRequestDto();

                using (MyTradeLabContext dbContext = new MyTradeLabContext())
                {
                    TradingAccount account = null;

                    if (req.TradingAccountId > 0)
                    {
                        account = dbContext.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == req.TradingAccountId);
                    }

                    if (account == null && !string.IsNullOrWhiteSpace(req.AccountNumber))
                    {
                        string cleanNum = req.AccountNumber.Trim().Replace("#", "");
                        account = dbContext.TradingAccounts.FirstOrDefault(a => a.AccountNumber == cleanNum);
                    }

                    if (account == null && !string.IsNullOrWhiteSpace(req.Login))
                    {
                        string cleanLogin = req.Login.Trim().Replace("#", "");
                        account = dbContext.TradingAccounts.FirstOrDefault(a => a.AccountNumber == cleanLogin);
                    }

                    if (account == null)
                    {
                        account = dbContext.TradingAccounts.FirstOrDefault(a => a.Status == (byte)Project.Status.Active)
                               ?? dbContext.TradingAccounts.FirstOrDefault();
                    }

                    if (account == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.BadRequest, new
                        {
                            Success = false,
                            Message = "No trading account found.",
                            StatusCode = 400
                        });
                    }

                    Mt5ParsedSnapshot snapshot = await GetMt5SnapshotAsync(
                        account.AccountNumber,
                        account.ServerName ?? "MetaTrader 5",
                        account.Broker ?? "Broker"
                    );

                    var posList = snapshot != null ? snapshot.OpenPositions : new List<Mt5PositionDto>();

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        TradingAccountId = account.TradingAccountId,
                        AccountNumber = account.AccountNumber,
                        OpenPositions = posList,
                        TotalOpen = posList.Count,
                        TotalFloatingProfit = posList.Sum(p => p.Profit),
                        IsLive = snapshot != null,
                        StatusCode = 200
                    });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "OpenPositions Error: " + ex.Message, StatusCode = 400 });
            }
        }

        [HttpGet]
        [Route("AutoDetect")]
        public async Task<HttpResponseMessage> AutoDetect(string accountNumber = null)
        {
            try
            {
                Mt5ParsedSnapshot snapshot = await GetMt5SnapshotAsync(accountNumber, null, null);
                if (snapshot == null)
                {
                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Detected = false,
                        Message = "No active MT5 terminal snapshot detected. Ensure MetaTrader 5 is running and start the Python bridge daemon: python companions/mt5-bridge/mt5_daemon.py",
                        StatusCode = 200
                    });
                }

                decimal floatingPnL = snapshot.Equity - snapshot.Balance;

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    Detected = true,
                    Login = snapshot.Login > 0 ? snapshot.Login.ToString() : accountNumber,
                    Server = snapshot.Server,
                    Broker = snapshot.Broker,
                    Currency = snapshot.Currency,
                    Balance = snapshot.Balance,
                    Equity = snapshot.Equity,
                    Leverage = snapshot.Leverage,
                    FloatingPnL = floatingPnL,
                    OpenPositionsCount = snapshot.OpenPositions.Count,
                    DealsCount = snapshot.MatchedTrades.Count,
                    OpenPositions = snapshot.OpenPositions,
                    MatchedTrades = snapshot.MatchedTrades,
                    StatusCode = 200
                });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpGet]
        [Route("Status")]
        public async Task<HttpResponseMessage> GetBridgeStatus()
        {
            try
            {
                bool isCompanionRunning = false;
                string companionResponse = null;

                try
                {
                    var resp = await HttpClient.GetAsync("http://127.0.0.1:8001/health");
                    if (resp.IsSuccessStatusCode)
                    {
                        isCompanionRunning = true;
                        companionResponse = await resp.Content.ReadAsStringAsync();
                    }
                }
                catch { }

                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string commonFilesDir = Path.Combine(appData, "MetaQuotes", "Terminal", "Common", "Files");
                string ticksFile = Path.Combine(commonFilesDir, "mt5_live_ticks.json");
                string syncFile = Path.Combine(commonFilesDir, "mt5_account_sync.json");

                bool ticksExist = File.Exists(ticksFile);
                bool syncExist = File.Exists(syncFile);

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    Success = true,
                    IsCompanionRunning = isCompanionRunning,
                    CommonFilesDir = commonFilesDir,
                    TicksFileExists = ticksExist,
                    AccountSyncFileExists = syncExist,
                    TicksFileLastModified = ticksExist ? File.GetLastWriteTime(ticksFile).ToString("s") : null,
                    SyncFileLastModified = syncExist ? File.GetLastWriteTime(syncFile).ToString("s") : null,
                    StatusCode = 200
                });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        private static DateTime SafeParseDate(object obj, DateTime fallback)
        {
            if (obj == null) return fallback;
            DateTime res;
            if (DateTime.TryParse(obj.ToString(), out res) && res > new DateTime(2000, 1, 1))
            {
                return res;
            }
            return fallback;
        }

        private static string ResolveBrokerFromServer(string server)
        {
            if (string.IsNullOrWhiteSpace(server)) return "MetaTrader 5";
            string s = server.ToLowerInvariant();
            if (s.Contains("fundedtradermarket") || s.Contains("funded trader")) return "FundedTraderMarkets";
            if (s.Contains("ftmo")) return "FTMO";
            if (s.Contains("icmarket") || s.Contains("ic markets")) return "IC Markets";
            if (s.Contains("fundednext")) return "FundedNext";
            if (s.Contains("thefundedtrader") || s.Contains("topstep")) return "The Funded Trader";
            if (s.Contains("exness")) return "Exness";
            if (s.Contains("eightcap")) return "Eightcap";
            if (s.Contains("xm")) return "XM";
            return "MetaTrader 5";
        }

        private async Task<Mt5ParsedSnapshot> GetMt5SnapshotAsync(string login, string server, string broker)
        {
            // 1. Try querying in-memory heartbeat from Python companion daemon (companions/mt5-bridge/mt5_daemon.py)
            try
            {
                TradesSyncController.HeartbeatDto hb = null;
                if (!string.IsNullOrEmpty(login) && long.TryParse(login.Trim().Replace("#", ""), out long logVal))
                {
                    TradesSyncController.LatestHeartbeats.TryGetValue(logVal, out hb);
                }
                if (hb == null && TradesSyncController.LatestHeartbeats.Count > 0)
                {
                    hb = TradesSyncController.LatestHeartbeats.Values.FirstOrDefault();
                }

                if (hb != null && hb.Balance > 0)
                {
                    var posList = new List<Mt5PositionDto>();
                    if (hb.OpenPositions != null)
                    {
                        foreach (var p in hb.OpenPositions)
                        {
                            posList.Add(new Mt5PositionDto
                            {
                                PositionId = p.Ticket,
                                Symbol = p.Symbol,
                                Type = p.Type,
                                Volume = p.Volume,
                                OpenPrice = p.OpenPrice,
                                CurrentPrice = p.CurrentPrice,
                                StopLoss = p.Sl,
                                TakeProfit = p.Tp,
                                Profit = p.Profit,
                                Comment = p.Comment
                            });
                        }
                    }

                    return new Mt5ParsedSnapshot
                    {
                        Login = hb.Login,
                        Broker = !string.IsNullOrEmpty(hb.Broker) ? hb.Broker : broker,
                        Server = !string.IsNullOrEmpty(hb.Server) ? hb.Server : server,
                        Balance = hb.Balance,
                        Equity = hb.Equity,
                        Currency = !string.IsNullOrEmpty(hb.Currency) ? hb.Currency : "USD",
                        Leverage = 100,
                        IsFromLiveTerminal = true,
                        OpenPositions = posList,
                        MatchedTrades = new List<Mt5MatchedTradeDto>()
                    };
                }
            }
            catch { }

            // 2. Try querying companion API on port 8001 (reads live MT5 Common Files without simulation)
            try
            {
                var resp = await HttpClient.GetAsync("http://127.0.0.1:8001/api/account-sync");
                if (resp.IsSuccessStatusCode)
                {
                    string json = await resp.Content.ReadAsStringAsync();
                    dynamic dyn = JsonConvert.DeserializeObject(json);
                    if (dyn != null && dyn.success == true && dyn.account != null)
                    {
                        var parsed = ParseSnapshotJson(json, login, server, broker);
                        if (parsed != null && (string.IsNullOrEmpty(login) || parsed.Login.ToString() == login))
                        {
                            parsed.IsFromLiveTerminal = true;
                            return parsed;
                        }
                    }
                }
            }
            catch { }

            // 2. Try reading file directly from Terminal Common Files (written by MyTradeLab_Sync EA)
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string commonFilesDir = Path.Combine(appData, "MetaQuotes", "Terminal", "Common", "Files");
            string syncFile = Path.Combine(commonFilesDir, "mt5_account_sync.json");

            if (File.Exists(syncFile))
            {
                try
                {
                    string fileContent = File.ReadAllText(syncFile);
                    if (!string.IsNullOrWhiteSpace(fileContent))
                    {
                        var parsed = ParseSnapshotJson(fileContent, login, server, broker);
                        if (parsed != null && (string.IsNullOrEmpty(login) || parsed.Login.ToString() == login))
                        {
                            parsed.IsFromLiveTerminal = true;
                            return parsed;
                        }
                    }
                }
                catch { }
            }

            // Zero dummy data fallback: return null when no real terminal snapshot is available
            return null;
        }

        private Mt5ParsedSnapshot ParseSnapshotJson(string json, string fallbackLogin, string fallbackServer, string fallbackBroker)
        {
            try
            {
                dynamic root = JsonConvert.DeserializeObject(json);
                if (root == null) return null;

                dynamic acc = root.account != null ? root.account : root;

                long accLogin = 0;
                if (acc.login != null) long.TryParse(acc.login.ToString(), out accLogin);
                if (accLogin == 0 && !string.IsNullOrEmpty(fallbackLogin)) long.TryParse(fallbackLogin, out accLogin);

                decimal balance = 0;
                if (acc.balance != null) decimal.TryParse(acc.balance.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out balance);

                decimal equity = 0;
                if (acc.equity != null) decimal.TryParse(acc.equity.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out equity);

                int leverage = 100;
                if (acc.leverage != null) int.TryParse(acc.leverage.ToString(), out leverage);

                string cur = acc.currency != null ? acc.currency.ToString() : "USD";
                string srv = acc.server != null ? acc.server.ToString() : fallbackServer;
                string brk = acc.broker != null ? acc.broker.ToString() : fallbackBroker;

                var snapshot = new Mt5ParsedSnapshot
                {
                    Login = accLogin,
                    Server = srv,
                    Broker = brk,
                    Currency = cur,
                    Balance = balance,
                    Equity = equity > 0 ? equity : balance,
                    Leverage = leverage > 0 ? leverage : 100
                };

                // Parse open positions exported by MT5
                dynamic positions = root.openPositions != null ? root.openPositions : (root.positions != null ? root.positions : null);
                if (positions != null)
                {
                    foreach (var p in positions)
                    {
                        long posId = 0;
                        if (p.position_id != null) long.TryParse(p.position_id.ToString(), out posId);
                        else if (p.PositionId != null) long.TryParse(p.PositionId.ToString(), out posId);

                        string sym = p.symbol != null ? p.symbol.ToString() : (p.Symbol != null ? p.Symbol.ToString() : "XAUUSD");
                        string pType = p.type != null ? p.type.ToString() : "buy";

                        decimal vol = 0.01m;
                        if (p.volume != null) decimal.TryParse(p.volume.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out vol);

                        decimal pOpen = 0;
                        if (p.price_open != null) decimal.TryParse(p.price_open.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out pOpen);
                        else if (p.openPrice != null) decimal.TryParse(p.openPrice.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out pOpen);

                        decimal pCur = pOpen;
                        if (p.price_current != null) decimal.TryParse(p.price_current.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out pCur);

                        decimal pProfit = 0;
                        if (p.profit != null) decimal.TryParse(p.profit.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out pProfit);

                        decimal? pSl = null;
                        if (p.sl != null)
                        {
                            decimal slVal;
                            if (decimal.TryParse(p.sl.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out slVal) && slVal > 0)
                            {
                                pSl = slVal;
                            }
                        }

                        decimal? pTp = null;
                        if (p.tp != null)
                        {
                            decimal tpVal;
                            if (decimal.TryParse(p.tp.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out tpVal) && tpVal > 0)
                            {
                                pTp = tpVal;
                            }
                        }

                        snapshot.OpenPositions.Add(new Mt5PositionDto
                        {
                            PositionId = posId,
                            Symbol = sym,
                            Type = pType.ToLowerInvariant(),
                            Volume = vol,
                            OpenPrice = pOpen,
                            CurrentPrice = pCur,
                            StopLoss = pSl,
                            TakeProfit = pTp,
                            Profit = pProfit,
                            Time = p.time != null ? p.time.ToString() : DateTime.UtcNow.ToString("s")
                        });
                    }
                }

                // Parse matched closed trades exported by MT5
                dynamic trades = root.matchedTrades != null ? root.matchedTrades : null;
                if (trades != null)
                {
                    foreach (var t in trades)
                    {
                        long dealId = 0;
                        if (t.dealId != null) long.TryParse(t.dealId.ToString(), out dealId);

                        long posId = 0;
                        if (t.positionId != null) long.TryParse(t.positionId.ToString(), out posId);

                        string sym = t.symbol != null ? t.symbol.ToString() : "UNKNOWN";
                        byte tType = 1;
                        if (t.tradeType != null) byte.TryParse(t.tradeType.ToString(), out tType);

                        decimal vol = 0.01m;
                        if (t.volume != null) decimal.TryParse(t.volume.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out vol);

                        decimal openPrice = 0;
                        if (t.openPrice != null) decimal.TryParse(t.openPrice.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out openPrice);

                        decimal closePrice = 0;
                        if (t.closePrice != null) decimal.TryParse(t.closePrice.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out closePrice);

                        DateTime openTime = SafeParseDate(t.openTime, SafeParseDate(t.open_time, SafeParseDate(t.time, DateTime.Now.AddDays(-2))));
                        DateTime closeTime = SafeParseDate(t.closeTime, SafeParseDate(t.close_time, SafeParseDate(t.time, DateTime.Now.AddDays(-1))));

                        decimal comm = 0;
                        if (t.commission != null) decimal.TryParse(t.commission.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out comm);

                        decimal swap = 0;
                        if (t.swap != null) decimal.TryParse(t.swap.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out swap);

                        decimal netP = 0;
                        if (t.netProfit != null) decimal.TryParse(t.netProfit.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out netP);

                        decimal? sl = null;
                        if (t.stopLoss != null)
                        {
                            decimal sVal;
                            if (decimal.TryParse(t.stopLoss.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out sVal) && sVal > 0)
                            {
                                sl = sVal;
                            }
                        }

                        decimal? tp = null;
                        if (t.takeProfit != null)
                        {
                            decimal pVal;
                            if (decimal.TryParse(t.takeProfit.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out pVal) && pVal > 0)
                            {
                                tp = pVal;
                            }
                        }

                        snapshot.MatchedTrades.Add(new Mt5MatchedTradeDto
                        {
                            TicketId = t.ticketId != null ? t.ticketId.ToString() : $"MT5_{dealId}",
                            DealId = dealId,
                            PositionId = posId,
                            Symbol = sym,
                            TradeType = tType,
                            Volume = vol,
                            OpenPrice = openPrice,
                            ClosePrice = closePrice,
                            OpenTime = openTime,
                            CloseTime = closeTime,
                            Commission = comm,
                            Swap = swap,
                            NetProfit = netP,
                            StopLoss = sl,
                            TakeProfit = tp,
                            Comment = t.comment != null ? t.comment.ToString() : "",
                            Notes = t.formattedNotes != null ? t.formattedNotes.ToString() : $"MT5 Deal #{dealId}"
                        });
                    }
                }

                return snapshot;
            }
            catch
            {
                return null;
            }
        }
    }
}
