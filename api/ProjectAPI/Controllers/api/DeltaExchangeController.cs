using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Web.Http;
using Newtonsoft.Json;
using Project;
using Project.DeltaExchange;
using ProjectAPI.Security;
using ProjectAPI.Services.DeltaExchange;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/DeltaExchange")]
    public class DeltaExchangeController : ApiController
    {
        private static readonly ConcurrentDictionary<int, Tuple<DateTime, List<DeltaOrder>>> ActiveOrdersCache =
            new ConcurrentDictionary<int, Tuple<DateTime, List<DeltaOrder>>>();

        private readonly DeltaExchangeAccountService _accountService;
        private readonly DeltaExchangeSyncService _syncService;

        public DeltaExchangeController()
        {
            ExecutionGuard.AssertExecutionProhibited();
            _accountService = new DeltaExchangeAccountService();
            _syncService = new DeltaExchangeSyncService();
        }

        public class DeltaFilterRequestDto
        {
            public int TradingAccountId { get; set; }
            public string Symbol { get; set; }
            public bool ForceInitial { get; set; }
            public bool RefreshIfStale { get; set; }
        }

        public class GuardianAlertDto
        {
            public string Severity { get; set; } // CRITICAL, WARNING, INFO
            public string Code { get; set; }
            public string Title { get; set; }
            public string Message { get; set; }
            public string Symbol { get; set; }
        }

        public class LiveDeltaPositionDto
        {
            public int PositionId { get; set; }
            public int TradingAccountId { get; set; }
            public string AccountName { get; set; }
            public string Broker { get; set; }
            public string Currency { get; set; }
            public string Environment { get; set; }
            public string ProductSymbol { get; set; }
            public string Side { get; set; }
            public decimal Size { get; set; }
            public decimal AbsSize { get; set; }
            public decimal EntryPrice { get; set; }
            public decimal MarkPrice { get; set; }
            public decimal? LiquidationPrice { get; set; }
            public decimal? LiquidationDistancePercent { get; set; }
            public decimal Margin { get; set; }
            public decimal MarginUsagePercent { get; set; }
            public decimal UnrealizedPnl { get; set; }
            public decimal RealizedPnl { get; set; }
            public int SymbolTradeCount { get; set; }
            public decimal SymbolWinRate { get; set; }
            public decimal SymbolNetProfit { get; set; }
            public DateTime UpdatedTimeUtc { get; set; }
            public List<GuardianAlertDto> Alerts { get; set; } = new List<GuardianAlertDto>();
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

        [HttpPost]
        [Route("TestConnection")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> TestConnection(RequestModel requestModel)
        {
            try
            {
                var dto = ParseRequest<DeltaExchangeConnectRequest>(requestModel);
                if (dto == null) return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = "Invalid request payload." });

                var service = new DeltaExchangeService(dto.Environment);
                var result = await service.ValidateConnectionAsync(dto.ApiKey, dto.ApiSecret).ConfigureAwait(false);

                if (result.Success && result.Result != null)
                {
                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        Message = $"Connection successful! Authenticated as User ID {result.Result.Id} ({result.Result.Email ?? result.Result.Username ?? "Delta User"}).",
                        UserId = result.Result.Id,
                        Environment = service.EnvironmentName,
                        BaseUrl = service.BaseUrl
                    });
                }

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    Success = false,
                    Message = result.Error?.Message ?? "Authentication failed with Delta Exchange. Check API Key & Secret."
                });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Success = false, Message = ex.Message });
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
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Success = false, Message = "Unauthorized." });

                var dto = ParseRequest<DeltaExchangeConnectRequest>(requestModel);
                if (dto == null) return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = "Invalid payload." });

                var summary = await _accountService.ConnectAccountAsync(callerId, dto, isSuperAdmin).ConfigureAwait(false);
                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Message = "Delta Exchange account connected successfully.", Account = summary });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message });
            }
        }

        [HttpPost]
        [Route("Accounts")]
        [JwtAuthentication]
        public HttpResponseMessage GetAccounts(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Success = false, Message = "Unauthorized." });

                var list = _accountService.GetUserAccounts(callerId, isSuperAdmin);
                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Accounts = list });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Success = false, Message = ex.Message });
            }
        }

        [HttpPost]
        [Route("AccountDetails")]
        [JwtAuthentication]
        public HttpResponseMessage GetAccountDetails(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Success = false, Message = "Unauthorized." });

                var filter = ParseRequest<DeltaFilterRequestDto>(requestModel);
                if (filter == null || filter.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = "TradingAccountId is required." });
                }

                var details = _accountService.GetAccountDetails(callerId, filter.TradingAccountId, isSuperAdmin);
                if (details == null) return Request.CreateResponse(HttpStatusCode.NotFound, new { Success = false, Message = "Account not found." });

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Account = details });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Success = false, Message = ex.Message });
            }
        }

        [HttpPost]
        [Route("DisconnectAccount")]
        [JwtAuthentication]
        public HttpResponseMessage DisconnectAccount(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Success = false, Message = "Unauthorized." });

                var filter = ParseRequest<DeltaFilterRequestDto>(requestModel);
                if (filter == null || filter.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = "TradingAccountId is required." });
                }

                bool disconnected = _accountService.DisconnectAccount(callerId, filter.TradingAccountId, isSuperAdmin);
                return Request.CreateResponse(HttpStatusCode.OK, new { Success = disconnected, Message = disconnected ? "Delta Exchange account disconnected." : "Account not found." });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message });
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
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Success = false, Message = "Unauthorized." });

                var filter = ParseRequest<DeltaFilterRequestDto>(requestModel);
                if (filter == null || filter.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = "TradingAccountId is required." });
                }

                var result = await _syncService.SynchronizeAccountAsync(callerId, filter.TradingAccountId, filter.ForceInitial, isSuperAdmin).ConfigureAwait(false);
                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Result = result });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message });
            }
        }

        [HttpPost]
        [Route("Positions")]
        [JwtAuthentication]
        public HttpResponseMessage GetPositions(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                var filter = ParseRequest<DeltaFilterRequestDto>(requestModel);
                if (filter == null || filter.TradingAccountId <= 0) return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = "TradingAccountId is required." });

                using (var db = new MyTradeLabContext())
                {
                    var account = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == filter.TradingAccountId);
                    if (account == null) return Request.CreateResponse(HttpStatusCode.NotFound, new { Success = false, Message = "Account not found." });
                    if (!isSuperAdmin && account.CreatedBy != callerId) return Request.CreateResponse(HttpStatusCode.Forbidden, new { Success = false, Message = "Access denied." });

                    var positions = db.DeltaExchangePositions.Where(p => p.TradingAccountId == filter.TradingAccountId).ToList();
                    return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Positions = positions });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Success = false, Message = ex.Message });
            }
        }

        [HttpPost]
        [Route("LivePositions")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> GetLivePositions(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Success = false, Message = "Unauthorized." });
                }

                var filter = ParseRequest<DeltaFilterRequestDto>(requestModel) ?? new DeltaFilterRequestDto();

                List<int> targetAccountIds;
                using (var db = new MyTradeLabContext())
                {
                    var deltaQuery = from d in db.DeltaExchangeAccounts
                                     join a in db.TradingAccounts on d.TradingAccountId equals a.TradingAccountId
                                     where (isSuperAdmin || a.CreatedBy == callerId)
                                        && a.Status == 1
                                        && d.ConnectionStatus == "CONNECTED"
                                     select new { d.TradingAccountId, d.LastSyncTimeUtc };

                    if (filter.TradingAccountId > 0)
                    {
                        var specific = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == filter.TradingAccountId);
                        if (specific == null) return Request.CreateResponse(HttpStatusCode.NotFound, new { Success = false, Message = "Account not found." });
                        if (!isSuperAdmin && specific.CreatedBy != callerId) return Request.CreateResponse(HttpStatusCode.Forbidden, new { Success = false, Message = "Access denied." });

                        deltaQuery = deltaQuery.Where(x => x.TradingAccountId == filter.TradingAccountId);
                    }

                    var candidateAccounts = deltaQuery.ToList();
                    targetAccountIds = candidateAccounts.Select(x => x.TradingAccountId).ToList();

                    if (filter.RefreshIfStale && candidateAccounts.Count > 0)
                    {
                        var staleCutoff = DateTime.UtcNow.AddSeconds(-8);
                        foreach (var acc in candidateAccounts.Where(x => !x.LastSyncTimeUtc.HasValue || x.LastSyncTimeUtc.Value < staleCutoff))
                        {
                            try
                            {
                                await _syncService.SynchronizeAccountAsync(callerId, acc.TradingAccountId, forceInitial: false, isSuperAdmin: isSuperAdmin).ConfigureAwait(false);
                            }
                            catch
                            {
                                // Fallback to latest DB snapshot if Delta API is unreachable or rate-limited
                            }
                        }
                    }
                }

                using (var db = new MyTradeLabContext())
                {
                    if (targetAccountIds.Count == 0)
                    {
                        return Request.CreateResponse(HttpStatusCode.OK, new
                        {
                            Success = true,
                            Positions = new List<LiveDeltaPositionDto>(),
                            TotalFloatingPnl = 0m,
                            LastSyncTimeUtc = (DateTime?)null,
                            Guardian = new
                            {
                                Status = "SAFE",
                                Headline = "No connected Delta Exchange accounts found.",
                                TotalOpenPositions = 0,
                                TotalMarginUsed = 0m,
                                TotalUnrealizedPnl = 0m,
                                TodayRealizedPnl = 0m,
                                DailyNetExposure = 0m,
                                Alerts = new List<GuardianAlertDto>()
                            }
                        });
                    }

                    var accountsMap = db.TradingAccounts
                        .Where(a => targetAccountIds.Contains(a.TradingAccountId))
                        .ToList()
                        .ToDictionary(a => a.TradingAccountId);

                    var deltaAccMap = db.DeltaExchangeAccounts
                        .Where(d => targetAccountIds.Contains(d.TradingAccountId))
                        .ToList()
                        .ToDictionary(d => d.TradingAccountId);

                    var rawPositions = db.DeltaExchangePositions
                        .Where(p => targetAccountIds.Contains(p.TradingAccountId) && p.Size != 0)
                        .OrderByDescending(p => p.UpdatedTimeUtc)
                        .ToList();

                    DateTime todayUtcStart = DateTime.UtcNow.Date;
                    DateTime recentWindowUtc = DateTime.UtcNow.AddMinutes(-30);

                    var recentClosedTrades = db.Trades
                        .Where(t => targetAccountIds.Contains(t.TradingAccountId) && t.ClosePrice != null && t.Status != 0)
                        .OrderByDescending(t => t.CloseTime ?? t.OpenTime)
                        .Take(200)
                        .ToList();

                    var recentFills = db.DeltaExchangeFills
                        .Where(f => targetAccountIds.Contains(f.TradingAccountId) && f.ExecutionTimeUtc >= recentWindowUtc)
                        .OrderByDescending(f => f.ExecutionTimeUtc)
                        .ToList();

                    decimal todayRealizedPnl = recentClosedTrades
                        .Where(t => (t.CloseTime ?? t.OpenTime) >= todayUtcStart)
                        .Sum(t => t.NetProfit);

                    decimal totalEquity = accountsMap.Values.Sum(a => a.CurrentEquity > 0 ? a.CurrentEquity : a.CurrentBalance);
                    decimal totalBalance = accountsMap.Values.Sum(a => a.CurrentBalance);
                    decimal totalMarginUsed = 0m;
                    decimal totalUnrealizedPnl = 0m;

                    var liveDtos = new List<LiveDeltaPositionDto>();
                    var globalAlerts = new List<GuardianAlertDto>();
                    var activeOrdersOut = new List<object>();

                    foreach (var dAcc in deltaAccMap.Values)
                    {
                        try
                        {
                            List<DeltaOrder> ordersForAcc = null;
                            if (ActiveOrdersCache.TryGetValue(dAcc.TradingAccountId, out var cached) &&
                                (DateTime.UtcNow - cached.Item1).TotalSeconds < 10)
                            {
                                ordersForAcc = cached.Item2;
                            }
                            else if (!string.IsNullOrWhiteSpace(dAcc.ApiKey) && !string.IsNullOrWhiteSpace(dAcc.EncryptedApiSecret))
                            {
                                var svc = new DeltaExchangeService(dAcc.Environment);
                                string secret = DeltaExchangeCredentialCrypto.Decrypt(dAcc.EncryptedApiSecret);
                                var ordResp = await svc.GetActiveOrdersAsync(dAcc.ApiKey, secret).ConfigureAwait(false);
                                if (ordResp != null && ordResp.Success && ordResp.Result != null)
                                {
                                    ordersForAcc = ordResp.Result;
                                    ActiveOrdersCache[dAcc.TradingAccountId] = Tuple.Create(DateTime.UtcNow, ordersForAcc);
                                }
                            }

                            if (ordersForAcc != null)
                            {
                                foreach (var ord in ordersForAcc)
                                {
                                    var posForSym = rawPositions.FirstOrDefault(p =>
                                        p.TradingAccountId == dAcc.TradingAccountId &&
                                        string.Equals(p.ProductSymbol, ord.ProductSymbol, StringComparison.OrdinalIgnoreCase));

                                    string stopType = (ord.StopOrderType ?? "").ToLowerInvariant();
                                    string orderType = (ord.OrderType ?? "").ToLowerInvariant();

                                    // 1. If explicit stop_order_type or standalone limit/stop price exists
                                    decimal? primaryPrice = ord.StopPrice ?? ord.LimitPrice;
                                    if (primaryPrice.HasValue && primaryPrice.Value > 0)
                                    {
                                        string category;
                                        if (stopType.Contains("take_profit") || stopType.Contains("tp"))
                                        {
                                            category = "TP";
                                        }
                                        else if (stopType.Contains("stop_loss") || stopType.Contains("sl") || stopType.Contains("stop"))
                                        {
                                            category = "SL";
                                        }
                                        else if (ord.ReduceOnly == true && posForSym != null)
                                        {
                                            bool isLong = posForSym.Size >= 0;
                                            bool isFavorable = isLong
                                                ? (primaryPrice.Value > posForSym.EntryPrice && orderType.Contains("limit"))
                                                : (primaryPrice.Value < posForSym.EntryPrice && orderType.Contains("limit"));
                                            category = isFavorable ? "TP" : "SL";
                                        }
                                        else
                                        {
                                            category = (ord.ReduceOnly == true) ? "EXIT" : "LIMIT";
                                        }

                                        activeOrdersOut.Add(new
                                        {
                                            OrderId = ord.Id,
                                            TradingAccountId = dAcc.TradingAccountId,
                                            ProductSymbol = ord.ProductSymbol ?? "UNKNOWN",
                                            Side = (ord.Side ?? "").ToUpperInvariant(),
                                            Size = ord.Size,
                                            Price = primaryPrice.Value,
                                            Category = category,
                                            ReduceOnly = ord.ReduceOnly ?? false
                                        });
                                    }

                                    // 2. Also emit attached bracket TP/SL legs when present on the order
                                    decimal? tpBracket = ord.BracketTakeProfitPrice ?? ord.BracketTakeProfitLimitPrice;
                                    if (tpBracket.HasValue && tpBracket.Value > 0 && (!primaryPrice.HasValue || Math.Abs(tpBracket.Value - primaryPrice.Value) > 0.0001m))
                                    {
                                        activeOrdersOut.Add(new
                                        {
                                            OrderId = $"{ord.Id}_tp",
                                            TradingAccountId = dAcc.TradingAccountId,
                                            ProductSymbol = ord.ProductSymbol ?? "UNKNOWN",
                                            Side = (ord.Side ?? "").ToUpperInvariant(),
                                            Size = ord.Size,
                                            Price = tpBracket.Value,
                                            Category = "TP",
                                            ReduceOnly = true
                                        });
                                    }

                                    decimal? slBracket = ord.BracketStopLossPrice ?? ord.BracketStopLossLimitPrice;
                                    if (slBracket.HasValue && slBracket.Value > 0 && (!primaryPrice.HasValue || Math.Abs(slBracket.Value - primaryPrice.Value) > 0.0001m))
                                    {
                                        activeOrdersOut.Add(new
                                        {
                                            OrderId = $"{ord.Id}_sl",
                                            TradingAccountId = dAcc.TradingAccountId,
                                            ProductSymbol = ord.ProductSymbol ?? "UNKNOWN",
                                            Side = (ord.Side ?? "").ToUpperInvariant(),
                                            Size = ord.Size,
                                            Price = slBracket.Value,
                                            Category = "SL",
                                            ReduceOnly = true
                                        });
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    foreach (var pos in rawPositions)
                    {
                        accountsMap.TryGetValue(pos.TradingAccountId, out var acc);
                        deltaAccMap.TryGetValue(pos.TradingAccountId, out var dAcc);

                        decimal markPrice = pos.MarkPrice;
                        try
                        {
                            DeltaExchangeWebSocketService.Instance.SubscribeSymbol(pos.ProductSymbol);
                            var quote = DeltaExchangeWebSocketService.Instance.GetLatestQuote(pos.ProductSymbol);
                            if (quote.HasValue && quote.Value.LastPrice > 0)
                            {
                                markPrice = quote.Value.LastPrice;
                            }
                        }
                        catch { }

                        decimal absSize = Math.Abs(pos.Size);
                        decimal accEq = acc != null && acc.CurrentEquity > 0 ? acc.CurrentEquity : (acc?.CurrentBalance ?? 0m);
                        decimal marginPct = accEq > 0 ? Math.Round((pos.Margin / accEq) * 100m, 2) : 0m;

                        decimal? liqDistPct = null;
                        if (pos.LiquidationPrice.HasValue && pos.LiquidationPrice.Value > 0 && markPrice > 0)
                        {
                            liqDistPct = Math.Round((Math.Abs(markPrice - pos.LiquidationPrice.Value) / markPrice) * 100m, 2);
                        }

                        var symbolTrades = recentClosedTrades
                            .Where(t => string.Equals(t.Symbol, pos.ProductSymbol, StringComparison.OrdinalIgnoreCase))
                            .ToList();
                        int symCount = symbolTrades.Count;
                        int symWins = symbolTrades.Count(t => t.NetProfit > 0);
                        decimal symWinRate = symCount > 0 ? Math.Round(((decimal)symWins / symCount) * 100m, 1) : 0m;
                        decimal symNetPnl = symbolTrades.Sum(t => t.NetProfit);

                        var posAlerts = new List<GuardianAlertDto>();

                        if (liqDistPct.HasValue)
                        {
                            if (liqDistPct.Value <= 5m)
                            {
                                posAlerts.Add(new GuardianAlertDto
                                {
                                    Severity = "CRITICAL",
                                    Code = "LIQ_PROXIMITY",
                                    Symbol = pos.ProductSymbol,
                                    Title = "Liquidation Danger Zone",
                                    Message = $"{pos.ProductSymbol} mark price is only {liqDistPct.Value:0.##}% away from liquidation ({pos.LiquidationPrice.Value:0.##}). Reduce size or add protection immediately."
                                });
                            }
                            else if (liqDistPct.Value <= 12m)
                            {
                                posAlerts.Add(new GuardianAlertDto
                                {
                                    Severity = "WARNING",
                                    Code = "LIQ_WATCH",
                                    Symbol = pos.ProductSymbol,
                                    Title = "Tight Liquidation Buffer",
                                    Message = $"{pos.ProductSymbol} is {liqDistPct.Value:0.##}% from liquidation. Keep strict stop-loss discipline."
                                });
                            }
                        }

                        if (marginPct >= 40m)
                        {
                            posAlerts.Add(new GuardianAlertDto
                            {
                                Severity = "CRITICAL",
                                Code = "OVER_LEVERAGED",
                                Symbol = pos.ProductSymbol,
                                Title = "Extreme Margin Concentration",
                                Message = $"{marginPct:0.#}% of account equity is locked in {pos.ProductSymbol} margin. Position is heavily oversized."
                            });
                        }
                        else if (marginPct >= 25m)
                        {
                            posAlerts.Add(new GuardianAlertDto
                            {
                                Severity = "WARNING",
                                Code = "HIGH_MARGIN",
                                Symbol = pos.ProductSymbol,
                                Title = "Elevated Margin Usage",
                                Message = $"{pos.ProductSymbol} uses {marginPct:0.#}% of equity. Avoid scaling in."
                            });
                        }

                        // Detect potential tilt / averaging down / revenge re-entry
                        var lastSymTrade = symbolTrades.FirstOrDefault();
                        int recentSymFills = recentFills.Count(f => f.TradingAccountId == pos.TradingAccountId && string.Equals(f.ProductSymbol, pos.ProductSymbol, StringComparison.OrdinalIgnoreCase));
                        if (pos.UnrealizedPnl < 0 && recentSymFills >= 2)
                        {
                            posAlerts.Add(new GuardianAlertDto
                            {
                                Severity = "WARNING",
                                Code = "AVERAGING_DOWN",
                                Symbol = pos.ProductSymbol,
                                Title = "Possible Averaging Down",
                                Message = $"{recentSymFills} fills in the last 30m while {pos.ProductSymbol} is negative. Do not add to a losing trade."
                            });
                        }
                        else if (lastSymTrade != null && lastSymTrade.NetProfit < 0 && (lastSymTrade.CloseTime ?? lastSymTrade.OpenTime) >= recentWindowUtc)
                        {
                            posAlerts.Add(new GuardianAlertDto
                            {
                                Severity = "WARNING",
                                Code = "REVENGE_WINDOW",
                                Symbol = pos.ProductSymbol,
                                Title = "Post-Loss Re-Entry Window",
                                Message = $"Opened within 30m of a losing {pos.ProductSymbol} trade ({lastSymTrade.NetProfit:0.##}). Verify this is a valid playbook setup, not tilt."
                            });
                        }

                        if (symCount >= 5 && symWinRate < 35m && symNetPnl < 0)
                        {
                            posAlerts.Add(new GuardianAlertDto
                            {
                                Severity = "INFO",
                                Code = "WEAK_SYMBOL_EDGE",
                                Symbol = pos.ProductSymbol,
                                Title = "Low Historical Edge on Symbol",
                                Message = $"Your recent win rate on {pos.ProductSymbol} is {symWinRate:0.#}% across {symCount} trades."
                            });
                        }

                        totalMarginUsed += pos.Margin;
                        totalUnrealizedPnl += pos.UnrealizedPnl;
                        globalAlerts.AddRange(posAlerts);

                        liveDtos.Add(new LiveDeltaPositionDto
                        {
                            PositionId = pos.PositionId,
                            TradingAccountId = pos.TradingAccountId,
                            AccountName = acc?.AccountName ?? $"Delta #{pos.TradingAccountId}",
                            Broker = acc?.Broker ?? "Delta Exchange",
                            Currency = acc?.Currency ?? "INR",
                            Environment = dAcc?.Environment ?? "IndiaProduction",
                            ProductSymbol = pos.ProductSymbol,
                            Side = pos.Size >= 0 ? "LONG" : "SHORT",
                            Size = pos.Size,
                            AbsSize = absSize,
                            EntryPrice = pos.EntryPrice,
                            MarkPrice = markPrice,
                            LiquidationPrice = pos.LiquidationPrice,
                            LiquidationDistancePercent = liqDistPct,
                            Margin = pos.Margin,
                            MarginUsagePercent = marginPct,
                            UnrealizedPnl = pos.UnrealizedPnl,
                            RealizedPnl = pos.RealizedPnl,
                            SymbolTradeCount = symCount,
                            SymbolWinRate = symWinRate,
                            SymbolNetProfit = symNetPnl,
                            UpdatedTimeUtc = pos.UpdatedTimeUtc,
                            Alerts = posAlerts
                        });
                    }

                    decimal dailyNetExposure = todayRealizedPnl + totalUnrealizedPnl;
                    decimal baseCapital = totalBalance > 0 ? totalBalance : totalEquity;
                    if (baseCapital > 0 && dailyNetExposure < 0)
                    {
                        decimal dailyLossPct = Math.Round((Math.Abs(dailyNetExposure) / baseCapital) * 100m, 2);
                        if (dailyLossPct >= 5m)
                        {
                            globalAlerts.Insert(0, new GuardianAlertDto
                            {
                                Severity = "CRITICAL",
                                Code = "DAILY_LOSS_LIMIT",
                                Title = "Daily Drawdown Threshold Breached",
                                Message = $"Today's combined exposure is -{dailyLossPct:0.##}% of balance. Stop adding risk and protect capital."
                            });
                        }
                        else if (dailyLossPct >= 3m)
                        {
                            globalAlerts.Insert(0, new GuardianAlertDto
                            {
                                Severity = "WARNING",
                                Code = "DAILY_LOSS_WATCH",
                                Title = "Approaching Daily Loss Buffer",
                                Message = $"Today's combined exposure is -{dailyLossPct:0.##}% of balance. Tighten stops and avoid new entries."
                            });
                        }
                    }

                    string guardianStatus = "SAFE";
                    if (globalAlerts.Any(a => a.Severity == "CRITICAL")) guardianStatus = "DANGER";
                    else if (globalAlerts.Any(a => a.Severity == "WARNING")) guardianStatus = "CAUTION";

                    string headline = liveDtos.Count == 0
                        ? "Flat — no open Delta positions right now. Capital is 100% protected."
                        : (guardianStatus == "DANGER"
                            ? $"High risk detected across {liveDtos.Count} open Delta position(s). Immediate review advised."
                            : (guardianStatus == "CAUTION"
                                ? $"{liveDtos.Count} open Delta position(s) require active risk discipline."
                                : $"{liveDtos.Count} open Delta position(s) operating within healthy risk limits."));

                    DateTime? lastSync = deltaAccMap.Values
                        .Where(d => d.LastSyncTimeUtc.HasValue)
                        .Select(d => d.LastSyncTimeUtc)
                        .OrderByDescending(d => d)
                        .FirstOrDefault();

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        Positions = liveDtos,
                        ActiveOrders = activeOrdersOut,
                        TotalFloatingPnl = totalUnrealizedPnl,
                        LastSyncTimeUtc = lastSync,
                        Guardian = new
                        {
                            Status = guardianStatus,
                            Headline = headline,
                            TotalOpenPositions = liveDtos.Count,
                            TotalMarginUsed = totalMarginUsed,
                            TotalUnrealizedPnl = totalUnrealizedPnl,
                            TodayRealizedPnl = todayRealizedPnl,
                            DailyNetExposure = dailyNetExposure,
                            Alerts = globalAlerts.Take(8).ToList()
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Success = false, Message = ex.Message });
            }
        }

        [HttpPost]
        [Route("Fills")]
        [JwtAuthentication]
        public HttpResponseMessage GetFills(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                var filter = ParseRequest<DeltaFilterRequestDto>(requestModel);
                if (filter == null || filter.TradingAccountId <= 0) return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = "TradingAccountId is required." });

                using (var db = new MyTradeLabContext())
                {
                    var account = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == filter.TradingAccountId);
                    if (account == null) return Request.CreateResponse(HttpStatusCode.NotFound, new { Success = false, Message = "Account not found." });
                    if (!isSuperAdmin && account.CreatedBy != callerId) return Request.CreateResponse(HttpStatusCode.Forbidden, new { Success = false, Message = "Access denied." });

                    var fills = db.DeltaExchangeFills
                        .Where(f => f.TradingAccountId == filter.TradingAccountId)
                        .OrderByDescending(f => f.ExecutionTimeUtc)
                        .Take(100)
                        .ToList();

                    return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Fills = fills });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Success = false, Message = ex.Message });
            }
        }

        [HttpGet]
        [Route("Products")]
        public async Task<HttpResponseMessage> GetProducts()
        {
            try
            {
                var service = new DeltaExchangeService("IndiaProduction");
                var result = await service.GetProductsAsync().ConfigureAwait(false);
                return Request.CreateResponse(HttpStatusCode.OK, result);
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Success = false, Message = ex.Message });
            }
        }

        [HttpGet]
        [Route("Tickers")]
        public async Task<HttpResponseMessage> GetTickers()
        {
            try
            {
                var service = new DeltaExchangeService("IndiaProduction");
                var result = await service.GetAllTickersAsync().ConfigureAwait(false);
                return Request.CreateResponse(HttpStatusCode.OK, result);
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Success = false, Message = ex.Message });
            }
        }
    }
}
