using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Web.Http;
using Newtonsoft.Json;
using Project;
using ProjectAPI.Security;
using ProjectAPI.Services.Gemini;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/ai")]
    public class AiCoachController : ApiController
    {
        private readonly IGeminiAiService _geminiService;

        public AiCoachController() : this(GeminiAiService.Instance)
        {
        }

        public AiCoachController(IGeminiAiService geminiService)
        {
            _geminiService = geminiService ?? throw new ArgumentNullException(nameof(geminiService));
        }

        /// <summary>
        /// Analyzes a closed trade against its strategy rules using Google Gemini AI,
        /// scores playbook adherence, detects psychological mistakes, and persists MistakeTags.
        /// </summary>
        [HttpPost]
        [Route("analyze-trade/{tradeId:int}")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> AnalyzeTrade(int tradeId)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized.", StatusCode = 401 });
                }

                if (tradeId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Invalid trade ID.", StatusCode = 400 });
                }

                using (var db = new MyTradeLabContext())
                {
                    var trade = await (from t in db.Trades
                                       join a in db.TradingAccounts on t.TradingAccountId equals a.TradingAccountId
                                       where t.TradeId == tradeId && (isSuperAdmin || a.CreatedBy == callerId)
                                       select t).FirstOrDefaultAsync().ConfigureAwait(false);

                    if (trade == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = $"Trade #{tradeId} not found or access denied.", StatusCode = 404 });
                    }

                    // Hybrid Safe Approach: Option A + Option C
                    Strategy strategy = null;
                    if (trade.StrategyId.HasValue && trade.StrategyId.Value > 0)
                    {
                        strategy = await db.Strategies.FirstOrDefaultAsync(s => s.StrategyId == trade.StrategyId.Value).ConfigureAwait(false);
                    }

                    if (strategy == null && !string.IsNullOrWhiteSpace(trade.SetupStrategy))
                    {
                        string setupName = trade.SetupStrategy.Trim();
                        strategy = await db.Strategies.FirstOrDefaultAsync(s => s.Name.ToLower() == setupName.ToLower()).ConfigureAwait(false);
                    }

                    if (strategy == null)
                    {
                        // Fallback Option C: Construct dynamic strategy from Trade & AccountRule
                        var accountRule = await db.AccountRules.FirstOrDefaultAsync(r => r.TradingAccountId == trade.TradingAccountId).ConfigureAwait(false);
                        string stratName = !string.IsNullOrWhiteSpace(trade.SetupStrategy) ? trade.SetupStrategy.Trim() : "Discretionary Price Action";

                        strategy = new Strategy
                        {
                            StrategyId = 0,
                            Name = stratName,
                            Description = "Automated fallback playbook derived from trade parameters and risk rules.",
                            Timeframe = "Intraday",
                            EntryRules = $"Setup criteria logged as '{stratName}'. Invalidation strictly respected.",
                            ExitRules = "Planned technical exit or defined risk-to-reward target.",
                            RiskRules = accountRule != null 
                                ? $"Max Daily Loss: {accountRule.MaxDailyLossPercent ?? 5}%, Max Overall Drawdown: {accountRule.MaxOverallDrawdownPercent ?? 10}%."
                                : "Standard institutional risk: maximum 1% account risk per trade.",
                            MaxRiskPerTradePercent = 1.00m,
                            TargetRMultiple = 2.00m
                        };
                    }

                    // Execute Gemini Institutional Analysis
                    var review = await _geminiService.AnalyzeTradeAsync(trade, strategy).ConfigureAwait(false);

                    // Persist MistakeTags and Strategy link back to Trade
                    trade.MistakeTags = review.MistakeTags;
                    if (trade.StrategyId == null && strategy.StrategyId > 0)
                    {
                        trade.StrategyId = strategy.StrategyId;
                    }
                    trade.UpdatedDate = DateTime.UtcNow;
                    trade.UpdatedBy = callerId;
                    await db.SaveChangesAsync().ConfigureAwait(false);

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        Review = review,
                        StrategyName = strategy.Name,
                        StatusCode = 200
                    });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new
                {
                    Message = "AI trade review failed: " + ex.Message,
                    StatusCode = 400
                });
            }
        }

        /// <summary>
        /// Generates weekly debrief across past 7 days of trades evaluating emotional resilience,
        /// capital preservation, and tactical focus for the coming week.
        /// </summary>
        [HttpPost]
        [Route("weekly-debrief")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> WeeklyDebrief()
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized.", StatusCode = 401 });
                }

                DateTime weekAgo = DateTime.UtcNow.AddDays(-7);
                using (var db = new MyTradeLabContext())
                {
                    var weeklyTrades = await (from t in db.Trades
                                              join a in db.TradingAccounts on t.TradingAccountId equals a.TradingAccountId
                                              where (isSuperAdmin || a.CreatedBy == callerId)
                                              && (t.CloseTime >= weekAgo || t.OpenTime >= weekAgo)
                                              orderby t.CloseTime descending
                                              select t).ToListAsync().ConfigureAwait(false);

                    // Calculate or fetch current drawdown
                    decimal maxDrawdown = 0m;
                    var snapshots = await (from s in db.AccountSnapshots
                                           join a in db.TradingAccounts on s.TradingAccountId equals a.TradingAccountId
                                           where (isSuperAdmin || a.CreatedBy == callerId)
                                           && s.SnapshotTimeUtc >= weekAgo
                                           orderby s.SnapshotTimeUtc ascending
                                           select s).ToListAsync().ConfigureAwait(false);

                    if (snapshots.Count > 1)
                    {
                        decimal peak = snapshots[0].Equity;
                        foreach (var snap in snapshots)
                        {
                            if (snap.Equity > peak) peak = snap.Equity;
                            if (peak > 0)
                            {
                                decimal dd = ((peak - snap.Equity) / peak) * 100m;
                                if (dd > maxDrawdown) maxDrawdown = dd;
                            }
                        }
                    }

                    var debrief = await _geminiService.GenerateWeeklyDebriefAsync(weeklyTrades, Math.Round(maxDrawdown, 2)).ConfigureAwait(false);

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        Debrief = debrief,
                        StatusCode = 200
                    });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new
                {
                    Message = "Weekly debrief generation failed: " + ex.Message,
                    StatusCode = 400
                });
            }
        }

        /// <summary>
        /// Natural Language Journal Assistant & Behavioral RAG.
        /// Accepts a trader query and contextually analyzes recent journal executions, sessions, and flaw tags.
        /// </summary>
        [HttpPost]
        [Route("chat")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> Chat([FromBody] object rawPayload)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized.", StatusCode = 401 });
                }

                AiChatRequestDto request = null;
                if (rawPayload != null)
                {
                    string raw = rawPayload.ToString();
                    if (raw.Contains("\"request\""))
                    {
                        try
                        {
                            dynamic reqObj = JsonConvert.DeserializeObject(raw);
                            if (reqObj != null && reqObj.request != null)
                            {
                                string reqStr = reqObj.request.ToString();
                                if (!string.IsNullOrWhiteSpace(reqStr) && !reqStr.TrimStart().StartsWith("{"))
                                {
                                    raw = CryptoJs.Decrypt(reqStr, CryptoJs.key, CryptoJs.iv);
                                }
                                else raw = reqStr;
                            }
                        }
                        catch { }
                    }
                    try
                    {
                        request = JsonConvert.DeserializeObject<AiChatRequestDto>(raw);
                    }
                    catch { }
                }

                string query = request?.Query;
                int? accountId = request?.AccountId;

                if (string.IsNullOrWhiteSpace(query))
                {
                    query = "Provide an overall diagnostic breakdown of my trading performance, win rates across sessions, and behavioral leaks.";
                }

                // If accountId is specified, verify server-side ownership
                if (accountId.HasValue && accountId.Value > 0)
                {
                    using (var db = new MyTradeLabContext())
                    {
                        bool ownsAccount = await db.TradingAccounts.AnyAsync(a => a.TradingAccountId == accountId.Value && (isSuperAdmin || a.CreatedBy == callerId)).ConfigureAwait(false);
                        if (!ownsAccount)
                        {
                            return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied to the specified trading account.", StatusCode = 403 });
                        }
                    }
                }

                var response = await GeminiChatService.Instance.QueryJournalAsync(
                    query, 
                    callerId, 
                    isSuperAdmin, 
                    accountId, 
                    request?.ConversationHistory,
                    null,
                    request?.Symbol,
                    request?.Timeframe,
                    request?.StrategyId,
                    request?.ProviderPreference).ConfigureAwait(false);

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    Success = true,
                    Data = response,
                    StatusCode = 200
                });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new
                {
                    Message = "AI chat query failed: " + ex.Message,
                    StatusCode = 400
                });
            }
        }

        /// <summary>
        /// Period Review Analysis (Daily, Weekly, Monthly, or Custom Range)
        /// with Evidence-Based Scoring and Behavioral Flaw Diagnostics.
        /// </summary>
        [HttpPost]
        [Route("period-review")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> PeriodReview([FromBody] ProjectAPI.Services.Mentor.MentorAnalysisPeriodRequest request)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized.", StatusCode = 401 });
                }

                DateTime startUtc = request?.StartDateUtc ?? DateTime.UtcNow.AddDays(-7);
                DateTime endUtc = request?.EndDateUtc ?? DateTime.UtcNow;
                if (endUtc <= startUtc) endUtc = startUtc.AddDays(7);

                using (var db = new MyTradeLabContext())
                {
                    var query = from t in db.Trades
                                join a in db.TradingAccounts on t.TradingAccountId equals a.TradingAccountId
                                where (isSuperAdmin || a.CreatedBy == callerId)
                                && (t.OpenTime >= startUtc && t.OpenTime <= endUtc)
                                select t;

                    if (request?.TradingAccountId.HasValue == true && request.TradingAccountId.Value > 0)
                    {
                        query = query.Where(t => t.TradingAccountId == request.TradingAccountId.Value);
                    }

                    var trades = await query.OrderByDescending(t => t.CloseTime ?? t.OpenTime).ToListAsync().ConfigureAwait(false);

                    var report = await ProjectAPI.Services.Mentor.AiTradeMentorService.Instance
                        .GeneratePeriodReportAsync(trades, startUtc, endUtc)
                        .ConfigureAwait(false);

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        Data = report,
                        StatusCode = 200
                    });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new
                {
                    Message = "Period review analysis failed: " + ex.Message,
                    StatusCode = 400
                });
            }
        }

        public class LiveGuardianRequestDto
        {
            public int? TradingAccountId { get; set; }
            public string ProductSymbol { get; set; }
        }

        /// <summary>
        /// Real-Time Live Position Guardian Copilot for Delta Exchange open positions.
        /// Grounds Gemini AI with live Delta open position metrics, liquidation distance, margin usage, and journal history.
        /// </summary>
        [HttpPost]
        [Route("live-guardian")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> LiveGuardian([FromBody] object rawPayload)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized.", StatusCode = 401 });
                }

                LiveGuardianRequestDto request = null;
                if (rawPayload != null)
                {
                    string raw = rawPayload.ToString();
                    if (raw.Contains("\"request\""))
                    {
                        try
                        {
                            dynamic reqObj = JsonConvert.DeserializeObject(raw);
                            if (reqObj != null && reqObj.request != null)
                            {
                                string reqStr = reqObj.request.ToString();
                                if (!string.IsNullOrWhiteSpace(reqStr) && !reqStr.TrimStart().StartsWith("{"))
                                {
                                    raw = CryptoJs.Decrypt(reqStr, CryptoJs.key, CryptoJs.iv);
                                }
                                else raw = reqStr;
                            }
                        }
                        catch { }
                    }
                    try
                    {
                        request = JsonConvert.DeserializeObject<LiveGuardianRequestDto>(raw);
                    }
                    catch { }
                }

                int? accountId = request?.TradingAccountId;
                string filterSymbol = request?.ProductSymbol;

                using (var db = new MyTradeLabContext())
                {
                    var accQuery = db.TradingAccounts.Where(a => (isSuperAdmin || a.CreatedBy == callerId) && a.Status == 1);
                    if (accountId.HasValue && accountId.Value > 0)
                    {
                        accQuery = accQuery.Where(a => a.TradingAccountId == accountId.Value);
                    }
                    var accounts = await accQuery.ToListAsync().ConfigureAwait(false);
                    var accountIds = accounts.Select(a => a.TradingAccountId).ToList();

                    if (accountIds.Count == 0)
                    {
                        return Request.CreateResponse(HttpStatusCode.OK, new
                        {
                            Success = true,
                            Data = new AiChatResponseDto
                            {
                                Query = "Live Position Guardian",
                                DirectAnswer = "No active trading accounts found for this user.",
                                QuantitativeSupportingData = "",
                                IdentifiedBehavioralLeak = "",
                                CorrectiveRecommendations = new List<string> { "Connect your Delta Exchange account first." }
                            },
                            StatusCode = 200
                        });
                    }

                    var posQuery = db.DeltaExchangePositions.Where(p => accountIds.Contains(p.TradingAccountId) && p.Size != 0);
                    if (!string.IsNullOrWhiteSpace(filterSymbol))
                    {
                        posQuery = posQuery.Where(p => p.ProductSymbol == filterSymbol);
                    }
                    var openPositions = await posQuery.OrderByDescending(p => p.UpdatedTimeUtc).ToListAsync().ConfigureAwait(false);

                    if (openPositions.Count == 0)
                    {
                        return Request.CreateResponse(HttpStatusCode.OK, new
                        {
                            Success = true,
                            Data = new AiChatResponseDto
                            {
                                Query = "Live Position Guardian",
                                DirectAnswer = "You are currently flat on Delta Exchange with zero open positions. Capital is protected.",
                                QuantitativeSupportingData = $"Monitored accounts: {accounts.Count}",
                                IdentifiedBehavioralLeak = "",
                                CorrectiveRecommendations = new List<string> { "Review your Pre-Market Plan before initiating the next trade." }
                            },
                            StatusCode = 200
                        });
                    }

                    var accMap = accounts.ToDictionary(a => a.TradingAccountId);
                    var posSummaries = openPositions.Select(p =>
                    {
                        accMap.TryGetValue(p.TradingAccountId, out var a);
                        string side = p.Size >= 0 ? "LONG" : "SHORT";
                        string liqText = p.LiquidationPrice.HasValue && p.MarkPrice > 0
                            ? $"Liq={p.LiquidationPrice.Value:0.##} ({Math.Abs(p.MarkPrice - p.LiquidationPrice.Value) / p.MarkPrice * 100m:0.##}% away)"
                            : "Liq=N/A";
                        decimal eq = a != null && a.CurrentEquity > 0 ? a.CurrentEquity : (a?.CurrentBalance ?? 0m);
                        decimal marginPct = eq > 0 ? (p.Margin / eq * 100m) : 0m;
                        return $"{p.ProductSymbol} {side} Size={Math.Abs(p.Size):0.####} Entry={p.EntryPrice:0.##} Mark={p.MarkPrice:0.##} uPnL={p.UnrealizedPnl:0.##} Margin={p.Margin:0.##} ({marginPct:0.#}% of equity) {liqText}";
                    }).ToList();

                    decimal totalUnrealized = openPositions.Sum(p => p.UnrealizedPnl);
                    decimal totalMargin = openPositions.Sum(p => p.Margin);
                    decimal totalEq = accounts.Sum(a => a.CurrentEquity > 0 ? a.CurrentEquity : a.CurrentBalance);

                    string guardianPrompt =
                        "Live Position Guardian Copilot Audit requested. Evaluate my currently OPEN Delta Exchange position(s) against my historical performance and behavioral patterns. " +
                        "Be crisp, actionable, and risk-first (Hold / Trim / Tighten SL / Exit warning). " +
                        $"LIVE OPEN POSITIONS: {string.Join(" | ", posSummaries)}. " +
                        $"PORTFOLIO SNAPSHOT: TotalEquity={totalEq:0.##}, TotalMarginUsed={totalMargin:0.##}, TotalUnrealizedPnL={totalUnrealized:0.##}.";

                    var aiResponse = await GeminiChatService.Instance.QueryJournalAsync(
                        guardianPrompt,
                        callerId,
                        isSuperAdmin,
                        accountId,
                        null).ConfigureAwait(false);

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        Data = aiResponse,
                        StatusCode = 200
                    });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new
                {
                    Message = "Live Guardian analysis failed: " + ex.Message,
                    StatusCode = 400
                });
            }
        }

        /// <summary>
        /// Real-Time AI Trade Plan &amp; Target Monitor (SL / TP1 / TP2 + Exit Rules) grounded in chart candles + live Delta positions.
        /// Strictly read-only advisory.
        /// </summary>
        [HttpPost]
        [Route("live-trade-plan")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> LiveTradePlan([FromBody] ProjectAPI.Services.Gemini.LiveTradePlanRequestDto request)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized.", StatusCode = 401 });
                }

                ProjectAPI.Services.Gemini.LiveTradePositionContextDto matchedPos = null;
                using (var db = new MyTradeLabContext())
                {
                    var accQuery = db.TradingAccounts.Where(a => (isSuperAdmin || a.CreatedBy == callerId) && a.Status == 1);
                    if (request?.TradingAccountId.HasValue == true && request.TradingAccountId.Value > 0)
                    {
                        accQuery = accQuery.Where(a => a.TradingAccountId == request.TradingAccountId.Value);
                    }
                    var accounts = await accQuery.ToListAsync().ConfigureAwait(false);
                    var accIds = accounts.Select(a => a.TradingAccountId).ToList();

                    if (accIds.Count > 0)
                    {
                        var openPositions = await db.DeltaExchangePositions
                            .Where(p => accIds.Contains(p.TradingAccountId) && p.Size != 0)
                            .OrderByDescending(p => p.UpdatedTimeUtc)
                            .ToListAsync()
                            .ConfigureAwait(false);

                        string reqNorm = NormalizeChartSymbolForMatch(request?.ProductSymbol ?? request?.Symbol);
                        var pos = openPositions.FirstOrDefault(p =>
                            string.IsNullOrEmpty(reqNorm) ||
                            NormalizeChartSymbolForMatch(p.ProductSymbol) == reqNorm ||
                            NormalizeChartSymbolForMatch(p.ProductSymbol).Contains(reqNorm) ||
                            reqNorm.Contains(NormalizeChartSymbolForMatch(p.ProductSymbol)));

                        if (pos != null)
                        {
                            var acc = accounts.FirstOrDefault(a => a.TradingAccountId == pos.TradingAccountId);
                            matchedPos = new ProjectAPI.Services.Gemini.LiveTradePositionContextDto
                            {
                                ProductSymbol = pos.ProductSymbol,
                                Size = pos.Size,
                                EntryPrice = pos.EntryPrice,
                                MarkPrice = pos.MarkPrice,
                                LiquidationPrice = pos.LiquidationPrice,
                                UnrealizedPnl = pos.UnrealizedPnl,
                                Currency = acc?.Currency ?? "INR"
                            };
                        }
                    }
                }

                var plan = await GeminiChatService.Instance
                    .AnalyzeLiveTradePlanAsync(request, matchedPos, callerId)
                    .ConfigureAwait(false);

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    Success = true,
                    Data = plan,
                    StatusCode = 200
                });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new
                {
                    Message = "Live AI trade plan failed: " + ex.Message,
                    StatusCode = 400
                });
            }
        }

        private static string NormalizeChartSymbolForMatch(string sym)
        {
            if (string.IsNullOrWhiteSpace(sym)) return "";
            string s = sym.ToUpperInvariant().Trim();
            if (s.Contains(":")) s = s.Split(':')[1];
            s = s.Replace("/", "").Replace("-", "").Replace("_", "").Replace(".", "");
            if (s.EndsWith("PERP")) s = s.Substring(0, s.Length - 4);
            if (s.EndsWith("DELTA")) s = s.Substring(0, s.Length - 5);
            if (s == "XAUTUSD" || s == "XAUTUSDT" || s == "GOLD") return "XAUUSD";
            if (s.EndsWith("USDT") && s.Length > 4) s = s.Substring(0, s.Length - 1);
            return s;
        }
    }
}
