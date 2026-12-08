using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data.Entity;
using System.Data.SqlClient;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Project;
using Project.AiTraderClone;
using ProjectAPI.Models.Backtesting;

namespace ProjectAPI.Services.AiTraderClone
{
    /// <summary>
    /// Module 11: Historical Setup Intelligence Engine.
    /// Calculates frequency, win rate, avg planned vs realized R:R, expectancy, max drawdown,
    /// losing streaks, session/timeframe/regime performance, and similarity to previous setups.
    /// Strictly separates PERSONAL_JOURNAL records from BACKTEST_SIMULATION records.
    /// </summary>
    public class HistoricalSetupIntelligenceService
    {
        private static readonly Lazy<HistoricalSetupIntelligenceService> _instance =
            new Lazy<HistoricalSetupIntelligenceService>(() => new HistoricalSetupIntelligenceService());

        public static HistoricalSetupIntelligenceService Instance => _instance.Value;

        public async Task<HistoricalSetupIntelligenceReportDto> GenerateReportForCallerAsync(
            int callerId,
            bool isSuperAdmin,
            int? tradingAccountId = null,
            string targetSymbol = null,
            string targetSetup = null)
        {
            ExecutionGuard.AssertExecutionProhibited();

            List<Trade> closedTrades = new List<Trade>();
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
                            .Take(1000)
                            .ToListAsync()
                            .ConfigureAwait(false);
                        closedTrades = raw.Where(TradeReconciliationEngine.IsCompletedTrade).ToList();
                    }
                }
            }
            catch { }

            var backtestRuns = LoadBacktestRunsSafe(callerId, isSuperAdmin);
            return BuildReport(closedTrades, backtestRuns, targetSymbol, targetSetup);
        }

        public HistoricalSetupIntelligenceReportDto BuildReport(
            IEnumerable<Trade> personalClosedTrades,
            IEnumerable<LiquidityBacktestResult> backtestRuns = null,
            string targetSymbol = null,
            string targetSetup = null,
            string targetSession = null)
        {
            var journalList = (personalClosedTrades ?? Enumerable.Empty<Trade>())
                .Where(t => t != null && t.Status != 0 && TradeReconciliationEngine.IsCompletedTrade(t))
                .ToList();

            var backtestList = (backtestRuns ?? Enumerable.Empty<LiquidityBacktestResult>())
                .Where(b => b != null && ((b.Summary != null && b.Summary.TotalTrades > 0) || (b.Trades != null && b.Trades.Count > 0)))
                .ToList();

            var report = new HistoricalSetupIntelligenceReportDto
            {
                GeneratedAtUtc = DateTime.UtcNow
            };

            // 1. Personal Journal Setups (PERSONAL_JOURNAL ONLY)
            report.PersonalJournalSetups = journalList
                .GroupBy(t => !string.IsNullOrWhiteSpace(t.SetupStrategy) ? t.SetupStrategy.Trim() : "Discretionary / Untagged", StringComparer.OrdinalIgnoreCase)
                .Select(g => BuildJournalSetupStat(g.Key, g.ToList(), targetSymbol, targetSetup, targetSession))
                .OrderByDescending(s => s.SimilarityPercent)
                .ThenByDescending(s => s.SetupFrequency)
                .ToList();

            // 2. Backtest / Market History Simulations (BACKTEST_SIMULATION ONLY — never mixed with Journal)
            report.BacktestSetups = backtestList
                .GroupBy(b => $"{b.StrategyName ?? "Liquidity Strategy"} ({b.Symbol})", StringComparer.OrdinalIgnoreCase)
                .Select(g => BuildBacktestSetupStat(g.Key, g.ToList(), targetSymbol, targetSetup))
                .OrderByDescending(s => s.SimilarityPercent)
                .ThenByDescending(s => s.SetupFrequency)
                .ToList();

            return report;
        }

        public HistoricalSetupStatDto FindMostRelevantPersonalSetupStat(
            IEnumerable<Trade> personalClosedTrades,
            string symbol,
            string setupName,
            string sessionName = null)
        {
            var report = BuildReport(personalClosedTrades, null, symbol, setupName, sessionName);
            if (!string.IsNullOrWhiteSpace(setupName))
            {
                var exact = report.PersonalJournalSetups.FirstOrDefault(s =>
                    string.Equals(s.SetupName, setupName.Trim(), StringComparison.OrdinalIgnoreCase));
                if (exact != null) return exact;
            }

            var top = report.PersonalJournalSetups.FirstOrDefault();
            if (top != null) return top;

            return new HistoricalSetupStatDto
            {
                DataSourceLabel = "PERSONAL_JOURNAL",
                SetupName = string.IsNullOrWhiteSpace(setupName) ? "Discretionary / General" : setupName,
                HasSufficientData = false
            };
        }

        /// <summary>
        /// Phase 9: Historical Setup Similarity Engine.
        /// Compares structural conditions, liquidity context, HTF bias, entry confirmation,
        /// market regime, and session against historical journal trades & analyzed setup logs.
        /// Explicitly enforces sample-size thresholds and never claims significance on small samples.
        /// </summary>
        public SimilarHistoricalSetupsReportDto FindSimilarHistoricalSetups(
            SetupSimilarityQueryDto query,
            IEnumerable<Trade> personalClosedTrades,
            IEnumerable<AiStructuredSetupAnalysisDto> storedAnalyses = null)
        {
            query = query ?? new SetupSimilarityQueryDto();
            var trades = (personalClosedTrades ?? Enumerable.Empty<Trade>())
                .Where(t => t != null && t.Status != 0 && TradeReconciliationEngine.IsCompletedTrade(t))
                .ToList();
            var analysisPool = (storedAnalyses ?? Enumerable.Empty<AiStructuredSetupAnalysisDto>()).ToList();

            string qSymbol = (query.Symbol ?? "").Trim().ToUpperInvariant();
            string qDir = (query.Direction ?? "").Trim().ToUpperInvariant();
            if (qDir == "LONG") qDir = "BUY";
            if (qDir == "SHORT") qDir = "SELL";
            string qSetup = (query.SetupName ?? "").Trim();
            string qSession = (query.SessionName ?? "").Trim();
            string qHtf = (query.HtfBias ?? "").Trim().ToUpperInvariant();
            string qRegime = (query.MarketRegime ?? "").Trim().ToUpperInvariant();
            string qLiq = (query.LiquidityContext ?? "").Trim();
            string qEntryConf = (query.EntryConfirmation ?? "").Trim();

            var cases = new List<(SimilarSetupCaseDto Case, decimal Net, decimal? R, DateTime Time)>();

            foreach (var t in trades)
            {
                var matched = new List<string>();
                var differing = new List<string>();
                int score = 0;

                string tSym = (t.Symbol ?? "").Trim().ToUpperInvariant();
                if (!string.IsNullOrEmpty(qSymbol) && string.Equals(tSym, qSymbol, StringComparison.OrdinalIgnoreCase))
                {
                    score += 20;
                    matched.Add($"Symbol={tSym}");
                }
                else if (!string.IsNullOrEmpty(qSymbol))
                {
                    differing.Add($"Symbol({tSym}!={qSymbol})");
                }

                string tDir = t.TradeType == 2 ? "SELL" : "BUY";
                if (!string.IsNullOrEmpty(qDir) && qDir != "WAIT")
                {
                    if (tDir == qDir) { score += 18; matched.Add($"Direction={tDir}"); }
                    else differing.Add($"Direction({tDir}!={qDir})");
                }

                string tSetup = !string.IsNullOrWhiteSpace(t.SetupStrategy) ? t.SetupStrategy.Trim() : "Discretionary";
                if (!string.IsNullOrEmpty(qSetup))
                {
                    if (string.Equals(tSetup, qSetup, StringComparison.OrdinalIgnoreCase))
                    {
                        score += 22;
                        matched.Add($"Setup={tSetup}");
                    }
                    else if (tSetup.IndexOf(qSetup, StringComparison.OrdinalIgnoreCase) >= 0 ||
                             qSetup.IndexOf(tSetup, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        score += 12;
                        matched.Add($"Setup~{tSetup}");
                    }
                    else
                    {
                        differing.Add($"Setup({tSetup})");
                    }
                }

                string tSess = PersonalTradingBrainService.ClassifySession(t);
                if (!string.IsNullOrEmpty(qSession))
                {
                    if (string.Equals(tSess, qSession, StringComparison.OrdinalIgnoreCase))
                    {
                        score += 15;
                        matched.Add($"Session={tSess}");
                    }
                    else differing.Add($"Session({tSess})");
                }

                // Match associated recorded chart/SMC analysis if present near trade open time
                var pairedAnalysis = analysisPool.FirstOrDefault(a =>
                    string.Equals(a.Instrument, tSym, StringComparison.OrdinalIgnoreCase) &&
                    Math.Abs((a.GeneratedAtUtc - t.OpenTime).TotalHours) <= 24);

                if (pairedAnalysis != null)
                {
                    if (!string.IsNullOrEmpty(qHtf) && string.Equals(pairedAnalysis.HigherTimeframeBias, qHtf, StringComparison.OrdinalIgnoreCase))
                    {
                        score += 10;
                        matched.Add($"HTF={qHtf}");
                    }
                    if (!string.IsNullOrEmpty(qRegime) && pairedAnalysis.MarketIntelligence != null &&
                        string.Equals(pairedAnalysis.MarketIntelligence.MarketRegime, qRegime, StringComparison.OrdinalIgnoreCase))
                    {
                        score += 8;
                        matched.Add($"Regime={qRegime}");
                    }
                    if (!string.IsNullOrEmpty(qLiq) && !string.IsNullOrEmpty(pairedAnalysis.LiquidityConditions) &&
                        (pairedAnalysis.LiquidityConditions.IndexOf("Sweep", StringComparison.OrdinalIgnoreCase) >= 0 && qLiq.IndexOf("Sweep", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        score += 7;
                        matched.Add("LiquiditySweepContext");
                    }
                }
                else if (!string.IsNullOrEmpty(qEntryConf) && !string.IsNullOrWhiteSpace(t.Confluences) &&
                         t.Confluences.IndexOf(qEntryConf, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    score += 10;
                    matched.Add($"Confirmation={qEntryConf}");
                }

                // Require meaningful multi-dimension match (>= 45 similarity)
                if (score >= 45)
                {
                    decimal? realizedR = t.RMultiple ?? ComputeRealizedRRFromPrices(t);
                    cases.Add((new SimilarSetupCaseDto
                    {
                        CaseSource = "PERSONAL_JOURNAL",
                        TradeId = t.TradeId,
                        Symbol = tSym,
                        Direction = tDir,
                        SetupName = tSetup,
                        SessionName = tSess,
                        TimestampUtc = t.CloseTime ?? t.OpenTime,
                        NetProfit = Math.Round(t.NetProfit, 2),
                        RealizedRMultiple = realizedR,
                        SimilarityScore = Math.Min(100, score),
                        MatchedConditions = matched,
                        DifferingConditions = differing
                    }, t.NetProfit, realizedR, t.CloseTime ?? t.OpenTime));
                }
            }

            var orderedCases = cases.OrderByDescending(c => c.Case.SimilarityScore).ThenByDescending(c => c.Time).ToList();
            int n = orderedCases.Count;
            int wins = orderedCases.Count(c => c.Net > 0m);
            int losses = orderedCases.Count(c => c.Net < 0m);
            decimal wr = n > 0 ? Math.Round((decimal)wins / n * 100m, 2) : 0m;
            var rVals = orderedCases.Where(c => c.R.HasValue).Select(c => c.R.Value).ToList();
            decimal avgR = rVals.Count > 0 ? Math.Round(rVals.Average(), 2) : 0m;
            decimal exp = n > 0 ? Math.Round(orderedCases.Sum(c => c.Net) / n, 2) : 0m;

            int worstStreak = 0, curStreak = 0;
            foreach (var c in orderedCases.OrderBy(c => c.Time))
            {
                if (c.Net < 0m) { curStreak++; if (curStreak > worstStreak) worstStreak = curStreak; }
                else if (c.Net > 0m) curStreak = 0;
            }

            string sufficiency;
            bool significant;
            string limitation;
            if (n == 0)
            {
                sufficiency = "INSUFFICIENT_SAMPLE";
                significant = false;
                limitation = "Zero matching historical setups found (n=0). Do not rely on historical statistics for this configuration.";
            }
            else if (n < 5)
            {
                sufficiency = "INSUFFICIENT_SAMPLE";
                significant = false;
                limitation = $"Only {n} similar case(s) found (< 5 minimum). Sample is NOT statistically significant and must be treated as anecdotal only.";
            }
            else if (n < 15)
            {
                sufficiency = "SMALL_SAMPLE";
                significant = false;
                limitation = $"Small historical sample (n={n} < 15). Indicative context only — insufficient sample size for statistical significance.";
            }
            else
            {
                sufficiency = "STATISTICALLY_INFORMATIVE";
                significant = true;
                limitation = $"Historical sample n={n} closed cases provides reliable statistical context across {orderedCases.Select(c => c.Case.SessionName).Distinct().Count()} session(s).";
            }

            return new SimilarHistoricalSetupsReportDto
            {
                DataSourceLabel = "PERSONAL_JOURNAL",
                SimilarCasesCount = n,
                WinsCount = wins,
                LossesCount = losses,
                HistoricalWinRate = wr,
                AverageRealizedR = avgR,
                Expectancy = exp,
                WorstLosingStreak = worstStreak,
                SampleSufficiencyLabel = sufficiency,
                IsStatisticallySignificant = significant,
                ConfidenceLimitations = limitation,
                SimilarCases = orderedCases.Take(10).Select(c => c.Case).ToList(),
                ComputedAtUtc = DateTime.UtcNow
            };
        }

        private static HistoricalSetupStatDto BuildJournalSetupStat(
            string setupName,
            List<Trade> trades,
            string targetSymbol,
            string targetSetup,
            string targetSession)
        {
            var m = RiskEngine.CalculateAggregateMetrics(trades);
            decimal expectancy = trades.Count > 0 ? Math.Round(m.NetProfit / trades.Count, 2) : 0m;

            var plannedRRs = new List<decimal>();
            var realizedRRs = new List<decimal>();

            foreach (var t in trades)
            {
                decimal? planned = ComputePlannedRR(t);
                if (planned.HasValue) plannedRRs.Add(planned.Value);

                decimal? realized = t.RMultiple ?? ComputeRealizedRRFromPrices(t);
                if (realized.HasValue) realizedRRs.Add(realized.Value);
            }

            decimal avgPlanned = plannedRRs.Count > 0 ? Math.Round(plannedRRs.Average(), 2) : 0m;
            decimal avgRealized = realizedRRs.Count > 0 ? Math.Round(realizedRRs.Average(), 2) : 0m;

            int maxStreak = 0, curStreak = 0;
            foreach (var t in trades.OrderBy(t => t.CloseTime ?? t.OpenTime))
            {
                if (t.NetProfit < 0m)
                {
                    curStreak++;
                    if (curStreak > maxStreak) maxStreak = curStreak;
                }
                else if (t.NetProfit > 0m)
                {
                    curStreak = 0;
                }
            }

            var sessionSlices = BuildJournalSlices(trades, PersonalTradingBrainService.ClassifySession);
            var timeframeSlices = BuildJournalSlices(trades, t => InferHoldingRegimeOrTimeframe(t));
            var regimeSlices = BuildJournalSlices(trades, t =>
                t.TradeType == 1 ? "Bullish Direction Trades" : (t.TradeType == 2 ? "Bearish Direction Trades" : "Other"));

            int similarity = ComputeSimilarityScore(trades, setupName, targetSymbol, targetSetup, targetSession);

            return new HistoricalSetupStatDto
            {
                DataSourceLabel = "PERSONAL_JOURNAL",
                SetupName = setupName,
                SetupFrequency = trades.Count,
                WinRate = m.WinRate,
                AveragePlannedRR = avgPlanned,
                AverageRealizedRR = avgRealized,
                PlannedVsRealizedDeltaRR = Math.Round(avgRealized - avgPlanned, 2),
                Expectancy = expectancy,
                NetProfit = m.NetProfit,
                ProfitFactor = m.ProfitFactor,
                MaxDrawdownPercent = PersonalTradingBrainService.ComputeMaxDrawdownPercent(trades, 10000m),
                MaxLosingStreak = maxStreak,
                CurrentLosingStreak = curStreak,
                SimilarityPercent = similarity,
                BestSession = sessionSlices.OrderByDescending(s => s.NetProfit).FirstOrDefault()?.SliceName ?? "N/A",
                BestTimeframe = timeframeSlices.OrderByDescending(s => s.NetProfit).FirstOrDefault()?.SliceName ?? "Intraday",
                BestRegime = regimeSlices.OrderByDescending(s => s.NetProfit).FirstOrDefault()?.SliceName ?? "N/A",
                SessionPerformance = sessionSlices,
                TimeframePerformance = timeframeSlices,
                MarketRegimePerformance = regimeSlices,
                HasSufficientData = trades.Count >= 3
            };
        }

        private static HistoricalSetupStatDto BuildBacktestSetupStat(
            string key,
            List<LiquidityBacktestResult> runs,
            string targetSymbol,
            string targetSetup)
        {
            var allTrades = runs.SelectMany(r => r.Trades ?? new List<BacktestTradeRecord>()).ToList();
            int totalTrades = allTrades.Count > 0 ? allTrades.Count : runs.Sum(r => r.Summary?.TotalTrades ?? 0);
            int wins = allTrades.Count > 0 ? allTrades.Count(t => t.NetProfit > 0m) : runs.Sum(r => r.Summary?.WinningTrades ?? 0);
            decimal net = allTrades.Count > 0 ? allTrades.Sum(t => t.NetProfit) : runs.Sum(r => r.Summary?.NetProfit ?? 0m);
            decimal winRate = totalTrades > 0 ? Math.Round((decimal)wins / totalTrades * 100m, 2) : 0m;
            decimal avgRealizedR = allTrades.Count > 0
                ? Math.Round(allTrades.Average(t => t.RMultiple), 2)
                : (runs.Count > 0 ? Math.Round(runs.Average(r => r.Summary?.AverageRMultiple ?? 0m), 2) : 0m);
            decimal grossWin = allTrades.Where(t => t.NetProfit > 0m).Sum(t => t.NetProfit);
            decimal grossLoss = Math.Abs(allTrades.Where(t => t.NetProfit < 0m).Sum(t => t.NetProfit));
            decimal pf = grossLoss > 0m
                ? Math.Round(grossWin / grossLoss, 2)
                : (runs.Count > 0 ? Math.Round(runs.Average(r => r.Summary?.ProfitFactor ?? 0m), 2) : 0m);

            int maxStreak = 0, curStreak = 0;
            foreach (var t in allTrades.OrderBy(t => t.ExitTime))
            {
                if (t.NetProfit < 0m) { curStreak++; if (curStreak > maxStreak) maxStreak = curStreak; }
                else if (t.NetProfit > 0m) curStreak = 0;
            }

            var tfSlices = runs.GroupBy(r => (r.Timeframe ?? "M15").ToUpperInvariant())
                .Select(g =>
                {
                    int t = g.Sum(x => x.Summary?.TotalTrades ?? x.Trades?.Count ?? 0);
                    int w = g.Sum(x => x.Summary?.WinningTrades ?? x.Trades?.Count(tr => tr.NetProfit > 0m) ?? 0);
                    decimal np = g.Sum(x => x.Summary?.NetProfit ?? x.Trades?.Sum(tr => tr.NetProfit) ?? 0m);
                    return new SetupBreakdownSliceDto
                    {
                        SliceName = g.Key,
                        Trades = t,
                        Wins = w,
                        WinRate = t > 0 ? Math.Round((decimal)w / t * 100m, 2) : 0m,
                        NetProfit = Math.Round(np, 2),
                        Expectancy = t > 0 ? Math.Round(np / t, 2) : 0m
                    };
                }).ToList();

            int sim = 40;
            if (!string.IsNullOrWhiteSpace(targetSymbol) && key.IndexOf(targetSymbol, StringComparison.OrdinalIgnoreCase) >= 0) sim += 30;
            if (!string.IsNullOrWhiteSpace(targetSetup) && key.IndexOf(targetSetup, StringComparison.OrdinalIgnoreCase) >= 0) sim += 30;

            return new HistoricalSetupStatDto
            {
                DataSourceLabel = "BACKTEST_SIMULATION",
                SetupName = key,
                SetupFrequency = totalTrades,
                WinRate = winRate,
                AveragePlannedRR = runs.Count > 0 ? Math.Round(runs.Average(r => (r.Summary?.Expectancy ?? 0m) > 0m ? 2.0m : 1.5m), 2) : 0m,
                AverageRealizedRR = avgRealizedR,
                PlannedVsRealizedDeltaRR = 0m,
                Expectancy = totalTrades > 0 ? Math.Round(net / totalTrades, 2) : 0m,
                NetProfit = Math.Round(net, 2),
                ProfitFactor = pf,
                MaxDrawdownPercent = runs.Count > 0 ? Math.Round(runs.Max(r => r.Summary?.MaxDrawdownPercent ?? 0m), 2) : 0m,
                MaxLosingStreak = maxStreak,
                CurrentLosingStreak = curStreak,
                SimilarityPercent = Math.Min(100, sim),
                BestSession = "Simulated Historical Bars",
                BestTimeframe = tfSlices.OrderByDescending(s => s.NetProfit).FirstOrDefault()?.SliceName ?? "M15",
                BestRegime = "SMC Simulated",
                TimeframePerformance = tfSlices,
                HasSufficientData = totalTrades >= 5
            };
        }

        private static List<SetupBreakdownSliceDto> BuildJournalSlices(List<Trade> trades, Func<Trade, string> keySelector)
        {
            return trades
                .GroupBy(keySelector, StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                {
                    var list = g.ToList();
                    var m = RiskEngine.CalculateAggregateMetrics(list);
                    return new SetupBreakdownSliceDto
                    {
                        SliceName = g.Key,
                        Trades = list.Count,
                        Wins = m.WinningTrades,
                        WinRate = m.WinRate,
                        NetProfit = m.NetProfit,
                        Expectancy = list.Count > 0 ? Math.Round(m.NetProfit / list.Count, 2) : 0m
                    };
                })
                .OrderByDescending(s => s.Trades)
                .ToList();
        }

        private static int ComputeSimilarityScore(List<Trade> trades, string setupName, string targetSymbol, string targetSetup, string targetSession)
        {
            int score = 20;
            if (!string.IsNullOrWhiteSpace(targetSetup))
            {
                if (string.Equals(setupName, targetSetup.Trim(), StringComparison.OrdinalIgnoreCase)) score += 45;
                else if (setupName.IndexOf(targetSetup.Trim(), StringComparison.OrdinalIgnoreCase) >= 0 ||
                         targetSetup.IndexOf(setupName, StringComparison.OrdinalIgnoreCase) >= 0) score += 25;
            }

            if (!string.IsNullOrWhiteSpace(targetSymbol))
            {
                decimal symRatio = (decimal)trades.Count(t => string.Equals(t.Symbol?.Trim(), targetSymbol.Trim(), StringComparison.OrdinalIgnoreCase)) / Math.Max(1, trades.Count);
                score += (int)Math.Round(symRatio * 20m);
            }

            if (!string.IsNullOrWhiteSpace(targetSession))
            {
                decimal sesRatio = (decimal)trades.Count(t => string.Equals(PersonalTradingBrainService.ClassifySession(t), targetSession.Trim(), StringComparison.OrdinalIgnoreCase)) / Math.Max(1, trades.Count);
                score += (int)Math.Round(sesRatio * 15m);
            }

            return Math.Max(0, Math.Min(100, score));
        }

        private static decimal? ComputePlannedRR(Trade t)
        {
            if (!t.StopLoss.HasValue || !t.TakeProfit.HasValue || t.OpenPrice <= 0m) return null;
            decimal slDist = Math.Abs(t.OpenPrice - t.StopLoss.Value);
            decimal tpDist = Math.Abs(t.TakeProfit.Value - t.OpenPrice);
            if (slDist <= 0m || tpDist <= 0m) return null;
            return Math.Round(tpDist / slDist, 2);
        }

        private static decimal? ComputeRealizedRRFromPrices(Trade t)
        {
            if (!t.StopLoss.HasValue || !t.ClosePrice.HasValue || t.OpenPrice <= 0m) return null;
            decimal riskDist = Math.Abs(t.OpenPrice - t.StopLoss.Value);
            if (riskDist <= 0m) return null;
            decimal move = t.TradeType == 2 ? (t.OpenPrice - t.ClosePrice.Value) : (t.ClosePrice.Value - t.OpenPrice);
            return Math.Round(move / riskDist, 2);
        }

        private static string InferHoldingRegimeOrTimeframe(Trade t)
        {
            if (!t.CloseTime.HasValue) return "Open / Active";
            double mins = Math.Max(0, (t.CloseTime.Value - t.OpenTime).TotalMinutes);
            if (mins <= 30) return "Scalp (<=30m / M1-M5)";
            if (mins <= 240) return "Intraday (M15-H1)";
            if (mins <= 1440) return "Session Swing (H1-H4)";
            return "Multi-Day Swing (D1+)";
        }

        public static List<LiquidityBacktestResult> LoadBacktestRunsSafe(int callerId, bool isSuperAdmin)
        {
            var list = new List<LiquidityBacktestResult>();
            try
            {
                string connStr = ConfigurationManager.ConnectionStrings["MyTradeLabConnection"]?.ConnectionString
                    ?? @"data source=.\SQLEXPRESS01;initial catalog=MyTradeLab;integrated security=True;trustservercertificate=True;";
                using (var conn = new SqlConnection(connStr))
                {
                    conn.Open();
                    string sql = @"
                        SELECT TOP 20 BacktestRunId, StrategyId, StrategyName, Symbol, Timeframe,
                               StartDateUtc, EndDateUtc, InitialCapital, EndingCapital, NetProfit, NetProfitPercent,
                               TotalTrades, WinningTrades, LosingTrades, WinRate, ProfitFactor, MaxDrawdownPercent,
                               Expectancy, AverageRMultiple, TradesJson
                        FROM dbo.BacktestRun
                        WHERE StaffLoginId = @CallerId OR @IsSuperAdmin = 1
                        ORDER BY CreatedAtUtc DESC";
                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@CallerId", callerId);
                        cmd.Parameters.AddWithValue("@IsSuperAdmin", isSuperAdmin ? 1 : 0);
                        using (var r = cmd.ExecuteReader())
                        {
                            while (r.Read())
                            {
                                var item = new LiquidityBacktestResult
                                {
                                    RunId = r["BacktestRunId"]?.ToString(),
                                    StrategyId = Convert.ToInt32(r["StrategyId"]),
                                    StrategyName = r["StrategyName"]?.ToString(),
                                    Symbol = r["Symbol"]?.ToString(),
                                    Timeframe = r["Timeframe"]?.ToString(),
                                    Summary = new LiquidityBacktestSummary
                                    {
                                        InitialCapital = Convert.ToDecimal(r["InitialCapital"]),
                                        FinalBalance = Convert.ToDecimal(r["EndingCapital"]),
                                        NetProfit = Convert.ToDecimal(r["NetProfit"]),
                                        NetProfitPercent = Convert.ToDecimal(r["NetProfitPercent"]),
                                        TotalTrades = Convert.ToInt32(r["TotalTrades"]),
                                        WinningTrades = Convert.ToInt32(r["WinningTrades"]),
                                        LosingTrades = Convert.ToInt32(r["LosingTrades"]),
                                        WinRate = Convert.ToDecimal(r["WinRate"]),
                                        ProfitFactor = Convert.ToDecimal(r["ProfitFactor"]),
                                        MaxDrawdownPercent = Convert.ToDecimal(r["MaxDrawdownPercent"]),
                                        Expectancy = Convert.ToDecimal(r["Expectancy"]),
                                        AverageRMultiple = Convert.ToDecimal(r["AverageRMultiple"])
                                    }
                                };
                                string tradesJson = r["TradesJson"] == DBNull.Value ? null : r["TradesJson"].ToString();
                                if (!string.IsNullOrWhiteSpace(tradesJson))
                                {
                                    try { item.Trades = JsonConvert.DeserializeObject<List<BacktestTradeRecord>>(tradesJson) ?? new List<BacktestTradeRecord>(); } catch { }
                                }
                                list.Add(item);
                            }
                        }
                    }
                }
            }
            catch { }
            return list;
        }
    }
}
