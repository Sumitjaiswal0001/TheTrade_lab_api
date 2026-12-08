using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Threading.Tasks;
using Project;
using Project.AiTraderClone;

namespace ProjectAPI.Services.AiTraderClone
{
    /// <summary>
    /// Module 10: Decision Comparison Engine.
    /// Compares User's actual decision vs Personal Trading Brain vs Independent Market Analysis
    /// vs Actual Market Outcome, explaining why they agreed or disagreed.
    /// </summary>
    public class DecisionComparisonService
    {
        private static readonly Lazy<DecisionComparisonService> _instance =
            new Lazy<DecisionComparisonService>(() => new DecisionComparisonService());

        public static DecisionComparisonService Instance => _instance.Value;

        private readonly AiTradingMemoryStore _memoryStore;

        public DecisionComparisonService(AiTradingMemoryStore memoryStore = null)
        {
            _memoryStore = memoryStore ?? AiTradingMemoryStore.Instance;
        }

        public async Task<List<DecisionComparisonItemDto>> GetComparisonsForCallerAsync(
            int callerId,
            bool isSuperAdmin,
            int? tradingAccountId = null)
        {
            ExecutionGuard.AssertExecutionProhibited();

            var memory = _memoryStore.GetSnapshot(callerId);
            var storedComparisons = memory.DecisionComparisons ?? new List<DecisionComparisonItemDto>();

            List<Trade> recentClosed = new List<Trade>();
            try
            {
                using (var db = new MyTradeLabContext())
                {
                    var accQuery = db.TradingAccounts.Where(a => isSuperAdmin || a.CreatedBy == callerId);
                    if (tradingAccountId.HasValue && tradingAccountId.Value > 0)
                    {
                        accQuery = accQuery.Where(a => a.TradingAccountId == tradingAccountId.Value);
                    }
                    var accIds = await accQuery.Select(a => a.TradingAccountId).ToListAsync().ConfigureAwait(false);
                    if (accIds.Count > 0)
                    {
                        var raw = await db.Trades
                            .Where(t => accIds.Contains(t.TradingAccountId) && t.Status != 0)
                            .OrderByDescending(t => t.CloseTime ?? t.OpenTime)
                            .Take(40)
                            .ToListAsync()
                            .ConfigureAwait(false);
                        recentClosed = raw.Where(TradeReconciliationEngine.IsCompletedTrade).ToList();
                    }
                }
            }
            catch { }

            var brain = await PersonalTradingBrainService.Instance.BuildProfileForCallerAsync(callerId, isSuperAdmin, tradingAccountId).ConfigureAwait(false);
            return BuildComparisons(recentClosed, brain, storedComparisons, memory.RecentSetupAnalyses);
        }

        public List<DecisionComparisonItemDto> BuildComparisons(
            IEnumerable<Trade> closedTrades,
            PersonalTradingProfileDto brain,
            IEnumerable<DecisionComparisonItemDto> storedAnalyses = null,
            IEnumerable<AiStructuredSetupAnalysisDto> recordedChartAnalyses = null)
        {
            var results = new List<DecisionComparisonItemDto>();
            var existingList = (storedAnalyses ?? Enumerable.Empty<DecisionComparisonItemDto>()).ToList();
            var analysisPool = (recordedChartAnalyses ?? Enumerable.Empty<AiStructuredSetupAnalysisDto>()).ToList();

            foreach (var item in existingList)
            {
                results.Add(item);
            }

            foreach (var trade in (closedTrades ?? Enumerable.Empty<Trade>()).Take(20))
            {
                if (results.Any(r => r.TradeId == trade.TradeId)) continue;

                string actualDir = trade.TradeType == 2 ? "SELL" : "BUY";
                string session = PersonalTradingBrainService.ClassifySession(trade);
                string setup = !string.IsNullOrWhiteSpace(trade.SetupStrategy) ? trade.SetupStrategy : "Discretionary";

                // Personal Brain recommendation based on learned instrument/session/setup performance
                var setupStat = brain?.SetupStats?.FirstOrDefault(s => string.Equals(s.SetupName, setup, StringComparison.OrdinalIgnoreCase));
                var sessionStat = brain?.SessionStats?.FirstOrDefault(s => string.Equals(s.SessionName, session, StringComparison.OrdinalIgnoreCase));
                var instStat = brain?.InstrumentStats?.FirstOrDefault(i => string.Equals(i.Symbol, trade.Symbol, StringComparison.OrdinalIgnoreCase));

                bool brainFavors = true;
                var reasons = new List<string>();
                if (setupStat != null && setupStat.TradeCount >= 3 && !setupStat.IsEdgePositive)
                {
                    brainFavors = false;
                    reasons.Add($"Setup '{setup}' has negative historical expectancy (${setupStat.Expectancy:0.##})");
                }
                if (sessionStat != null && sessionStat.TradeCount >= 3 && sessionStat.NetProfit < 0m)
                {
                    brainFavors = false;
                    reasons.Add($"Session '{session}' is net negative (${sessionStat.NetProfit:0.##})");
                }
                if (instStat != null && instStat.TradeCount >= 2)
                {
                    decimal dirNet = actualDir == "BUY" ? instStat.BuyNetProfit : instStat.SellNetProfit;
                    if (dirNet < 0m)
                    {
                        reasons.Add($"{trade.Symbol} {actualDir} direction is historically negative (${dirNet:0.##})");
                    }
                }

                string brainRec = brainFavors ? $"{actualDir} (ALIGNED)" : "WAIT / AVOID";
                var matchedScan = analysisPool.FirstOrDefault(a =>
                    string.Equals(a.Instrument, trade.Symbol, StringComparison.OrdinalIgnoreCase) &&
                    Math.Abs((a.GeneratedAtUtc - trade.OpenTime).TotalHours) <= 24);
                string mktBias = matchedScan != null
                    ? $"{matchedScan.IndependentMarketBias} (Verified {matchedScan.CurrentTimeframe} Scan)"
                    : "UNANALYZED_HISTORICAL (No Entry Scan)";

                string agreement = brainFavors ? "FULL_AGREEMENT" : "DIVERGENT";
                string outcome = trade.NetProfit > 0m ? "WIN" : (trade.NetProfit < 0m ? "LOSS" : "BREAKEVEN");
                bool? outcomeAlignedWithAi = brainFavors ? (trade.NetProfit >= 0m) : (trade.NetProfit < 0m);

                string rationale = reasons.Count > 0
                    ? $"Disagreement reasons: {string.Join("; ", reasons)}. Realized outcome: {outcome} (${trade.NetProfit:0.##})."
                    : $"Personal Brain supported {actualDir} via {setup} during {session}. Realized outcome: {outcome} (${trade.NetProfit:0.##}).";

                results.Add(new DecisionComparisonItemDto
                {
                    ComparisonId = $"TRD_{trade.TradeId}",
                    TradeId = trade.TradeId,
                    Symbol = trade.Symbol,
                    Timeframe = session,
                    DecisionTimeUtc = trade.OpenTime,
                    ActualDecision = $"{actualDir} ({setup})",
                    PersonalBrainRecommendation = brainRec,
                    IndependentMarketBias = mktBias,
                    ActualOutcome = $"{outcome} (${trade.NetProfit:0.##})",
                    RealizedNetProfit = Math.Round(trade.NetProfit, 2),
                    RealizedRMultiple = trade.RMultiple,
                    AgreementStatus = agreement,
                    AgreementRationale = rationale,
                    WasOutcomeAlignedWithAi = outcomeAlignedWithAi
                });
            }

            return results.OrderByDescending(r => r.DecisionTimeUtc).ToList();
        }

        public DecisionComparisonItemDto RecordOutcome(
            int callerId,
            string analysisId,
            int? tradeId,
            string actualOutcome,
            decimal? realizedNetProfit,
            decimal? realizedRMultiple)
        {
            ExecutionGuard.AssertExecutionProhibited();

            var snap = _memoryStore.GetSnapshot(callerId);
            var existing = snap.DecisionComparisons.FirstOrDefault(c =>
                (!string.IsNullOrWhiteSpace(analysisId) && string.Equals(c.AnalysisId, analysisId, StringComparison.OrdinalIgnoreCase)) ||
                (tradeId.HasValue && c.TradeId == tradeId.Value));

            if (existing == null)
            {
                existing = new DecisionComparisonItemDto
                {
                    ComparisonId = Guid.NewGuid().ToString("N").Substring(0, 12),
                    AnalysisId = analysisId,
                    TradeId = tradeId,
                    DecisionTimeUtc = DateTime.UtcNow,
                    ActualDecision = "RECORDED_TRADE",
                    PersonalBrainRecommendation = "N/A",
                    IndependentMarketBias = "N/A"
                };
            }

            existing.ActualOutcome = string.IsNullOrWhiteSpace(actualOutcome)
                ? (realizedNetProfit.HasValue ? (realizedNetProfit.Value > 0m ? "WIN" : (realizedNetProfit.Value < 0m ? "LOSS" : "BREAKEVEN")) : "RECORDED")
                : actualOutcome;
            existing.RealizedNetProfit = realizedNetProfit;
            existing.RealizedRMultiple = realizedRMultiple;
            if (realizedNetProfit.HasValue)
            {
                bool aiRecommendedTrade = existing.PersonalBrainRecommendation != null && !existing.PersonalBrainRecommendation.StartsWith("WAIT", StringComparison.OrdinalIgnoreCase);
                existing.WasOutcomeAlignedWithAi = aiRecommendedTrade ? (realizedNetProfit.Value > 0m) : (realizedNetProfit.Value <= 0m);
            }

            var saved = _memoryStore.RecordOrUpdateDecisionComparison(callerId, existing);

            // Phase 9: Learn from closed trade outcome without rewriting historical analysis
            var origAnalysis = !string.IsNullOrWhiteSpace(analysisId)
                ? snap.RecentSetupAnalyses.FirstOrDefault(a => string.Equals(a.AnalysisId, analysisId, StringComparison.OrdinalIgnoreCase))
                : null;

            var correct = new List<string>();
            var incorrect = new List<string>();
            var mistakes = new List<string>();

            bool isWin = string.Equals(existing.ActualOutcome, "WIN", StringComparison.OrdinalIgnoreCase) || (realizedNetProfit.HasValue && realizedNetProfit.Value > 0m);
            bool isLoss = string.Equals(existing.ActualOutcome, "LOSS", StringComparison.OrdinalIgnoreCase) || (realizedNetProfit.HasValue && realizedNetProfit.Value < 0m);

            if (origAnalysis != null)
            {
                if (isWin && string.Equals(origAnalysis.FinalVerdict, "Valid", StringComparison.OrdinalIgnoreCase))
                {
                    correct.Add($"Original VALID verdict with {origAnalysis.IndependentMarketBias} bias aligned with profitable move.");
                }
                else if (isLoss && string.Equals(origAnalysis.FinalVerdict, "Valid", StringComparison.OrdinalIgnoreCase))
                {
                    incorrect.Add($"Setup marked VALID ({origAnalysis.IndependentMarketBias}), but trade closed at loss ({realizedNetProfit ?? 0m:0.##}).");
                }
                else if (isLoss && !string.Equals(origAnalysis.FinalVerdict, "Valid", StringComparison.OrdinalIgnoreCase))
                {
                    correct.Add($"AI caution ({origAnalysis.FinalVerdict}) correctly warned against execution ({origAnalysis.BrainVsMarketAlignment}).");
                    mistakes.Add("Executed despite AI Wait/Invalid warning.");
                }
            }

            if (realizedRMultiple.HasValue && realizedRMultiple.Value <= -1.5m)
            {
                mistakes.Add($"Oversized realized loss ({realizedRMultiple.Value:0.##}R).");
            }
            string adherence = mistakes.Count == 0 && (origAnalysis == null || string.Equals(origAnalysis.FinalVerdict, "Valid", StringComparison.OrdinalIgnoreCase))
                ? "HIGH"
                : (mistakes.Count >= 2 ? "LOW" : "MODERATE");

            string insight = mistakes.Count > 0
                ? $"{saved.Symbol}: {string.Join(" ", mistakes)} Outcome: {saved.ActualOutcome}."
                : $"{saved.Symbol}: Outcome {saved.ActualOutcome} ({realizedRMultiple ?? 0m:0.##}R) with {adherence} adherence.";

            _memoryStore.AppendOutcomeAttributionAndLearningVersion(callerId, new OutcomeAttributionDto
            {
                AnalysisId = analysisId,
                TradeId = tradeId,
                Symbol = saved.Symbol,
                OriginalVerdict = origAnalysis?.FinalVerdict ?? saved.PersonalBrainRecommendation,
                OriginalMarketBias = origAnalysis?.IndependentMarketBias ?? saved.IndependentMarketBias,
                ActualOutcome = saved.ActualOutcome,
                RealizedNetProfit = realizedNetProfit,
                RealizedRMultiple = realizedRMultiple,
                CorrectAssumptions = correct,
                IncorrectAssumptions = incorrect,
                StrategyAdherenceRating = adherence,
                ExecutionMistakesObserved = mistakes,
                DerivedInsight = insight
            }, "OUTCOME_ATTRIBUTION", snap.LatestBrainProfile);

            return saved;
        }
    }
}
