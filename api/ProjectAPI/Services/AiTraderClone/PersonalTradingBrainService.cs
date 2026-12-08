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
    /// Module 1: Personal Trading Brain.
    /// Reads historical closed trades, open positions, manually defined strategies, reflections,
    /// pre-market plans, and AI memory feedback (strictly read-only) to build a calibrated
    /// profile of how the user actually trades.
    /// </summary>
    public class PersonalTradingBrainService
    {
        private static readonly Lazy<PersonalTradingBrainService> _instance =
            new Lazy<PersonalTradingBrainService>(() => new PersonalTradingBrainService());

        public static PersonalTradingBrainService Instance => _instance.Value;

        private readonly AiTradingMemoryStore _memoryStore;

        public PersonalTradingBrainService(AiTradingMemoryStore memoryStore = null)
        {
            _memoryStore = memoryStore ?? AiTradingMemoryStore.Instance;
        }

        public async Task<PersonalTradingProfileDto> BuildProfileForCallerAsync(
            int callerId,
            bool isSuperAdmin,
            int? tradingAccountId = null)
        {
            ExecutionGuard.AssertExecutionProhibited();

            List<Trade> trades = new List<Trade>();
            List<Strategy> strategies = new List<Strategy>();
            List<Reflection> reflections = new List<Reflection>();
            List<PreMarketPlan> plans = new List<PreMarketPlan>();
            List<StrategyVersion> versions = new List<StrategyVersion>();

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
                        trades = await db.Trades
                            .Where(t => accIds.Contains(t.TradingAccountId) && t.Status != 0)
                            .OrderByDescending(t => t.CloseTime ?? t.OpenTime)
                            .Take(1000)
                            .ToListAsync()
                            .ConfigureAwait(false);

                        reflections = await db.Reflections
                            .Where(r => accIds.Contains(r.TradingAccountId) && r.Status != 0)
                            .OrderByDescending(r => r.ReflectionDate)
                            .Take(100)
                            .ToListAsync()
                            .ConfigureAwait(false);

                        plans = await db.PreMarketPlans
                            .Where(p => accIds.Contains(p.TradingAccountId) && p.Status != 0)
                            .OrderByDescending(p => p.PlanDate)
                            .Take(100)
                            .ToListAsync()
                            .ConfigureAwait(false);
                    }

                    strategies = await db.Strategies
                        .Where(s => s.Status != 0 && (isSuperAdmin || s.CreatedBy == null || s.CreatedBy == callerId))
                        .ToListAsync()
                        .ConfigureAwait(false);

                    var stratIds = strategies.Select(s => s.StrategyId).ToList();
                    if (stratIds.Count > 0)
                    {
                        versions = await db.StrategyVersions
                            .Where(v => stratIds.Contains(v.StrategyId))
                            .ToListAsync()
                            .ConfigureAwait(false);
                    }
                }
            }
            catch
            {
                // Graceful disconnected fallback
            }

            var memory = _memoryStore.GetSnapshot(callerId);
            var profile = BuildProfile(callerId, trades, strategies, reflections, plans, memory);

            var versionSummaries = strategies.Select(s =>
            {
                int vCount = versions.Count(v => v.StrategyId == s.StrategyId);
                return $"{s.Name} ({s.Timeframe ?? "Multi-TF"}, Target R: {s.TargetRMultiple ?? 2.0m}R, Versions: {Math.Max(1, vCount)})";
            }).ToList();

            _memoryStore.SaveBrainProfile(callerId, profile, versionSummaries);
            return profile;
        }

        public PersonalTradingProfileDto BuildProfile(
            int callerId,
            IEnumerable<Trade> allTrades,
            IEnumerable<Strategy> strategies = null,
            IEnumerable<Reflection> reflections = null,
            IEnumerable<PreMarketPlan> plans = null,
            AiTradingMemorySnapshotDto memory = null)
        {
            var rawList = (allTrades ?? Enumerable.Empty<Trade>()).Where(t => t != null && t.Status != 0).ToList();
            var closedTrades = rawList.Where(TradeReconciliationEngine.IsCompletedTrade).ToList();
            var openTrades = rawList.Where(TradeReconciliationEngine.IsOpenTrade).ToList();
            var strategyList = (strategies ?? Enumerable.Empty<Strategy>()).Where(s => s != null && s.Status != 0).ToList();
            var reflectionList = (reflections ?? Enumerable.Empty<Reflection>()).Where(r => r != null && r.Status != 0).ToList();
            var planList = (plans ?? Enumerable.Empty<PreMarketPlan>()).Where(p => p != null && p.Status != 0).ToList();

            var profile = new PersonalTradingProfileDto
            {
                CallerId = callerId,
                TotalClosedTradesAnalyzed = closedTrades.Count,
                OpenPositionsCount = openTrades.Count,
                StrategiesDefinedCount = strategyList.Count,
                JournalNotesCount = closedTrades.Count(t => !string.IsNullOrWhiteSpace(t.Notes)),
                ReflectionsCount = reflectionList.Count,
                ProfileUpdatedAtUtc = DateTime.UtcNow
            };

            if (closedTrades.Count == 0)
            {
                profile.PreferredDirection = "INSUFFICIENT_DATA";
                profile.PreferredSession = "INSUFFICIENT_DATA";
                profile.WeakestSession = "INSUFFICIENT_DATA";
                profile.PreferredInstrument = "INSUFFICIENT_DATA";
                profile.BestSetupName = strategyList.FirstOrDefault()?.Name ?? "INSUFFICIENT_DATA";
                profile.WeakestSetupName = "INSUFFICIENT_DATA";
                profile.LearningMaturityLevel = "ColdStart";
                profile.LearningProgressPercent = Math.Min(25, strategyList.Count * 8);
                profile.RiskBehavior.RiskAppetiteClassification = "INSUFFICIENT_DATA";
                profile.RiskBehavior.RiskDisciplineScore = 50;
                profile.SummaryNarrative = "Insufficient closed trade history to calibrate Personal Trading Brain yet. Import or close trades to train your profile.";
                return profile;
            }

            var metrics = RiskEngine.CalculateAggregateMetrics(closedTrades);
            profile.OverallWinRate = metrics.WinRate;
            profile.TotalNetProfit = metrics.NetProfit;
            profile.ProfitFactor = metrics.ProfitFactor;
            profile.ExpectancyPerTrade = Math.Round(metrics.NetProfit / closedTrades.Count, 2);

            // Average holding duration
            var durations = closedTrades
                .Where(t => t.CloseTime.HasValue && t.CloseTime.Value >= t.OpenTime)
                .Select(t => (decimal)(t.CloseTime.Value - t.OpenTime).TotalMinutes)
                .ToList();
            profile.AverageHoldingMinutes = durations.Count > 0 ? Math.Round(durations.Average(), 1) : 0m;

            // Direction preference (Buy = 1, Sell = 2)
            var buys = closedTrades.Where(t => t.TradeType == 1).ToList();
            var sells = closedTrades.Where(t => t.TradeType == 2).ToList();
            if (buys.Count > sells.Count * 1.25m) profile.PreferredDirection = "LONG";
            else if (sells.Count > buys.Count * 1.25m) profile.PreferredDirection = "SHORT";
            else profile.PreferredDirection = "BALANCED";

            // Setup / Strategy breakdown
            profile.SetupStats = closedTrades
                .GroupBy(t =>
                {
                    if (!string.IsNullOrWhiteSpace(t.SetupStrategy)) return t.SetupStrategy.Trim();
                    if (t.StrategyId.HasValue)
                    {
                        var st = strategyList.FirstOrDefault(s => s.StrategyId == t.StrategyId.Value);
                        if (st != null) return st.Name;
                    }
                    return "Discretionary / Untagged";
                }, StringComparer.OrdinalIgnoreCase)
                .Select(g => BuildSetupStat(g.Key, g.ToList(), strategyList))
                .OrderByDescending(s => s.TradeCount)
                .ToList();

            var qualifiedSetups = profile.SetupStats.Where(s => s.TradeCount >= 2).ToList();
            var setupPool = qualifiedSetups.Count > 0 ? qualifiedSetups : profile.SetupStats;
            profile.BestSetupName = setupPool.OrderByDescending(s => s.Expectancy).ThenByDescending(s => s.WinRate).FirstOrDefault()?.SetupName ?? "None";
            profile.WeakestSetupName = setupPool.OrderBy(s => s.Expectancy).ThenBy(s => s.WinRate).FirstOrDefault()?.SetupName ?? "None";

            // Session breakdown
            profile.SessionStats = closedTrades
                .GroupBy(t => ClassifySession(t), StringComparer.OrdinalIgnoreCase)
                .Select(g => BuildSessionStat(g.Key, g.ToList()))
                .OrderByDescending(s => s.TradeCount)
                .ToList();

            profile.PreferredSession = profile.SessionStats.OrderByDescending(s => s.NetProfit).ThenByDescending(s => s.WinRate).FirstOrDefault()?.SessionName ?? "Standard";
            profile.WeakestSession = profile.SessionStats.OrderBy(s => s.NetProfit).ThenBy(s => s.WinRate).FirstOrDefault()?.SessionName ?? "Standard";

            // Instrument breakdown
            profile.InstrumentStats = closedTrades
                .GroupBy(t => (t.Symbol ?? "UNKNOWN").Trim().ToUpperInvariant())
                .Select(g =>
                {
                    var list = g.ToList();
                    var gMetrics = RiskEngine.CalculateAggregateMetrics(list);
                    var gBuys = list.Where(x => x.TradeType == 1).ToList();
                    var gSells = list.Where(x => x.TradeType == 2).ToList();
                    var rList = list.Where(x => x.RMultiple.HasValue).Select(x => x.RMultiple.Value).ToList();
                    return new PersonalInstrumentStatDto
                    {
                        Symbol = g.Key,
                        TradeCount = list.Count,
                        Wins = gMetrics.WinningTrades,
                        WinRate = gMetrics.WinRate,
                        NetProfit = gMetrics.NetProfit,
                        BuyWinRate = gBuys.Count > 0 ? Math.Round((decimal)gBuys.Count(x => x.NetProfit > 0) / gBuys.Count * 100m, 2) : 0m,
                        SellWinRate = gSells.Count > 0 ? Math.Round((decimal)gSells.Count(x => x.NetProfit > 0) / gSells.Count * 100m, 2) : 0m,
                        BuyNetProfit = Math.Round(gBuys.Sum(x => x.NetProfit), 2),
                        SellNetProfit = Math.Round(gSells.Sum(x => x.NetProfit), 2),
                        AverageRMultiple = rList.Count > 0 ? Math.Round(rList.Average(), 2) : 0m
                    };
                })
                .OrderByDescending(i => i.TradeCount)
                .ToList();

            profile.PreferredInstrument = profile.InstrumentStats.OrderByDescending(i => i.TradeCount).FirstOrDefault()?.Symbol ?? "XAUUSD";

            // Recurring mistakes & heuristic patterns
            profile.RecurringMistakes = ExtractMistakeStats(closedTrades, memory);

            // Risk behavior
            profile.RiskBehavior = BuildRiskBehavior(closedTrades);

            // Learning maturity
            int feedbackCount = memory?.FeedbackAndMistakes?.Count ?? 0;
            int totalKnowledgePoints = closedTrades.Count + (strategyList.Count * 4) + (reflectionList.Count * 2) + (planList.Count * 2) + feedbackCount;
            profile.LearningProgressPercent = Math.Min(100, (int)Math.Round(Math.Min(100.0, totalKnowledgePoints * 2.0)));
            profile.LearningMaturityLevel = closedTrades.Count >= 50
                ? "DeeplyTrained"
                : (closedTrades.Count >= 15 ? "Calibrated" : "Emerging");

            // Strengths & weaknesses
            BuildStrengthsAndWeaknesses(profile, memory);

            // Personal Trading DNA Engine (separating observed facts vs AI hypotheses)
            profile.TradingDna = BuildTradingDna(profile, closedTrades, strategyList, reflectionList, memory);

            profile.SummaryNarrative =
                $"Calibrated on {profile.TotalClosedTradesAnalyzed} closed trades ({profile.OverallWinRate:0.#}% WR, PF {profile.ProfitFactor:0.##}, Net ${profile.TotalNetProfit:0.##}). " +
                $"Strongest edge: {profile.BestSetupName} in {profile.PreferredSession} on {profile.PreferredInstrument}. " +
                (profile.RecurringMistakes.Count > 0
                    ? $"Top leak to eliminate: {profile.RecurringMistakes[0].Tag} ({profile.RecurringMistakes[0].Occurrences} occurrences)."
                    : "Execution discipline is clean with minimal mistake tags.");

            return profile;
        }

        private static PersonalTradingDnaDto BuildTradingDna(
            PersonalTradingProfileDto profile,
            List<Trade> closedTrades,
            List<Strategy> strategies,
            List<Reflection> reflections,
            AiTradingMemorySnapshotDto memory)
        {
            var dna = new PersonalTradingDnaDto { CalibratedAtUtc = DateTime.UtcNow };
            if (closedTrades == null || closedTrades.Count == 0)
            {
                dna.ObservedFacts.Add("0 closed trades available.");
                dna.AiHypotheses.Add("Hypothesis: At least 15 closed trades are required before personal pattern hypotheses carry predictive value.");
                return dna;
            }

            // Winning vs Losing hold time DNA
            var winHolds = closedTrades.Where(t => t.NetProfit > 0m && t.CloseTime.HasValue && t.CloseTime.Value >= t.OpenTime)
                .Select(t => (decimal)(t.CloseTime.Value - t.OpenTime).TotalMinutes).ToList();
            var lossHolds = closedTrades.Where(t => t.NetProfit < 0m && t.CloseTime.HasValue && t.CloseTime.Value >= t.OpenTime)
                .Select(t => (decimal)(t.CloseTime.Value - t.OpenTime).TotalMinutes).ToList();

            dna.AverageWinningHoldMinutes = winHolds.Count > 0 ? Math.Round(winHolds.Average(), 1) : 0m;
            dna.AverageLosingHoldMinutes = lossHolds.Count > 0 ? Math.Round(lossHolds.Average(), 1) : 0m;

            if (winHolds.Count > 0 && lossHolds.Count > 0)
            {
                dna.EntryExitPatterns.Add($"Winning trades held avg {dna.AverageWinningHoldMinutes:0.#}m vs losing trades {dna.AverageLosingHoldMinutes:0.#}m.");
                if (dna.AverageLosingHoldMinutes > dna.AverageWinningHoldMinutes * 1.35m)
                {
                    dna.EntryExitPatterns.Add("Disposition signature observed: losers are held longer than winners.");
                    dna.AiHypotheses.Add($"Hypothesis: Setting time-based stop review at {Math.Round(dna.AverageWinningHoldMinutes * 1.2m, 0)}m may reduce stagnation losses (requires forward testing).");
                }
            }

            // Most profitable vs losing conditions (Symbol + Session + Direction)
            var condGroups = closedTrades
                .GroupBy(t => new { Symbol = (t.Symbol ?? "UNKNOWN").ToUpperInvariant(), Session = ClassifySession(t), Dir = t.TradeType == 2 ? "SELL" : "BUY" })
                .Select(g =>
                {
                    var m = RiskEngine.CalculateAggregateMetrics(g.ToList());
                    return new { g.Key.Symbol, g.Key.Session, g.Key.Dir, Count = g.Count(), WR = m.WinRate, Net = m.NetProfit };
                })
                .ToList();

            foreach (var c in condGroups.Where(x => x.Net > 0m).OrderByDescending(x => x.Net).Take(4))
            {
                dna.MostProfitableConditions.Add($"{c.Symbol} {c.Dir} in {c.Session}: {c.Count} trades, {c.WR:0.#}% WR, +${c.Net:0.##}");
            }
            foreach (var c in condGroups.Where(x => x.Net < 0m).OrderBy(x => x.Net).Take(4))
            {
                dna.MostCommonLosingConditions.Add($"{c.Symbol} {c.Dir} in {c.Session}: {c.Count} trades, {c.WR:0.#}% WR, ${c.Net:0.##}");
            }

            dna.BestTradingSessions = profile.SessionStats
                .Where(s => s.NetProfit > 0m)
                .OrderByDescending(s => s.NetProfit)
                .Select(s => $"{s.SessionName} (+${s.NetProfit:0.##}, {s.WinRate:0.#}% WR, {s.TradeCount}t)")
                .Take(3)
                .ToList();

            dna.PreferredTimeframes = strategies
                .Where(s => !string.IsNullOrWhiteSpace(s.Timeframe))
                .Select(s => s.Timeframe.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(4)
                .ToList();
            if (dna.PreferredTimeframes.Count == 0)
            {
                dna.PreferredTimeframes.Add(dna.AverageWinningHoldMinutes <= 45m ? "Scalp (M5/M15)" : "Intraday (M15/H1)");
            }

            dna.MostReliableEntryConfirmations = profile.SetupStats
                .Where(s => s.NetProfit > 0m && s.WinRate >= 50m)
                .OrderByDescending(s => s.Expectancy)
                .Select(s => $"{s.SetupName}: {s.WinRate:0.#}% WR, Avg {s.AverageRMultiple:0.##}R (${s.Expectancy:0.##}/trade over {s.TradeCount}t)")
                .Take(4)
                .ToList();

            dna.RecurringDisciplineViolations = profile.RecurringMistakes
                .Select(m => $"{m.Tag}: {m.Occurrences}x (${m.TotalPnlImpact:0.##} impact)")
                .Take(5)
                .ToList();

            dna.HistoricalRiskRewardTendencies.Add($"Avg Planned R:R: {profile.RiskBehavior.AverageRiskRewardPlanned:0.##}R | Avg Realized R: {profile.RiskBehavior.AverageRealizedRMultiple:0.##}R");
            dna.HistoricalRiskRewardTendencies.Add($"Stop-Loss Coverage: {profile.RiskBehavior.StopLossUsageRatePercent:0.#}% | Take-Profit Coverage: {profile.RiskBehavior.TakeProfitUsageRatePercent:0.#}%");

            // Strictly separate Observed Facts vs AI-generated Hypotheses
            dna.ObservedFacts.Add($"Completed trades: {profile.TotalClosedTradesAnalyzed} | Open excluded: {profile.OpenPositionsCount}");
            dna.ObservedFacts.Add($"Win Rate: {profile.OverallWinRate:0.#}% | Profit Factor: {profile.ProfitFactor:0.##} | Expectancy: ${profile.ExpectancyPerTrade:0.##}");
            dna.ObservedFacts.Add($"Preferred Direction: {profile.PreferredDirection} | Top Session: {profile.PreferredSession}");
            if (reflections != null && reflections.Count > 0)
            {
                dna.ObservedFacts.Add($"Latest Journal Reflection ({reflections[0].Period}): {reflections[0].Title}");
            }

            if (profile.TotalClosedTradesAnalyzed < 15)
            {
                dna.AiHypotheses.Add($"Hypothesis (Small Sample n={profile.TotalClosedTradesAnalyzed}): Current {profile.BestSetupName} edge requires >= 15 closed trades to confirm stability.");
            }
            else if (dna.MostCommonLosingConditions.Count > 0)
            {
                dna.AiHypotheses.Add($"Hypothesis: Filtering out {dna.MostCommonLosingConditions[0]} could recover drawdown; validate in replay/paper before changing live rules.");
            }

            if (profile.RiskBehavior.AverageRiskRewardPlanned > 0m &&
                profile.RiskBehavior.AverageRealizedRMultiple < profile.RiskBehavior.AverageRiskRewardPlanned * 0.7m)
            {
                dna.AiHypotheses.Add($"Hypothesis: Realized R ({profile.RiskBehavior.AverageRealizedRMultiple:0.##}R) trails Planned R ({profile.RiskBehavior.AverageRiskRewardPlanned:0.##}R), suggesting premature manual profit exits.");
            }

            if (memory?.OutcomeAttributions != null && memory.OutcomeAttributions.Count > 0)
            {
                var latest = memory.OutcomeAttributions[0];
                dna.AiHypotheses.Add($"Hypothesis from latest closed-trade attribution ({latest.Symbol}): {latest.DerivedInsight}");
            }

            return dna;
        }

        public static string ClassifySession(Trade t)
        {
            if (t != null && !string.IsNullOrWhiteSpace(t.SessionName))
            {
                return t.SessionName.Trim();
            }

            if (t == null) return "Standard";
            int hour = t.OpenTime.Hour;
            if (hour >= 0 && hour < 7) return "Asia";
            if (hour >= 7 && hour < 13) return "London";
            if (hour >= 13 && hour < 17) return "NYAM";
            if (hour >= 17 && hour < 22) return "NYPM";
            return "Rollover";
        }

        private static PersonalSetupStatDto BuildSetupStat(string name, List<Trade> trades, List<Strategy> strategies)
        {
            var m = RiskEngine.CalculateAggregateMetrics(trades);
            var rList = trades.Where(t => t.RMultiple.HasValue).Select(t => t.RMultiple.Value).ToList();
            decimal maxDd = ComputeMaxDrawdownPercent(trades, 10000m);
            var matchedStrat = strategies.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            decimal expectancy = trades.Count > 0 ? Math.Round(m.NetProfit / trades.Count, 2) : 0m;

            return new PersonalSetupStatDto
            {
                SetupName = name,
                StrategyId = matchedStrat?.StrategyId ?? trades.FirstOrDefault(t => t.StrategyId.HasValue)?.StrategyId,
                TradeCount = trades.Count,
                Wins = m.WinningTrades,
                Losses = m.LosingTrades,
                Breakevens = m.BreakevenTrades,
                WinRate = m.WinRate,
                NetProfit = m.NetProfit,
                ProfitFactor = m.ProfitFactor,
                AverageRMultiple = rList.Count > 0 ? Math.Round(rList.Average(), 2) : 0m,
                Expectancy = expectancy,
                MaxDrawdownPercent = maxDd,
                IsEdgePositive = expectancy > 0 && m.ProfitFactor >= 1.1m
            };
        }

        private static PersonalSessionStatDto BuildSessionStat(string name, List<Trade> trades)
        {
            var m = RiskEngine.CalculateAggregateMetrics(trades);
            var rList = trades.Where(t => t.RMultiple.HasValue).Select(t => t.RMultiple.Value).ToList();
            return new PersonalSessionStatDto
            {
                SessionName = name,
                TradeCount = trades.Count,
                Wins = m.WinningTrades,
                Losses = m.LosingTrades,
                WinRate = m.WinRate,
                NetProfit = m.NetProfit,
                ProfitFactor = m.ProfitFactor,
                AverageRMultiple = rList.Count > 0 ? Math.Round(rList.Average(), 2) : 0m
            };
        }

        private static List<PersonalMistakeStatDto> ExtractMistakeStats(List<Trade> closedTrades, AiTradingMemorySnapshotDto memory)
        {
            var counts = new Dictionary<string, (int Count, decimal Pnl)>(StringComparer.OrdinalIgnoreCase);

            void AddMistake(string tag, decimal pnl)
            {
                if (string.IsNullOrWhiteSpace(tag)) return;
                string key = tag.Trim().ToUpperInvariant();
                if (key == "DISCIPLINED" || key == "NONE") return;
                if (!counts.ContainsKey(key)) counts[key] = (0, 0m);
                var prev = counts[key];
                counts[key] = (prev.Count + 1, prev.Pnl + pnl);
            }

            foreach (var t in closedTrades)
            {
                if (!string.IsNullOrWhiteSpace(t.MistakeTags))
                {
                    foreach (var raw in t.MistakeTags.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        AddMistake(raw, t.NetProfit);
                    }
                }

                if (!t.StopLoss.HasValue || t.StopLoss.Value <= 0m)
                {
                    AddMistake("NO_STOP_LOSS", t.NetProfit);
                }
                if (t.RMultiple.HasValue && t.RMultiple.Value <= -1.8m)
                {
                    AddMistake("OVERSIZED_LOSS_GT_1.8R", t.NetProfit);
                }
            }

            // Heuristic revenge trades: opening within 10 mins after a losing close
            var ordered = closedTrades.OrderBy(t => t.OpenTime).ToList();
            for (int i = 1; i < ordered.Count; i++)
            {
                var prev = ordered[i - 1];
                var curr = ordered[i];
                if (prev.NetProfit < 0m && prev.CloseTime.HasValue)
                {
                    var gapMin = (curr.OpenTime - prev.CloseTime.Value).TotalMinutes;
                    if (gapMin >= 0 && gapMin <= 10)
                    {
                        AddMistake("REVENGE_REENTRY_UNDER_10M", curr.NetProfit);
                    }
                }
            }

            if (memory?.FeedbackAndMistakes != null)
            {
                foreach (var fb in memory.FeedbackAndMistakes.Where(f => string.Equals(f.Category, "MISTAKE", StringComparison.OrdinalIgnoreCase)))
                {
                    AddMistake(fb.Title, 0m);
                }
            }

            int totalLosses = Math.Max(1, closedTrades.Count(t => t.NetProfit < 0m));

            return counts
                .Select(kv => new PersonalMistakeStatDto
                {
                    Tag = kv.Key,
                    Occurrences = kv.Value.Count,
                    TotalPnlImpact = Math.Round(kv.Value.Pnl, 2),
                    PercentOfLosses = Math.Round((decimal)kv.Value.Count / totalLosses * 100m, 1),
                    RemediationAdvice = GetMistakeAdvice(kv.Key)
                })
                .OrderByDescending(x => x.Occurrences)
                .ThenBy(x => x.TotalPnlImpact)
                .Take(10)
                .ToList();
        }

        private static string GetMistakeAdvice(string tag)
        {
            if (tag.Contains("NO_STOP_LOSS")) return "Always define hard Stop Loss before entry validation.";
            if (tag.Contains("REVENGE")) return "Enforce a 15-minute cooldown after any closed losing trade.";
            if (tag.Contains("OVERSIZED")) return "Honor original SL; never widen risk once inside a trade.";
            if (tag.Contains("FOMO")) return "Wait for candle close confirmation inside planned entry zone.";
            if (tag.Contains("OVERTRADING")) return "Cap daily trade count and stop once daily drawdown limit hits.";
            return "Audit setup checklist before execution and log adherence notes.";
        }

        private static PersonalRiskBehaviorDto BuildRiskBehavior(List<Trade> closedTrades)
        {
            int slCount = closedTrades.Count(t => t.StopLoss.HasValue && t.StopLoss.Value > 0m);
            int tpCount = closedTrades.Count(t => t.TakeProfit.HasValue && t.TakeProfit.Value > 0m);

            decimal slPct = Math.Round((decimal)slCount / closedTrades.Count * 100m, 1);
            decimal tpPct = Math.Round((decimal)tpCount / closedTrades.Count * 100m, 1);

            var plannedRRs = new List<decimal>();
            foreach (var t in closedTrades)
            {
                if (t.StopLoss.HasValue && t.TakeProfit.HasValue && t.OpenPrice > 0m)
                {
                    decimal slDist = Math.Abs(t.OpenPrice - t.StopLoss.Value);
                    decimal tpDist = Math.Abs(t.TakeProfit.Value - t.OpenPrice);
                    if (slDist > 0m && tpDist > 0m)
                    {
                        plannedRRs.Add(tpDist / slDist);
                    }
                }
            }

            var realizedR = closedTrades.Where(t => t.RMultiple.HasValue).Select(t => t.RMultiple.Value).ToList();
            var volumes = closedTrades.Where(t => t.Volume > 0m).Select(t => t.Volume).ToList();

            // Overtrading days (>= 6 trades/day) & revenge trades
            int overtradingDays = closedTrades.GroupBy(t => t.OpenTime.Date).Count(g => g.Count() >= 6);
            int revengeCount = 0;
            var ordered = closedTrades.OrderBy(t => t.OpenTime).ToList();
            for (int i = 1; i < ordered.Count; i++)
            {
                if (ordered[i - 1].NetProfit < 0m && ordered[i - 1].CloseTime.HasValue)
                {
                    double gap = (ordered[i].OpenTime - ordered[i - 1].CloseTime.Value).TotalMinutes;
                    if (gap >= 0 && gap <= 10) revengeCount++;
                }
            }

            int maxLossStreak = 0, curLossStreak = 0, currentStreak = 0;
            foreach (var t in closedTrades.OrderBy(t => t.CloseTime ?? t.OpenTime))
            {
                if (t.NetProfit > 0m)
                {
                    curLossStreak = 0;
                    currentStreak = currentStreak >= 0 ? currentStreak + 1 : 1;
                }
                else if (t.NetProfit < 0m)
                {
                    curLossStreak++;
                    if (curLossStreak > maxLossStreak) maxLossStreak = curLossStreak;
                    currentStreak = currentStreak <= 0 ? currentStreak - 1 : -1;
                }
            }

            int excessiveLosses = closedTrades.Count(t => t.RMultiple.HasValue && t.RMultiple.Value <= -1.8m);
            int score = 95;
            if (slPct < 80m) score -= 20;
            else if (slPct < 95m) score -= 8;
            if (revengeCount > 0) score -= Math.Min(25, revengeCount * 6);
            if (overtradingDays > 0) score -= Math.Min(20, overtradingDays * 5);
            if (excessiveLosses > 0) score -= Math.Min(15, excessiveLosses * 5);
            score = Math.Max(10, Math.Min(100, score));

            string appetite = score >= 80 && slPct >= 90m
                ? "Conservative / Disciplined"
                : (revengeCount > 2 || slPct < 60m ? "Aggressive / Erratic" : "Balanced");

            return new PersonalRiskBehaviorDto
            {
                StopLossUsageRatePercent = slPct,
                TakeProfitUsageRatePercent = tpPct,
                AverageRiskRewardPlanned = plannedRRs.Count > 0 ? Math.Round(plannedRRs.Average(), 2) : 0m,
                AverageRealizedRMultiple = realizedR.Count > 0 ? Math.Round(realizedR.Average(), 2) : 0m,
                AverageLotSize = volumes.Count > 0 ? Math.Round(volumes.Average(), 3) : 0m,
                MaxLotSize = volumes.Count > 0 ? Math.Round(volumes.Max(), 3) : 0m,
                OvertradingDaysCount = overtradingDays,
                RevengeTradeCount = revengeCount,
                ExcessiveLossTradesCount = excessiveLosses,
                MaxConsecutiveLosses = maxLossStreak,
                CurrentStreak = currentStreak,
                RiskAppetiteClassification = appetite,
                RiskDisciplineScore = score
            };
        }

        private static void BuildStrengthsAndWeaknesses(PersonalTradingProfileDto profile, AiTradingMemorySnapshotDto memory)
        {
            if (profile.OverallWinRate >= 52m)
                profile.LearnedStrengths.Add($"Consistent accuracy ({profile.OverallWinRate:0.#}% win rate across {profile.TotalClosedTradesAnalyzed} trades).");
            if (profile.ProfitFactor >= 1.5m)
                profile.LearnedStrengths.Add($"Strong Profit Factor of {profile.ProfitFactor:0.##} shows winners outpace losers.");
            if (profile.RiskBehavior.StopLossUsageRatePercent >= 90m)
                profile.LearnedStrengths.Add($"High stop-loss discipline ({profile.RiskBehavior.StopLossUsageRatePercent:0.#}% of trades protected).");

            var bestSession = profile.SessionStats.FirstOrDefault(s => s.TradeCount >= 2 && s.NetProfit > 0);
            if (bestSession != null)
                profile.LearnedStrengths.Add($"Best session edge in {bestSession.SessionName} ({bestSession.WinRate:0.#}% WR, +${bestSession.NetProfit:0.##}).");

            var bestSetup = profile.SetupStats.FirstOrDefault(s => s.IsEdgePositive);
            if (bestSetup != null)
                profile.LearnedStrengths.Add($"Proven edge with '{bestSetup.SetupName}' (Expectancy ${bestSetup.Expectancy:0.##}/trade).");

            if (profile.RiskBehavior.StopLossUsageRatePercent < 80m)
                profile.LearnedWeaknesses.Add($"Only {profile.RiskBehavior.StopLossUsageRatePercent:0.#}% of trades have recorded Stop Losses.");
            if (profile.RiskBehavior.RevengeTradeCount > 0)
                profile.LearnedWeaknesses.Add($"Revenge trading detected: {profile.RiskBehavior.RevengeTradeCount} rapid re-entries within 10m of a loss.");
            if (profile.RiskBehavior.OvertradingDaysCount > 0)
                profile.LearnedWeaknesses.Add($"Overtrading detected on {profile.RiskBehavior.OvertradingDaysCount} high-frequency session day(s).");

            var weakSess = profile.SessionStats.FirstOrDefault(s => s.TradeCount >= 2 && s.NetProfit < 0);
            if (weakSess != null)
                profile.LearnedWeaknesses.Add($"Negative expectancy during {weakSess.SessionName} (${weakSess.NetProfit:0.##} across {weakSess.TradeCount} trades).");

            if (memory?.FeedbackAndMistakes != null)
            {
                profile.FeedbackHighlights = memory.FeedbackAndMistakes
                    .Take(5)
                    .Select(f => $"[{f.Category}] {f.Title}: {f.Notes}")
                    .ToList();
            }
        }

        public static decimal ComputeMaxDrawdownPercent(List<Trade> trades, decimal baseCapital)
        {
            if (trades == null || trades.Count == 0) return 0m;
            decimal cap = baseCapital > 0m ? baseCapital : 10000m;
            decimal equity = cap;
            decimal peak = cap;
            decimal maxDdPct = 0m;
            foreach (var t in trades.OrderBy(t => t.CloseTime ?? t.OpenTime))
            {
                equity += t.NetProfit;
                if (equity > peak) peak = equity;
                if (peak > 0m)
                {
                    decimal dd = (peak - equity) / peak * 100m;
                    if (dd > maxDdPct) maxDdPct = dd;
                }
            }
            return Math.Round(maxDdPct, 2);
        }
    }
}
