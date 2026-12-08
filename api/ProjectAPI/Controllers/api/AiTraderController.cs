using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Web.Http;
using Project;
using Project.AiTraderClone;
using ProjectAPI.Security;
using ProjectAPI.Services;
using ProjectAPI.Services.AiTraderClone;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/ai-trader")]
    public class AiTraderController : ApiController
    {
        public class MarketScanRequestDto
        {
            public List<string> Symbols { get; set; }
            public string Timeframe { get; set; } = "M15";
        }

        public class RiskCheckRequestDto
        {
            public string Symbol { get; set; } = "XAUUSD";
            public string Direction { get; set; } = "BUY";
            public decimal? EntryPrice { get; set; }
            public decimal? StopLoss { get; set; }
            public decimal? TakeProfit { get; set; }
            public decimal AccountBalance { get; set; } = 10000m;
            public decimal RiskPercent { get; set; } = 1.0m;
            public int? TradingAccountId { get; set; }
            public int MaxTradesPerDay { get; set; } = 5;
            public decimal MinAcceptableRr { get; set; } = 1.5m;
        }

        public class RecordOutcomeRequestDto
        {
            public string AnalysisId { get; set; }
            public int? TradeId { get; set; }
            public string ActualOutcome { get; set; }
            public decimal? RealizedNetProfit { get; set; }
            public decimal? RealizedRMultiple { get; set; }
        }

        private async Task<bool> ValidateAccountAccessAsync(int callerId, bool isSuperAdmin, int? tradingAccountId)
        {
            if (!tradingAccountId.HasValue || tradingAccountId.Value <= 0) return true;
            using (var db = new MyTradeLabContext())
            {
                return await db.TradingAccounts
                    .AnyAsync(a => a.TradingAccountId == tradingAccountId.Value && (isSuperAdmin || a.CreatedBy == callerId))
                    .ConfigureAwait(false);
            }
        }

        [HttpGet]
        [Route("safety-status")]
        [JwtAuthentication]
        public HttpResponseMessage GetSafetyStatus()
        {
            ExecutionGuard.AssertExecutionProhibited();
            return Request.CreateResponse(HttpStatusCode.OK, new
            {
                Success = true,
                Data = new ExecutionSafetyStatusDto
                {
                    ActiveAiProvider = AiProviderRouter.Instance.ActiveProviderSummary,
                    TokenTelemetry = AiProviderRouter.Instance.GetTelemetrySnapshot()
                },
                StatusCode = 200
            });
        }

        [HttpGet]
        [Route("trading-dna")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> GetTradingDna([FromUri] int? tradingAccountId = null)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                if (!await ValidateAccountAccessAsync(callerId, isSuperAdmin, tradingAccountId).ConfigureAwait(false))
                    return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied to trading account.", StatusCode = 403 });

                var profile = await PersonalTradingBrainService.Instance
                    .BuildProfileForCallerAsync(callerId, isSuperAdmin, tradingAccountId)
                    .ConfigureAwait(false);

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    Success = true,
                    Data = profile.TradingDna,
                    Profile = profile,
                    StatusCode = 200
                });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("similar-setups")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> PostSimilarSetups([FromBody] SetupSimilarityQueryDto query, [FromUri] int? tradingAccountId = null)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                if (!await ValidateAccountAccessAsync(callerId, isSuperAdmin, tradingAccountId).ConfigureAwait(false))
                    return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied to trading account.", StatusCode = 403 });

                List<Trade> closedTrades = new List<Trade>();
                using (var db = new MyTradeLabContext())
                {
                    var accQuery = db.TradingAccounts.Where(a => isSuperAdmin || a.CreatedBy == callerId);
                    if (tradingAccountId.HasValue && tradingAccountId.Value > 0)
                        accQuery = accQuery.Where(a => a.TradingAccountId == tradingAccountId.Value);
                    var accIds = await accQuery.Select(a => a.TradingAccountId).ToListAsync().ConfigureAwait(false);
                    if (accIds.Count > 0)
                    {
                        var raw = await db.Trades
                            .Where(t => accIds.Contains(t.TradingAccountId) && t.Status != 0)
                            .OrderByDescending(t => t.CloseTime ?? t.OpenTime)
                            .Take(1000)
                            .ToListAsync()
                            .ConfigureAwait(false);
                        closedTrades = raw.Where(TradeReconciliationEngine.IsCompletedTrade).ToList();
                    }
                }

                var analyses = AiTradingMemoryStore.Instance.GetSnapshot(callerId).RecentSetupAnalyses;
                var report = HistoricalSetupIntelligenceService.Instance.FindSimilarHistoricalSetups(query, closedTrades, analyses);
                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Data = report, StatusCode = 200 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("unified-decision")]
        [JwtAuthentication]
        public Task<HttpResponseMessage> PostUnifiedDecision([FromBody] SetupValidationRequestDto request)
        {
            return PostValidateSetup(request);
        }

        [HttpGet]
        [Route("live-intelligence")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> GetLiveIntelligence(
            [FromUri] string symbol = null,
            [FromUri] string timeframe = "M15",
            [FromUri] int? tradingAccountId = null,
            [FromUri] string symbols = null,
            [FromUri] bool requireFreshFeed = false)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                if (!await ValidateAccountAccessAsync(callerId, isSuperAdmin, tradingAccountId).ConfigureAwait(false))
                    return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied to trading account.", StatusCode = 403 });

                IEnumerable<string> symbolList = string.IsNullOrWhiteSpace(symbols)
                    ? null
                    : symbols.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim().ToUpperInvariant());

                var snapshot = await AiSetupValidatorService.Instance
                    .BuildLiveIntelligenceSnapshotAsync(callerId, isSuperAdmin, symbol, timeframe, tradingAccountId, symbolList, requireFreshFeed)
                    .ConfigureAwait(false);

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Data = snapshot, StatusCode = 200 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpGet]
        [Route("alerts")]
        [JwtAuthentication]
        public HttpResponseMessage GetLiveAlerts()
        {
            var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
            if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });

            var alerts = AiTradingMemoryStore.Instance.GetSnapshot(callerId).AlertHistory;
            return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Data = alerts, StatusCode = 200 });
        }

        [HttpGet]
        [Route("brain-profile")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> GetPersonalBrainProfile([FromUri] int? tradingAccountId = null)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                if (!await ValidateAccountAccessAsync(callerId, isSuperAdmin, tradingAccountId).ConfigureAwait(false))
                    return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied to trading account.", StatusCode = 403 });

                var profile = await PersonalTradingBrainService.Instance
                    .BuildProfileForCallerAsync(callerId, isSuperAdmin, tradingAccountId)
                    .ConfigureAwait(false);

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Data = profile, StatusCode = 200 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("market-scan")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> PostMarketScan([FromBody] MarketScanRequestDto request)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });

                request = request ?? new MarketScanRequestDto();
                IEnumerable<string> targetSymbols = request.Symbols != null && request.Symbols.Count > 0
                    ? request.Symbols
                    : await IndependentMarketIntelligenceService.Instance.DiscoverConfiguredInstrumentsAsync(callerId, isSuperAdmin).ConfigureAwait(false);

                var scan = await IndependentMarketIntelligenceService.Instance
                    .ScanConfiguredInstrumentsAsync(targetSymbols, request.Timeframe)
                    .ConfigureAwait(false);

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Data = scan, StatusCode = 200 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("chart-analyst")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> PostChartAnalyst([FromBody] AiChartAnalysisRequest request)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                if (!await ValidateAccountAccessAsync(callerId, isSuperAdmin, request?.TradingAccountId).ConfigureAwait(false))
                    return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied to trading account.", StatusCode = 403 });

                var analysis = await AiChartAnalystService.Instance
                    .AnalyzeChartTerminalAsync(request, callerId, isSuperAdmin)
                    .ConfigureAwait(false);

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Data = analysis, StatusCode = 200 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("validate-setup")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> PostValidateSetup([FromBody] SetupValidationRequestDto request)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                if (!await ValidateAccountAccessAsync(callerId, isSuperAdmin, request?.TradingAccountId).ConfigureAwait(false))
                    return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied to trading account.", StatusCode = 403 });

                var analysis = await AiSetupValidatorService.Instance
                    .ValidateAndAnalyzeForCallerAsync(request, callerId, isSuperAdmin)
                    .ConfigureAwait(false);

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Data = analysis, StatusCode = 200 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("evaluate-risk")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> PostEvaluateRisk([FromBody] RiskCheckRequestDto request)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                if (!await ValidateAccountAccessAsync(callerId, isSuperAdmin, request?.TradingAccountId).ConfigureAwait(false))
                    return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied to trading account.", StatusCode = 403 });

                request = request ?? new RiskCheckRequestDto();
                List<Trade> recentTrades = new List<Trade>();
                decimal resolvedBalance = request.AccountBalance;

                using (var db = new MyTradeLabContext())
                {
                    var accQuery = db.TradingAccounts.Where(a => (isSuperAdmin || a.CreatedBy == callerId) && a.Status == 1);
                    if (request.TradingAccountId.HasValue && request.TradingAccountId.Value > 0)
                        accQuery = accQuery.Where(a => a.TradingAccountId == request.TradingAccountId.Value);

                    var accounts = await accQuery.ToListAsync().ConfigureAwait(false);
                    var accIds = accounts.Select(a => a.TradingAccountId).ToList();
                    if (accounts.Count > 0 && request.AccountBalance <= 0m)
                        resolvedBalance = accounts.Sum(a => a.CurrentBalance > 0m ? a.CurrentBalance : a.InitialBalance);

                    if (accIds.Count > 0)
                    {
                        recentTrades = await db.Trades
                            .Where(t => accIds.Contains(t.TradingAccountId) && t.Status != 0)
                            .OrderByDescending(t => t.CloseTime ?? t.OpenTime)
                            .Take(200)
                            .ToListAsync()
                            .ConfigureAwait(false);
                    }
                }

                var brain = PersonalTradingBrainService.Instance.BuildProfile(callerId, recentTrades);
                var eval = DecisionRiskEngineService.Instance.EvaluateDecisionRisk(
                    request.Symbol,
                    request.Direction,
                    request.EntryPrice,
                    request.StopLoss,
                    request.TakeProfit,
                    resolvedBalance,
                    request.RiskPercent,
                    brain,
                    recentTrades,
                    request.MaxTradesPerDay,
                    request.MinAcceptableRr);

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Data = eval, StatusCode = 200 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("guardian/monitor")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> PostGuardianMonitor([FromUri] int? tradingAccountId = null)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                if (!await ValidateAccountAccessAsync(callerId, isSuperAdmin, tradingAccountId).ConfigureAwait(false))
                    return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied to trading account.", StatusCode = 403 });

                var report = await AiTradeMonitorGuardianService.Instance
                    .MonitorForCallerAsync(callerId, isSuperAdmin, tradingAccountId, dispatchNotifications: true)
                    .ConfigureAwait(false);

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Data = report, StatusCode = 200 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpGet]
        [Route("setups-intelligence")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> GetHistoricalSetups(
            [FromUri] int? tradingAccountId = null,
            [FromUri] string symbol = null,
            [FromUri] string setupName = null)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                if (!await ValidateAccountAccessAsync(callerId, isSuperAdmin, tradingAccountId).ConfigureAwait(false))
                    return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied to trading account.", StatusCode = 403 });

                var report = await HistoricalSetupIntelligenceService.Instance
                    .GenerateReportForCallerAsync(callerId, isSuperAdmin, tradingAccountId, symbol, setupName)
                    .ConfigureAwait(false);

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Data = report, StatusCode = 200 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpGet]
        [Route("strategy-discovery")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> GetStrategyDiscovery([FromUri] int? tradingAccountId = null)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                if (!await ValidateAccountAccessAsync(callerId, isSuperAdmin, tradingAccountId).ConfigureAwait(false))
                    return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied to trading account.", StatusCode = 403 });

                var discovery = await StrategyDiscoveryService.Instance
                    .DiscoverForCallerAsync(callerId, isSuperAdmin, tradingAccountId)
                    .ConfigureAwait(false);

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Data = discovery, StatusCode = 200 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpGet]
        [Route("learning-dashboard")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> GetLearningDashboard([FromUri] int? tradingAccountId = null)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                if (!await ValidateAccountAccessAsync(callerId, isSuperAdmin, tradingAccountId).ConfigureAwait(false))
                    return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied to trading account.", StatusCode = 403 });

                var dashboard = await AiLearningDashboardService.Instance
                    .BuildDashboardForCallerAsync(callerId, isSuperAdmin, tradingAccountId)
                    .ConfigureAwait(false);

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Data = dashboard, StatusCode = 200 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpGet]
        [Route("memory")]
        [JwtAuthentication]
        public HttpResponseMessage GetMemory()
        {
            var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
            if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });

            var snapshot = AiTradingMemoryStore.Instance.GetSnapshot(callerId);
            return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Data = snapshot, StatusCode = 200 });
        }

        [HttpPost]
        [Route("memory/feedback")]
        [JwtAuthentication]
        public HttpResponseMessage PostMemoryFeedback([FromBody] AiMemoryFeedbackEntryDto entry)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                if (entry == null || string.IsNullOrWhiteSpace(entry.Title))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = "Title is required.", StatusCode = 400 });

                var saved = AiTradingMemoryStore.Instance.AddFeedback(callerId, entry);
                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Data = saved, StatusCode = 200 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpGet]
        [Route("decision-comparisons")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> GetDecisionComparisons([FromUri] int? tradingAccountId = null)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                if (!await ValidateAccountAccessAsync(callerId, isSuperAdmin, tradingAccountId).ConfigureAwait(false))
                    return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access denied to trading account.", StatusCode = 403 });

                var list = await DecisionComparisonService.Instance
                    .GetComparisonsForCallerAsync(callerId, isSuperAdmin, tradingAccountId)
                    .ConfigureAwait(false);

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Data = list, StatusCode = 200 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("decision-comparisons/record-outcome")]
        [JwtAuthentication]
        public HttpResponseMessage PostRecordOutcome([FromBody] RecordOutcomeRequestDto request)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0) return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                if (request == null) return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = "Payload required.", StatusCode = 400 });

                var updated = DecisionComparisonService.Instance.RecordOutcome(
                    callerId,
                    request.AnalysisId,
                    request.TradeId,
                    request.ActualOutcome,
                    request.RealizedNetProfit,
                    request.RealizedRMultiple);

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Data = updated, StatusCode = 200 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message, StatusCode = 400 });
            }
        }
    }
}
