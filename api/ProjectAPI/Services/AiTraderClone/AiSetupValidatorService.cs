using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Project;
using Project.AiTraderClone;
using ProjectAPI.Models.MarketData;
using ProjectAPI.Models.Strategy;
using ProjectAPI.Services.MarketData;
using ProjectAPI.Services.MarketStructure;

namespace ProjectAPI.Services.AiTraderClone
{
    public class SetupValidationRequestDto
    {
        public string Symbol { get; set; } = "XAUUSD";
        public string Timeframe { get; set; } = "M15";
        public string ProposedDirection { get; set; } // Optional: "BUY", "SELL", or auto
        public decimal? EntryPrice { get; set; }
        public decimal? StopLoss { get; set; }
        public decimal? TakeProfit { get; set; }
        public int? StrategyId { get; set; }
        public int? TradingAccountId { get; set; }
        public decimal AccountBalance { get; set; } = 10000m;
        public decimal RiskPercent { get; set; } = 1.0m;
        public string SetupNotes { get; set; }
        public List<CanonicalCandle> Candles { get; set; }
        public List<CanonicalCandle> HtfCandles { get; set; }
        public bool UseAiNarrative { get; set; } = false;
        public bool RequireFreshFeed { get; set; } = false;
        public bool PersistMemory { get; set; } = true;
    }

    /// <summary>
    /// Module 4: Setup Validator & Section 4 14-Step Analysis Pipeline Orchestrator.
    /// Executes:
    /// 1. Retrieve market data (LTF & HTF)
    /// 2-6. Analyze HTF, LTF, BOS/CHOCH, Liquidity, FVG/OB (via IndependentMarketIntelligenceService)
    /// 7. Evaluate personal strategy rules (via StrategyValidationService + PersonalTradingBrainService)
    /// 8. Run independent market analysis
    /// 9. Compare both intelligence systems
    /// 10. Evaluate historical setup similarity (Journal ONLY)
    /// 11. Calculate risk & confluence (DecisionRiskEngineService)
    /// 12. Generate final structured Section 5 analysis (Valid / Invalid / Wait)
    /// 13. Persist analysis & supporting evidence in AI Trading Memory
    /// 14. Record Decision Comparison anchor so eventual market/trade outcome can be audited
    /// </summary>
    public class AiSetupValidatorService
    {
        private static readonly Lazy<AiSetupValidatorService> _instance =
            new Lazy<AiSetupValidatorService>(() => new AiSetupValidatorService());

        public static AiSetupValidatorService Instance => _instance.Value;

        private readonly IndependentMarketIntelligenceService _marketIntel;
        private readonly PersonalTradingBrainService _brainService;
        private readonly IStrategyValidationService _strategyValidator;
        private readonly DecisionRiskEngineService _riskEngine;
        private readonly HistoricalSetupIntelligenceService _histSetupService;
        private readonly AiTradingMemoryStore _memoryStore;

        public AiSetupValidatorService(
            IndependentMarketIntelligenceService marketIntel = null,
            PersonalTradingBrainService brainService = null,
            IStrategyValidationService strategyValidator = null,
            DecisionRiskEngineService riskEngine = null,
            HistoricalSetupIntelligenceService histSetupService = null,
            AiTradingMemoryStore memoryStore = null)
        {
            _marketIntel = marketIntel ?? IndependentMarketIntelligenceService.Instance;
            _brainService = brainService ?? PersonalTradingBrainService.Instance;
            _strategyValidator = strategyValidator ?? StrategyValidationService.Instance;
            _riskEngine = riskEngine ?? DecisionRiskEngineService.Instance;
            _histSetupService = histSetupService ?? HistoricalSetupIntelligenceService.Instance;
            _memoryStore = memoryStore ?? AiTradingMemoryStore.Instance;
        }

        public async Task<AiStructuredSetupAnalysisDto> ValidateAndAnalyzeForCallerAsync(
            SetupValidationRequestDto req,
            int callerId,
            bool isSuperAdmin)
        {
            ExecutionGuard.AssertExecutionProhibited();
            req = req ?? new SetupValidationRequestDto();

            string symbol = string.IsNullOrWhiteSpace(req.Symbol) ? "XAUUSD" : req.Symbol.Trim().ToUpperInvariant();
            string tf = IndependentMarketIntelligenceService.NormalizeTf(req.Timeframe);

            List<Trade> trades = new List<Trade>();
            List<Strategy> strategies = new List<Strategy>();
            decimal resolvedBalance = req.AccountBalance;

            try
            {
                using (var db = new MyTradeLabContext())
                {
                    var accQuery = db.TradingAccounts.Where(a => (isSuperAdmin || a.CreatedBy == callerId) && a.Status == 1);
                    if (req.TradingAccountId.HasValue && req.TradingAccountId.Value > 0)
                    {
                        accQuery = accQuery.Where(a => a.TradingAccountId == req.TradingAccountId.Value);
                    }
                    var accounts = await accQuery.ToListAsync().ConfigureAwait(false);
                    var accIds = accounts.Select(a => a.TradingAccountId).ToList();
                    if (accounts.Count > 0 && req.AccountBalance <= 0m)
                    {
                        resolvedBalance = accounts.Sum(a => a.CurrentBalance > 0m ? a.CurrentBalance : a.InitialBalance);
                    }
                    if (accIds.Count > 0)
                    {
                        trades = await db.Trades
                            .Where(t => accIds.Contains(t.TradingAccountId) && t.Status != 0)
                            .OrderByDescending(t => t.CloseTime ?? t.OpenTime)
                            .Take(500)
                            .ToListAsync()
                            .ConfigureAwait(false);
                    }
                    strategies = await db.Strategies
                        .Where(s => s.Status != 0 && (isSuperAdmin || s.CreatedBy == null || s.CreatedBy == callerId))
                        .ToListAsync()
                        .ConfigureAwait(false);
                }
            }
            catch { }

            // Steps 1-6 & 8: Independent Market Intelligence (HTF + LTF + SMC) + preserve loaded series
            var marketBundle = await _marketIntel.AnalyzeInstrumentWithSeriesAsync(symbol, tf, req.Candles, req.HtfCandles).ConfigureAwait(false);
            var marketAnalysis = marketBundle.Analysis;
            if ((req.Candles == null || req.Candles.Count == 0) && marketBundle.LtfCandles.Count > 0)
            {
                req.Candles = marketBundle.LtfCandles;
            }
            if ((req.HtfCandles == null || req.HtfCandles.Count == 0) && marketBundle.HtfCandles.Count > 0)
            {
                req.HtfCandles = marketBundle.HtfCandles;
            }

            Strategy selectedStrategy = req.StrategyId.HasValue && req.StrategyId.Value > 0
                ? strategies.FirstOrDefault(s => s.StrategyId == req.StrategyId.Value)
                : strategies.FirstOrDefault();

            List<StrategyRule> strategyRules = new List<StrategyRule>();
            if (selectedStrategy != null && selectedStrategy.ActiveVersionId.HasValue)
            {
                try
                {
                    using (var db = new MyTradeLabContext())
                    {
                        strategyRules = await db.StrategyRules
                            .Where(r => r.StrategyVersionId == selectedStrategy.ActiveVersionId.Value)
                            .ToListAsync()
                            .ConfigureAwait(false);
                    }
                }
                catch { }
            }

            var memory = _memoryStore.GetSnapshot(callerId);
            var brain = _brainService.BuildProfile(callerId, trades, strategies, memory: memory);

            return await AnalyzeWithInputsAsync(req, callerId, marketAnalysis, brain, trades, selectedStrategy, resolvedBalance, strategyRules).ConfigureAwait(false);
        }

        public async Task<AiStructuredSetupAnalysisDto> AnalyzeWithInputsAsync(
            SetupValidationRequestDto req,
            int callerId,
            IndependentMarketAnalysisDto marketAnalysis,
            PersonalTradingProfileDto brain,
            List<Trade> recentTrades,
            Strategy strategy = null,
            decimal accountBalance = 10000m,
            List<StrategyRule> strategyRules = null)
        {
            ExecutionGuard.AssertExecutionProhibited();

            req = req ?? new SetupValidationRequestDto();
            string symbol = marketAnalysis?.Symbol ?? (req.Symbol ?? "XAUUSD").ToUpperInvariant();
            string tf = marketAnalysis?.Timeframe ?? IndependentMarketIntelligenceService.NormalizeTf(req.Timeframe);
            string htf = marketAnalysis?.HigherTimeframe ?? IndependentMarketIntelligenceService.ResolveHigherTimeframe(tf);

            var result = new AiStructuredSetupAnalysisDto
            {
                Instrument = symbol,
                CurrentTimeframe = tf,
                HigherTimeframe = htf,
                HigherTimeframeBias = marketAnalysis?.HigherTimeframeBias ?? "INSUFFICIENT_DATA",
                MarketStructure = marketAnalysis?.MarketStructureSummary ?? "Insufficient market structure data.",
                LiquidityConditions = marketAnalysis?.LiquidityCondition ?? "Unavailable",
                IndependentMarketBias = marketAnalysis?.IndependentMarketBias ?? "INSUFFICIENT_DATA",
                HasSufficientData = marketAnalysis != null && marketAnalysis.HasSufficientData,
                MarketIntelligence = marketAnalysis,
                DataSource = marketAnalysis?.DataSource ?? "Unknown",
                IsDataStale = marketAnalysis?.IsDataStale ?? true,
                LastCandleAgeSeconds = marketAnalysis?.LastCandleAgeSeconds ?? 0L,
                DataFreshnessGrade = marketAnalysis?.DataFreshnessGrade ?? "MISSING",
                InvalidationLevel = marketAnalysis?.InvalidationLevel,
                ProviderUsed = "DeterministicQuant (Brain + IndependentMarket)"
            };

            string stratName = strategy?.Name ?? (!string.IsNullOrWhiteSpace(req.SetupNotes) ? req.SetupNotes.Trim() : "Personal Playbook Setup");
            result.IdentifiedSetup = stratName;

            if (!result.HasSufficientData)
            {
                result.FinalVerdict = "Wait";
                result.Direction = "WAIT";
                result.Confidence = 0;
                result.BrainVsMarketAlignment = "INSUFFICIENT_DATA";
                result.PersonalStrategyCompatibility = "Cannot verify compatibility without sufficient market candle history.";
                result.MissingConfirmations.Add(marketAnalysis?.InsufficientDataReason ?? "Minimum 20 verified candles required.");
                result.Explanation = marketAnalysis?.InsufficientDataReason ?? $"Insufficient market data for {symbol} {tf}.";
                result.HistoricalSetupStatistics = _histSetupService.FindMostRelevantPersonalSetupStat(recentTrades, symbol, stratName);
                PersistAnalysisAndComparison(callerId, req, result);
                return result;
            }

            decimal curPrice = marketAnalysis.CurrentPrice;
            decimal atr = marketAnalysis.Atr14 ?? (curPrice * 0.003m);
            if (atr <= 0m) atr = Math.Max(0.0005m, curPrice * 0.0025m);

            // Step 7: Evaluate Personal Strategy Rules (using real SQL Strategy + StrategyRules)
            var ltfCandles = CandleQualityValidator.ValidateAndSanitizeSeries(req.Candles ?? Enumerable.Empty<CanonicalCandle>(), out _);
            StrategyValidationVerdict stratVerdict = null;
            if (ltfCandles.Count >= 20)
            {
                var liqStrat = BuildLiquidityStrategyFromSql(symbol, tf, req.ProposedDirection, stratName, strategy, strategyRules);
                stratVerdict = _strategyValidator.ValidateStrategy(ltfCandles, liqStrat, null, accountBalance);
            }

            // Resolve candidate direction
            string candidateDir = !string.IsNullOrWhiteSpace(req.ProposedDirection)
                ? req.ProposedDirection.Trim().ToUpperInvariant()
                : (stratVerdict != null && (stratVerdict.Decision == "BUY" || stratVerdict.Decision == "SELL")
                    ? stratVerdict.Decision
                    : (marketAnalysis.OpportunityDirection == "BUY" || marketAnalysis.OpportunityDirection == "SELL"
                        ? marketAnalysis.OpportunityDirection
                        : (marketAnalysis.IndependentMarketBias == "BULLISH" ? "BUY" : (marketAnalysis.IndependentMarketBias == "BEARISH" ? "SELL" : "WAIT"))));

            if (candidateDir == "LONG") candidateDir = "BUY";
            if (candidateDir == "SHORT") candidateDir = "SELL";
            result.Direction = candidateDir;

            // Entry / SL / TP zones strictly anchored to ATR/SMC levels (never arbitrary)
            var matchingOb = marketAnalysis.KeyZones.FirstOrDefault(z =>
                z.ZoneType == "ORDERBLOCK" &&
                ((candidateDir == "BUY" && z.Direction == "BULLISH") || (candidateDir == "SELL" && z.Direction == "BEARISH")));

            decimal entryRef = req.EntryPrice ?? (matchingOb != null ? matchingOb.Midpoint : curPrice);
            decimal entryLow = matchingOb != null ? matchingOb.PriceLow : Math.Round(entryRef - atr * 0.25m, 4);
            decimal entryHigh = matchingOb != null ? matchingOb.PriceHigh : Math.Round(entryRef + atr * 0.25m, 4);
            decimal defaultSl = candidateDir == "SELL" ? Math.Round(entryHigh + atr * 1.3m, 4) : Math.Round(entryLow - atr * 1.3m, 4);
            decimal sl = req.StopLoss ?? defaultSl;
            decimal slDist = Math.Max(0.0001m, Math.Abs(entryRef - sl));
            decimal tp1 = candidateDir == "SELL" ? Math.Round(entryRef - slDist * 1.5m, 4) : Math.Round(entryRef + slDist * 1.5m, 4);
            decimal tp2 = req.TakeProfit ?? (candidateDir == "SELL" ? Math.Round(entryRef - slDist * 2.5m, 4) : Math.Round(entryRef + slDist * 2.5m, 4));
            decimal tp3 = candidateDir == "SELL" ? Math.Round(entryRef - slDist * 3.5m, 4) : Math.Round(entryRef + slDist * 3.5m, 4);

            result.EntryZoneLow = Math.Min(entryLow, entryHigh);
            result.EntryZoneHigh = Math.Max(entryLow, entryHigh);
            result.SuggestedEntry = Math.Round(entryRef, 4);
            result.EntryZone = $"{result.EntryZoneLow:0.####} – {result.EntryZoneHigh:0.####}";
            result.SuggestedStopLoss = sl;
            result.InvalidationLevel = sl;
            result.StopLossZone = $"{sl:0.####} (Risk span {slDist:0.####})";
            result.TargetZones = new List<decimal> { tp1, tp2, tp3 };

            // Step 10: Historical Setup Similarity (Journal Only)
            result.HistoricalSetupStatistics = _histSetupService.FindMostRelevantPersonalSetupStat(
                recentTrades,
                symbol,
                stratName,
                marketAnalysis.ActiveTradingSession);

            // Step 11: Decision & Risk Engine evaluation
            decimal minRr = strategy?.TargetRMultiple ?? 1.5m;
            var riskEval = _riskEngine.EvaluateDecisionRisk(
                symbol,
                candidateDir,
                entryRef,
                sl,
                tp2,
                accountBalance,
                req.RiskPercent > 0m ? req.RiskPercent : (strategy?.MaxRiskPerTradePercent ?? 1.0m),
                brain,
                recentTrades,
                minAcceptableRr: minRr);
            result.RiskEvaluation = riskEval;
            result.PlannedRiskReward = riskEval.PlannedRiskReward;

            // Step 9: Compare Personal Strategy / Brain vs Independent Market Intelligence
            var (personalCompat, compatScore, alignment, brainAgree, missing, satisfied) =
                EvaluateBrainVsMarketAlignment(candidateDir, stratName, strategy, stratVerdict, marketAnalysis, brain, riskEval);

            result.PersonalStrategyCompatibility = personalCompat;
            result.PersonalCompatibilityScore = compatScore;
            result.BrainVsMarketAlignment = alignment;
            result.MissingConfirmations.AddRange(missing);
            result.SatisfiedConfirmations.AddRange(satisfied);
            result.RiskWarnings.AddRange(riskEval.RiskWarnings);
            result.RiskWarnings.AddRange(marketAnalysis.Warnings);

            result.RiskWarnings = result.RiskWarnings.Distinct().ToList();
            result.MissingConfirmations = result.MissingConfirmations.Distinct().ToList();
            result.SatisfiedConfirmations = result.SatisfiedConfirmations.Distinct().ToList();
            result.ChronologicalNarrative = marketAnalysis.ChronologicalNarrative;

            // Step 10b: Phase 9 Historical Setup Similarity Engine (multi-factor, sample-size guarded)
            var closedOnly = (recentTrades ?? new List<Trade>()).Where(TradeReconciliationEngine.IsCompletedTrade).ToList();
            var storedAnalyses = callerId > 0 ? _memoryStore.GetSnapshot(callerId).RecentSetupAnalyses : null;
            result.SimilarHistoricalSetups = _histSetupService.FindSimilarHistoricalSetups(
                new SetupSimilarityQueryDto
                {
                    Symbol = symbol,
                    Direction = candidateDir,
                    SetupName = stratName,
                    SessionName = marketAnalysis.ActiveTradingSession,
                    Timeframe = tf,
                    HtfBias = marketAnalysis.HigherTimeframeBias,
                    LiquidityContext = marketAnalysis.LiquidityCondition,
                    MarketRegime = marketAnalysis.MarketRegime
                },
                closedOnly,
                storedAnalyses);

            // Step 12: Unified Decision Engine (non-linear gatekeeping — NEVER blindly average incompatible scores)
            bool fatalRiskViolation = riskEval.IsOvertradingRisk ||
                                      riskEval.IsPoorRiskReward ||
                                      riskEval.RiskWarnings.Any(w => w.Contains("wrong side") || w.Contains("not in the profitable") || w.Contains("Missing entry or Stop Loss"));

            bool counterMarketConflict = alignment == "CONFLICTING";
            bool missingHtfConfluence = marketAnalysis.HigherTimeframeBias == "INSUFFICIENT_DATA" ||
                                        (candidateDir == "BUY" && marketAnalysis.HigherTimeframeBias == "BEARISH") ||
                                        (candidateDir == "SELL" && marketAnalysis.HigherTimeframeBias == "BULLISH");

            if (req.RequireFreshFeed && result.IsDataStale)
            {
                result.MissingConfirmations.Add($"Live feed is stale ({result.LastCandleAgeSeconds / 60}m old) — awaiting fresh candle update.");
                result.MissingConfirmations = result.MissingConfirmations.Distinct().ToList();
            }

            // Weighted structural confidence capped strictly when gates fail
            int rawConfidence = (int)Math.Round((marketAnalysis.TechnicalConfluenceScore * 0.45m) + (compatScore * 0.35m) + (riskEval.RiskScore * 0.20m));
            if (counterMarketConflict) rawConfidence = Math.Min(rawConfidence, 45);
            if (fatalRiskViolation) rawConfidence = Math.Min(rawConfidence, 35);
            if (result.MissingConfirmations.Count > 0) rawConfidence = Math.Min(rawConfidence, 64);
            result.Confidence = Math.Max(5, Math.Min(98, rawConfidence));

            string gateDecision;
            string gateReason;
            if (fatalRiskViolation || (counterMarketConflict && riskEval.IsRevengeTradingRisk))
            {
                result.FinalVerdict = "Invalid";
                gateDecision = "INVALID";
                gateReason = fatalRiskViolation
                    ? "Vetoed by Decision & Risk Engine hard risk gate (poor R:R, overtrading, or invalid SL/TP bounds)."
                    : "Vetoed by combined HTF/LTF conflict and revenge-trading risk.";
            }
            else if (result.MissingConfirmations.Count == 0 && !counterMarketConflict && !missingHtfConfluence && candidateDir != "WAIT" && result.Confidence >= 65 && !(req.RequireFreshFeed && result.IsDataStale))
            {
                result.FinalVerdict = "Valid";
                gateDecision = "VALID";
                gateReason = $"All HTF/LTF structural, Personal Brain, and Risk (>= {minRr:0.##}R) gates passed.";
            }
            else
            {
                result.FinalVerdict = "Wait";
                gateDecision = "WAIT";
                gateReason = (req.RequireFreshFeed && result.IsDataStale)
                    ? $"Held in WAIT because live feed for {symbol} ({tf}) is stale ({result.LastCandleAgeSeconds / 60}m old)."
                    : (counterMarketConflict
                        ? $"Held in WAIT due to conflict between {candidateDir} direction and {marketAnalysis.IndependentMarketBias} market structure."
                        : $"Held in WAIT: {result.MissingConfirmations.Count} confirmation(s) pending.");
            }

            result.SupportingEvidence.AddRange(marketAnalysis.Evidence);
            if (result.HistoricalSetupStatistics.SetupFrequency > 0)
            {
                result.SupportingEvidence.Add($"Historical Journal ({result.HistoricalSetupStatistics.DataSourceLabel}): '{result.HistoricalSetupStatistics.SetupName}' has {result.HistoricalSetupStatistics.WinRate:0.#}% WR and ${result.HistoricalSetupStatistics.Expectancy:0.##}/trade expectancy across {result.HistoricalSetupStatistics.SetupFrequency} trades.");
            }
            if (result.SimilarHistoricalSetups.SimilarCasesCount > 0)
            {
                result.SupportingEvidence.Add($"Similar Cases (n={result.SimilarHistoricalSetups.SimilarCasesCount}, {result.SimilarHistoricalSetups.SampleSufficiencyLabel}): {result.SimilarHistoricalSetups.HistoricalWinRate:0.#}% WR, Avg {result.SimilarHistoricalSetups.AverageRealizedR:0.##}R. {result.SimilarHistoricalSetups.ConfidenceLimitations}");
            }
            else
            {
                result.SupportingEvidence.Add(result.SimilarHistoricalSetups.ConfidenceLimitations);
            }
            result.SupportingEvidence.AddRange(result.SatisfiedConfirmations.Select(s => $"Confirmed: {s}"));

            // Populate UnifiedDecisionReportDto
            var contradicts = new List<string>();
            if (counterMarketConflict) contradicts.Add($"Direction ({candidateDir}) contradicts market bias ({marketAnalysis.IndependentMarketBias}).");
            if (missingHtfConfluence && marketAnalysis.HigherTimeframeBias != "INSUFFICIENT_DATA")
                contradicts.Add($"HTF ({htf}: {marketAnalysis.HigherTimeframeBias}) opposes {candidateDir}.");
            if ((candidateDir == "BUY" && marketAnalysis.DealingRangeZone == "PREMIUM") ||
                (candidateDir == "SELL" && marketAnalysis.DealingRangeZone == "DISCOUNT"))
                contradicts.Add($"Price extended inside {marketAnalysis.DealingRangeZone} ({marketAnalysis.DealingRangePercent:0.#}%) against optimal institutional entry.");

            var invalidations = new List<string>
            {
                candidateDir == "SELL"
                    ? $"{tf} candle close above Stop Loss {sl:0.####} invalidates bearish thesis."
                    : $"{tf} candle close below Stop Loss {sl:0.####} invalidates bullish thesis."
            };
            if (matchingOb != null)
            {
                invalidations.Add($"Full body close beyond {matchingOb.Direction} Order Block ({matchingOb.PriceLow:0.####}-{matchingOb.PriceHigh:0.####}).");
            }

            result.UnifiedDecision = new UnifiedDecisionReportDto
            {
                FinalDecision = gateDecision,
                GateReason = gateReason,
                SupportsSetup = result.SatisfiedConfirmations.Concat(marketAnalysis.Evidence).Distinct().ToList(),
                ContradictsSetup = contradicts,
                MissingConfirmations = result.MissingConfirmations,
                InvalidationTriggers = invalidations,
                HistoricalEvidenceSummary = $"{result.SimilarHistoricalSetups.SimilarCasesCount} similar case(s) | WR {result.SimilarHistoricalSetups.HistoricalWinRate:0.#}% | Expectancy ${result.SimilarHistoricalSetups.Expectancy:0.##} | {result.SimilarHistoricalSetups.ConfidenceLimitations}",
                RiskWarnings = result.RiskWarnings,
                DataTimestamps = new Dictionary<string, string>
                {
                    { "DataSource", result.DataSource ?? "Unknown" },
                    { "FreshnessGrade", result.DataFreshnessGrade ?? "UNKNOWN" },
                    { "LtfLastCandleUtc", marketAnalysis.LatestLtfTimestampUtc > 0 ? DateTimeOffset.FromUnixTimeSeconds(marketAnalysis.LatestLtfTimestampUtc).UtcDateTime.ToString("u") : "N/A" },
                    { "HtfLastCandleUtc", marketAnalysis.LatestHtfTimestampUtc > 0 ? DateTimeOffset.FromUnixTimeSeconds(marketAnalysis.LatestHtfTimestampUtc).UtcDateTime.ToString("u") : "N/A" },
                    { "BrainProfileUtc", brain?.ProfileUpdatedAtUtc.ToString("u") ?? DateTime.UtcNow.ToString("u") },
                    { "AnalysisGeneratedUtc", DateTime.UtcNow.ToString("u") }
                }
            };

            result.Explanation =
                $"{symbol} ({tf}) evaluated as {result.FinalVerdict.ToUpperInvariant()} ({candidateDir}, Confidence {result.Confidence}%). " +
                $"Independent Market Bias: {result.IndependentMarketBias} (HTF {htf}: {result.HigherTimeframeBias}; Structure: {result.MarketStructure}). " +
                $"Personal Brain Compatibility: {result.PersonalCompatibilityScore}% ({result.BrainVsMarketAlignment}). " +
                (result.MissingConfirmations.Count > 0 ? $"Missing: {string.Join("; ", result.MissingConfirmations)}. " : "") +
                $"Planned R:R: {(result.PlannedRiskReward.HasValue ? result.PlannedRiskReward.Value.ToString("0.##") + "R" : "N/A")}.";

            if (req.UseAiNarrative && AiProviderRouter.Instance.IsPrimaryAvailable)
            {
                string aiText = await AiProviderRouter.Instance.TryExplainWithAiAsync(
                    "You are an SMC & quantitative trade validation co-pilot. Summarize ONLY the verified facts provided in JSON with one key 'Explanation'. Do not alter numbers or verdicts.",
                    JsonConvert.SerializeObject(new
                    {
                        result.Instrument,
                        result.CurrentTimeframe,
                        result.FinalVerdict,
                        result.Confidence,
                        result.IndependentMarketBias,
                        result.HigherTimeframeBias,
                        result.BrainVsMarketAlignment,
                        result.PlannedRiskReward,
                        result.MissingConfirmations,
                        result.RiskWarnings
                    }),
                    callerId,
                    cacheDuration: TimeSpan.FromMinutes(2)).ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(aiText))
                {
                    result.ProviderUsed = AiProviderRouter.Instance.ActiveProviderSummary;
                    try
                    {
                        var jObj = Newtonsoft.Json.Linq.JObject.Parse(aiText.Trim().Trim('`'));
                        string aiExpl = jObj["Explanation"]?.ToString() ?? jObj["explanation"]?.ToString();
                        if (!string.IsNullOrWhiteSpace(aiExpl))
                        {
                            result.Explanation = aiExpl.Trim();
                        }
                    }
                    catch { }
                }
            }

            // Steps 13 & 14: Persist in AI Trading Memory + Decision Comparison log
            if (req.PersistMemory)
            {
                PersistAnalysisAndComparison(callerId, req, result);
            }
            EmitSetupAlerts(callerId, result, req.RequireFreshFeed);

            return result;
        }

        /// <summary>
        /// Phase 10: Unified Live AI Intelligence Hub orchestrator.
        /// Connects Independent Market Scanner, Setup Validator, Personal Brain, Similarity Engine,
        /// Decision &amp; Risk Engine, Strategy Guardian Open Position Monitor, and Alert History
        /// using ONE consistent market candle snapshot per symbol without duplicating engines or
        /// calling unnecessary LLM tokens on background polling.
        /// </summary>
        public async Task<LiveAiIntelligenceSnapshotDto> BuildLiveIntelligenceSnapshotAsync(
            int callerId,
            bool isSuperAdmin,
            string activeSymbol = null,
            string timeframe = "M15",
            int? tradingAccountId = null,
            IEnumerable<string> symbols = null,
            bool requireFreshFeed = true,
            IDictionary<string, (IndependentMarketAnalysisDto Analysis, List<CanonicalCandle> LtfCandles, List<CanonicalCandle> HtfCandles)> preloadedBundles = null,
            IEnumerable<GuardianMonitorPositionInput> preloadedOpenPositions = null)
        {
            ExecutionGuard.AssertExecutionProhibited();

            string tf = IndependentMarketIntelligenceService.NormalizeTf(timeframe);
            List<string> targetSymbols;
            if (preloadedBundles != null && preloadedBundles.Count > 0)
            {
                targetSymbols = preloadedBundles.Keys.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim().ToUpperInvariant()).Distinct().Take(12).ToList();
            }
            else if (symbols != null && symbols.Any(s => !string.IsNullOrWhiteSpace(s)))
            {
                targetSymbols = symbols.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim().ToUpperInvariant()).Distinct().Take(12).ToList();
            }
            else
            {
                targetSymbols = await _marketIntel.DiscoverConfiguredInstrumentsAsync(callerId, isSuperAdmin).ConfigureAwait(false);
            }

            if (!string.IsNullOrWhiteSpace(activeSymbol))
            {
                string cleanActive = activeSymbol.Trim().ToUpperInvariant();
                if (!targetSymbols.Contains(cleanActive))
                {
                    targetSymbols.Insert(0, cleanActive);
                }
            }

            if (targetSymbols.Count == 0)
            {
                targetSymbols.Add("XAUUSD");
            }

            // Load ONE consistent (Analysis, LtfCandles, HtfCandles) snapshot per symbol
            var bundleMap = new Dictionary<string, (IndependentMarketAnalysisDto Analysis, List<CanonicalCandle> LtfCandles, List<CanonicalCandle> HtfCandles)>(StringComparer.OrdinalIgnoreCase);
            if (preloadedBundles != null)
            {
                foreach (var kv in preloadedBundles)
                {
                    bundleMap[kv.Key] = kv.Value;
                }
            }

            var fetchTasks = targetSymbols
                .Where(s => !bundleMap.ContainsKey(s))
                .Select(async sym =>
                {
                    var bundle = await _marketIntel.AnalyzeInstrumentWithSeriesAsync(sym, tf).ConfigureAwait(false);
                    return (Symbol: sym, Bundle: bundle);
                });

            var fetched = await Task.WhenAll(fetchTasks).ConfigureAwait(false);
            foreach (var item in fetched)
            {
                bundleMap[item.Symbol] = item.Bundle;
            }

            var marketMap = bundleMap.ToDictionary(
                k => k.Key,
                v => v.Value.Analysis,
                StringComparer.OrdinalIgnoreCase);

            var scannerReport = new MarketScanResultDto
            {
                InstrumentsScanned = marketMap.Count,
                Opportunities = marketMap.Values
                    .OrderByDescending(r => r.HasSufficientData)
                    .ThenBy(r => r.IsDataStale)
                    .ThenByDescending(r => r.TechnicalConfluenceScore)
                    .ToList(),
                ScannedAtUtc = DateTime.UtcNow
            };

            // Emit deduplicated structure / stale alerts for scanned instruments
            foreach (var scanned in scannerReport.Opportunities)
            {
                if (scanned.IsDataStale)
                {
                    _memoryStore.RecordLiveAlertIfChanged(callerId, new LiveAiAlertEventDto
                    {
                        AlertType = "STALE_FEED",
                        Severity = "WARNING",
                        Symbol = scanned.Symbol,
                        Timeframe = scanned.Timeframe,
                        TriggerPrice = scanned.CurrentPrice,
                        ConditionFingerprint = $"{scanned.Symbol}|{scanned.Timeframe}|{scanned.DataFreshnessGrade}|{scanned.LatestLtfTimestampUtc}",
                        Message = $"{scanned.Symbol} ({scanned.Timeframe}) data feed is {scanned.DataFreshnessGrade} (age {scanned.LastCandleAgeSeconds / 60}m, source: {scanned.DataSource})."
                    });
                }

                var structuralEv = scanned.MarketNarrativeSteps?.LastOrDefault(s =>
                    s.EventType == "BOS" || s.EventType == "CHOCH" || s.EventType == "LIQUIDITYSWEEP");
                if (structuralEv != null)
                {
                    _memoryStore.RecordLiveAlertIfChanged(callerId, new LiveAiAlertEventDto
                    {
                        AlertType = "STRUCTURE_CHANGE",
                        Severity = "INFO",
                        Symbol = scanned.Symbol,
                        Timeframe = scanned.Timeframe,
                        TriggerPrice = structuralEv.PriceLevel,
                        ConditionFingerprint = $"{scanned.Symbol}|{scanned.Timeframe}|{structuralEv.EventType}|{structuralEv.EventTimestampUtc}|{structuralEv.PriceLevel:0.####}",
                        Message = $"{scanned.Symbol} {scanned.Timeframe}: {structuralEv.Description} ({scanned.IndependentMarketBias})."
                    });
                }
            }

            // Pick active symbol using consistent snapshot
            string resolvedActive = !string.IsNullOrWhiteSpace(activeSymbol) && bundleMap.ContainsKey(activeSymbol.Trim().ToUpperInvariant())
                ? activeSymbol.Trim().ToUpperInvariant()
                : (scannerReport.Opportunities.FirstOrDefault()?.Symbol ?? targetSymbols[0]);

            var activeBundle = bundleMap[resolvedActive];

            // Load personal journal & open trade monitor using the exact same snapshot map
            AiStructuredSetupAnalysisDto currentAnalysis;
            GuardianMonitorReportDto openTradeIntel;

            if (preloadedBundles != null || preloadedOpenPositions != null)
            {
                var snapMem = _memoryStore.GetSnapshot(callerId);
                var brain = _brainService.BuildProfile(callerId, new List<Trade>(), memory: snapMem);
                currentAnalysis = await AnalyzeWithInputsAsync(
                    new SetupValidationRequestDto
                    {
                        Symbol = resolvedActive,
                        Timeframe = tf,
                        TradingAccountId = tradingAccountId,
                        Candles = activeBundle.LtfCandles,
                        HtfCandles = activeBundle.HtfCandles,
                        UseAiNarrative = false,
                        RequireFreshFeed = requireFreshFeed
                    },
                    callerId,
                    activeBundle.Analysis,
                    brain,
                    new List<Trade>()).ConfigureAwait(false);

                var guardian = new AiTradeMonitorGuardianService(_marketIntel, null, _memoryStore);
                openTradeIntel = await guardian.MonitorPositionsAsync(
                    preloadedOpenPositions ?? Enumerable.Empty<GuardianMonitorPositionInput>(),
                    null,
                    marketMap,
                    dispatchNotifications: true,
                    callerId: callerId).ConfigureAwait(false);
            }
            else
            {
                currentAnalysis = await ValidateAndAnalyzeForCallerAsync(
                    new SetupValidationRequestDto
                    {
                        Symbol = resolvedActive,
                        Timeframe = tf,
                        TradingAccountId = tradingAccountId,
                        Candles = activeBundle.LtfCandles,
                        HtfCandles = activeBundle.HtfCandles,
                        UseAiNarrative = false,
                        RequireFreshFeed = requireFreshFeed
                    },
                    callerId,
                    isSuperAdmin).ConfigureAwait(false);

                var guardian = new AiTradeMonitorGuardianService(_marketIntel, null, _memoryStore);
                openTradeIntel = await guardian.MonitorForCallerAsync(
                    callerId,
                    isSuperAdmin,
                    tradingAccountId,
                    dispatchNotifications: true,
                    precomputedMarketMap: marketMap).ConfigureAwait(false);
            }

            return new LiveAiIntelligenceSnapshotDto
            {
                IsReadOnly = ExecutionGuard.IsExecutionProhibited,
                ActiveSymbol = resolvedActive,
                ActiveTimeframe = tf,
                SafetyStatus = new ExecutionSafetyStatusDto
                {
                    ActiveAiProvider = AiProviderRouter.Instance.ActiveProviderSummary,
                    TokenTelemetry = AiProviderRouter.Instance.GetTelemetrySnapshot()
                },
                LiveScanner = scannerReport,
                CurrentUnifiedAnalysis = currentAnalysis,
                OpenTradeIntelligence = openTradeIntel,
                AlertHistory = _memoryStore.GetSnapshot(callerId).AlertHistory.Take(50).ToList(),
                GeneratedAtUtc = DateTime.UtcNow
            };
        }

        private void EmitSetupAlerts(int callerId, AiStructuredSetupAnalysisDto result, bool requireFreshFeed)
        {
            if (callerId <= 0 || result == null) return;

            string verdict = (result.UnifiedDecision?.FinalDecision ?? result.FinalVerdict ?? "WAIT").ToUpperInvariant();
            if (verdict == "VALID")
            {
                _memoryStore.RecordLiveAlertIfChanged(callerId, new LiveAiAlertEventDto
                {
                    AlertType = "SETUP_VALIDATED",
                    Severity = "INFO",
                    Symbol = result.Instrument,
                    Timeframe = result.CurrentTimeframe,
                    TriggerPrice = result.SuggestedEntry ?? result.MarketIntelligence?.CurrentPrice ?? 0m,
                    ConditionFingerprint = $"{result.Instrument}|{result.CurrentTimeframe}|VALID|{result.Direction}|{result.SuggestedEntry:0.##}|{result.MarketIntelligence?.LatestLtfTimestampUtc}",
                    Message = $"{result.Instrument} ({result.CurrentTimeframe}) {result.Direction} VALIDATED ({result.Confidence}% confidence, {result.PlannedRiskReward:0.##}R)."
                });
            }
            else if (verdict == "INVALID")
            {
                _memoryStore.RecordLiveAlertIfChanged(callerId, new LiveAiAlertEventDto
                {
                    AlertType = "SETUP_INVALIDATED",
                    Severity = "CRITICAL",
                    Symbol = result.Instrument,
                    Timeframe = result.CurrentTimeframe,
                    TriggerPrice = result.MarketIntelligence?.CurrentPrice ?? 0m,
                    ConditionFingerprint = $"{result.Instrument}|{result.CurrentTimeframe}|INVALID|{result.UnifiedDecision?.GateReason}",
                    Message = $"{result.Instrument} ({result.CurrentTimeframe}) setup INVALIDATED: {result.UnifiedDecision?.GateReason ?? result.Explanation}"
                });
            }

            if (result.RiskEvaluation != null && (result.RiskEvaluation.IsOvertradingRisk || result.RiskEvaluation.IsRevengeTradingRisk))
            {
                _memoryStore.RecordLiveAlertIfChanged(callerId, new LiveAiAlertEventDto
                {
                    AlertType = "STRATEGY_VIOLATION",
                    Severity = "WARNING",
                    Symbol = result.Instrument,
                    Timeframe = result.CurrentTimeframe,
                    TriggerPrice = result.MarketIntelligence?.CurrentPrice ?? 0m,
                    ConditionFingerprint = $"{result.Instrument}|VIOLATION|{result.RiskEvaluation.IsOvertradingRisk}|{result.RiskEvaluation.IsRevengeTradingRisk}|{result.RiskEvaluation.TradesTodayCount}",
                    Message = string.Join(" | ", result.RiskEvaluation.RiskWarnings.Take(2))
                });
            }

            if (requireFreshFeed && result.IsDataStale)
            {
                _memoryStore.RecordLiveAlertIfChanged(callerId, new LiveAiAlertEventDto
                {
                    AlertType = "STALE_FEED",
                    Severity = "WARNING",
                    Symbol = result.Instrument,
                    Timeframe = result.CurrentTimeframe,
                    TriggerPrice = result.MarketIntelligence?.CurrentPrice ?? 0m,
                    ConditionFingerprint = $"{result.Instrument}|{result.CurrentTimeframe}|STALE|{result.MarketIntelligence?.LatestLtfTimestampUtc}",
                    Message = $"{result.Instrument} ({result.CurrentTimeframe}) live feed stale ({result.LastCandleAgeSeconds / 60}m old) — held in WAIT."
                });
            }
        }

        private static LiquidityStrategyDto BuildLiquidityStrategyFromSql(
            string symbol,
            string tf,
            string proposedDir,
            string stratName,
            Strategy strategy,
            List<StrategyRule> rules)
        {
            var dto = new LiquidityStrategyDto
            {
                StrategyId = strategy?.StrategyId ?? 0,
                Name = stratName,
                Instrument = symbol,
                Symbol = symbol,
                Timeframe = !string.IsNullOrWhiteSpace(strategy?.Timeframe) ? strategy.Timeframe : tf,
                Direction = string.IsNullOrWhiteSpace(proposedDir) ? "BOTH" : proposedDir.ToUpperInvariant(),
                RiskManagement = new StrategyRiskConfig
                {
                    RiskPerTradePercent = strategy?.MaxRiskPerTradePercent ?? 1.0m,
                    RiskRewardRatio = strategy?.TargetRMultiple ?? 2.0m
                }
            };

            if (rules != null && rules.Count > 0)
            {
                string allConcepts = string.Join(" ", rules.Select(r => (r.IndicatorOrConcept ?? "") + " " + (r.LeftOperand ?? "") + " " + (r.RightOperand ?? ""))).ToUpperInvariant();
                if (allConcepts.Contains("ASIAN") && !allConcepts.Contains("LONDON") && !allConcepts.Contains("NEW YORK"))
                {
                    dto.Sessions = new TradingSessionConfig { Asian = true, London = false, NewYork = false };
                }
                if (!allConcepts.Contains("ORDERBLOCK") && !allConcepts.Contains("ORDER_BLOCK") && !allConcepts.Contains("OB"))
                {
                    dto.OrderBlocks.BullishOb = "OPTIONAL";
                    dto.OrderBlocks.BearishOb = "OPTIONAL";
                }
                if (allConcepts.Contains("FVG") || allConcepts.Contains("FAIR_VALUE"))
                {
                    dto.FairValueGaps.BullishFvg = "MANDATORY";
                    dto.FairValueGaps.BearishFvg = "MANDATORY";
                }
            }

            return dto;
        }

        private static (string summary, int score, string alignment, bool agrees, List<string> missing, List<string> satisfied)
            EvaluateBrainVsMarketAlignment(
                string candidateDir,
                string stratName,
                Strategy strategy,
                StrategyValidationVerdict stratVerdict,
                IndependentMarketAnalysisDto market,
                PersonalTradingProfileDto brain,
                DecisionRiskEvaluationDto risk)
        {
            var missing = new List<string>();
            var satisfied = new List<string>();
            int score = 60;

            if (stratVerdict != null)
            {
                satisfied.AddRange(stratVerdict.SatisfiedRules);
                missing.AddRange(stratVerdict.MissingRules);
                score = Math.Max(30, stratVerdict.ConfluenceScore);
            }

            if (candidateDir == "WAIT" || market.IndependentMarketBias == "NEUTRAL")
            {
                missing.Add("Clear directional break of structure (BOS/CHoCH)");
                score = Math.Min(score, 50);
            }
            else
            {
                bool marketSupports = (candidateDir == "BUY" && market.IndependentMarketBias == "BULLISH") ||
                                      (candidateDir == "SELL" && market.IndependentMarketBias == "BEARISH");
                bool htfOpposes = (candidateDir == "BUY" && market.HigherTimeframeBias == "BEARISH") ||
                                  (candidateDir == "SELL" && market.HigherTimeframeBias == "BULLISH");

                if (marketSupports)
                {
                    satisfied.Add($"Independent Market Bias aligned ({market.IndependentMarketBias})");
                    score += 15;
                }
                else
                {
                    missing.Add($"Independent market bias ({market.IndependentMarketBias}) does not confirm {candidateDir}");
                    score -= 20;
                }

                if (htfOpposes)
                {
                    missing.Add($"Higher timeframe ({market.HigherTimeframe}: {market.HigherTimeframeBias}) opposes {candidateDir}");
                    score -= 20;
                }
                else if (market.HigherTimeframeBias == "INSUFFICIENT_DATA")
                {
                    missing.Add($"Higher timeframe ({market.HigherTimeframe}) confirmation unavailable");
                }
            }

            // Brain session / direction compatibility
            if (brain != null && brain.TotalClosedTradesAnalyzed >= 3)
            {
                if (string.Equals(brain.WeakestSession, market.ActiveTradingSession, StringComparison.OrdinalIgnoreCase))
                {
                    missing.Add($"Personal Brain flags weak historical edge in {market.ActiveTradingSession} session");
                    score -= 10;
                }
                else if (string.Equals(brain.PreferredSession, market.ActiveTradingSession, StringComparison.OrdinalIgnoreCase))
                {
                    satisfied.Add($"Session matches Personal Brain top edge ({brain.PreferredSession})");
                    score += 10;
                }
            }

            if (risk.IsPoorRiskReward) missing.Add("Minimum Planned Risk:Reward >= 1.5R");
            if (risk.IsOvertradingRisk) missing.Add("Daily trade limit discipline");

            score = Math.Max(0, Math.Min(100, score));

            bool conflicting = (candidateDir == "BUY" && market.IndependentMarketBias == "BEARISH") ||
                               (candidateDir == "SELL" && market.IndependentMarketBias == "BULLISH") ||
                               (candidateDir == "BUY" && market.HigherTimeframeBias == "BEARISH") ||
                               (candidateDir == "SELL" && market.HigherTimeframeBias == "BULLISH");

            string alignment = conflicting ? "CONFLICTING" : (missing.Count == 0 ? "ALIGNED" : "PARTIAL");
            string summary = $"{stratName}: {score}% compatible ({alignment}). " +
                             (conflicting ? "Personal/proposed direction conflicts with Independent HTF/LTF structure." : "Aligned within strategy & personal style parameters.");

            return (summary, score, alignment, !conflicting, missing, satisfied);
        }

        private void PersistAnalysisAndComparison(int callerId, SetupValidationRequestDto req, AiStructuredSetupAnalysisDto result)
        {
            if (callerId <= 0) return;

            _memoryStore.RecordSetupAnalysis(callerId, result);

            string personalRec = result.PersonalCompatibilityScore >= 65
                ? $"{result.Direction} ({result.FinalVerdict})"
                : "WAIT / REJECT";

            string agreement = result.BrainVsMarketAlignment == "ALIGNED"
                ? "FULL_AGREEMENT"
                : (result.BrainVsMarketAlignment == "CONFLICTING" ? "DIVERGENT" : "PARTIAL_AGREEMENT");

            _memoryStore.RecordOrUpdateDecisionComparison(callerId, new DecisionComparisonItemDto
            {
                AnalysisId = result.AnalysisId,
                Symbol = result.Instrument,
                Timeframe = result.CurrentTimeframe,
                DecisionTimeUtc = result.GeneratedAtUtc,
                ActualDecision = string.IsNullOrWhiteSpace(req.ProposedDirection) ? $"ANALYZED_{result.Direction}" : req.ProposedDirection.ToUpperInvariant(),
                PersonalBrainRecommendation = personalRec,
                IndependentMarketBias = result.IndependentMarketBias,
                ActualOutcome = "PENDING_OUTCOME",
                AgreementStatus = agreement,
                AgreementRationale = result.Explanation
            });
        }
    }
}
