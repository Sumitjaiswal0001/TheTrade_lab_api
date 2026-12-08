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
    /// Module 7: Strategy Discovery Engine.
    /// Discovers recurring profitable setups, underperforming patterns, useful market condition
    /// combinations, and proposes non-destructive improvements to user strategies.
    /// Strictly read-only: NEVER mutates user strategies automatically.
    /// </summary>
    public class StrategyDiscoveryService
    {
        private static readonly Lazy<StrategyDiscoveryService> _instance =
            new Lazy<StrategyDiscoveryService>(() => new StrategyDiscoveryService());

        public static StrategyDiscoveryService Instance => _instance.Value;

        public async Task<StrategyDiscoveryReportDto> DiscoverForCallerAsync(
            int callerId,
            bool isSuperAdmin,
            int? tradingAccountId = null)
        {
            ExecutionGuard.AssertExecutionProhibited();

            List<Trade> closedTrades = new List<Trade>();
            List<Strategy> strategies = new List<Strategy>();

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
                    strategies = await db.Strategies
                        .Where(s => s.Status != 0 && (isSuperAdmin || s.CreatedBy == null || s.CreatedBy == callerId))
                        .ToListAsync()
                        .ConfigureAwait(false);
                }
            }
            catch { }

            return DiscoverPatterns(closedTrades, strategies);
        }

        public StrategyDiscoveryReportDto DiscoverPatterns(
            IEnumerable<Trade> closedTrades,
            IEnumerable<Strategy> strategies = null)
        {
            ExecutionGuard.AssertExecutionProhibited();

            var trades = (closedTrades ?? Enumerable.Empty<Trade>())
                .Where(t => t != null && t.Status != 0 && TradeReconciliationEngine.IsCompletedTrade(t))
                .ToList();
            var strategyList = (strategies ?? Enumerable.Empty<Strategy>()).Where(s => s != null && s.Status != 0).ToList();

            var report = new StrategyDiscoveryReportDto
            {
                AutoStrategyModificationAllowed = false,
                GeneratedAtUtc = DateTime.UtcNow
            };

            if (trades.Count == 0)
            {
                return report;
            }

            // Group by Symbol + Session + Direction + Setup
            var combos = trades
                .GroupBy(t => new
                {
                    Symbol = (t.Symbol ?? "UNKNOWN").Trim().ToUpperInvariant(),
                    Session = PersonalTradingBrainService.ClassifySession(t),
                    Direction = t.TradeType == 2 ? "SELL" : "BUY",
                    Setup = !string.IsNullOrWhiteSpace(t.SetupStrategy) ? t.SetupStrategy.Trim() : "Discretionary"
                })
                .Where(g => g.Count() >= 2)
                .Select(g =>
                {
                    var list = g.ToList();
                    var m = RiskEngine.CalculateAggregateMetrics(list);
                    decimal exp = Math.Round(m.NetProfit / list.Count, 2);
                    return new DiscoveredConditionComboDto
                    {
                        DataSourceLabel = "PERSONAL_JOURNAL",
                        Symbol = g.Key.Symbol,
                        SessionName = g.Key.Session,
                        Direction = g.Key.Direction,
                        SetupName = g.Key.Setup,
                        SampleTrades = list.Count,
                        WinRate = m.WinRate,
                        Expectancy = exp,
                        NetProfit = m.NetProfit,
                        Classification = (exp > 0m && m.WinRate >= 50m) ? "HIGH_EDGE" : (exp < 0m ? "WEAK_LEAK" : "NEUTRAL")
                    };
                })
                .ToList();

            report.RecurringProfitableSetups = combos
                .Where(c => c.Classification == "HIGH_EDGE")
                .OrderByDescending(c => c.Expectancy)
                .ThenByDescending(c => c.SampleTrades)
                .Take(8)
                .ToList();

            report.PoorPerformingSetups = combos
                .Where(c => c.Classification == "WEAK_LEAK")
                .OrderBy(c => c.Expectancy)
                .ThenByDescending(c => c.SampleTrades)
                .Take(8)
                .ToList();

            // Generate non-destructive improvement suggestions for defined strategies
            foreach (var strat in strategyList)
            {
                var stratTrades = trades.Where(t =>
                    t.StrategyId == strat.StrategyId ||
                    (!string.IsNullOrWhiteSpace(t.SetupStrategy) && string.Equals(t.SetupStrategy.Trim(), strat.Name, StringComparison.OrdinalIgnoreCase))).ToList();

                if (stratTrades.Count < 2) continue;

                var bestSession = stratTrades
                    .GroupBy(PersonalTradingBrainService.ClassifySession)
                    .Select(g => new { Session = g.Key, Net = g.Sum(x => x.NetProfit), Count = g.Count() })
                    .OrderByDescending(x => x.Net)
                    .FirstOrDefault();

                var worstSession = stratTrades
                    .GroupBy(PersonalTradingBrainService.ClassifySession)
                    .Select(g => new { Session = g.Key, Net = g.Sum(x => x.NetProfit), Count = g.Count() })
                    .OrderBy(x => x.Net)
                    .FirstOrDefault();

                if (worstSession != null && worstSession.Net < 0m && worstSession.Count >= 2 && bestSession != null && bestSession.Net > 0m)
                {
                    report.ImprovementSuggestions.Add(new StrategyImprovementSuggestionDto
                    {
                        StrategyId = strat.StrategyId,
                        StrategyName = strat.Name,
                        SuggestionCategory = "TIMING",
                        CurrentObservation = $"{worstSession.Session} session loses ${Math.Abs(worstSession.Net):0.##} across {worstSession.Count} trades, while {bestSession.Session} earns +${bestSession.Net:0.##}.",
                        ProposedImprovement = $"Restrict '{strat.Name}' entries to {bestSession.Session} session and disable {worstSession.Session} window.",
                        ExpectedImpact = $"Eliminates ~${Math.Abs(worstSession.Net):0.##} historical session drag.",
                        SupportingSampleSize = stratTrades.Count,
                        RequiresExplicitUserApproval = true
                    });
                }

                int noSlCount = stratTrades.Count(t => !t.StopLoss.HasValue || t.StopLoss.Value <= 0m);
                if (noSlCount > 0)
                {
                    report.ImprovementSuggestions.Add(new StrategyImprovementSuggestionDto
                    {
                        StrategyId = strat.StrategyId,
                        StrategyName = strat.Name,
                        SuggestionCategory = "RISK",
                        CurrentObservation = $"{noSlCount} of {stratTrades.Count} trades under '{strat.Name}' lacked a defined Stop Loss.",
                        ProposedImprovement = "Mandate structural Swing/OB Stop Loss validation prior to signal confirmation.",
                        ExpectedImpact = "Caps left-tail drawdown and stabilizes realized R:R.",
                        SupportingSampleSize = stratTrades.Count,
                        RequiresExplicitUserApproval = true
                    });
                }
            }

            if (report.ImprovementSuggestions.Count == 0 && report.PoorPerformingSetups.Count > 0)
            {
                var worst = report.PoorPerformingSetups[0];
                report.ImprovementSuggestions.Add(new StrategyImprovementSuggestionDto
                {
                    StrategyName = worst.SetupName,
                    SuggestionCategory = "FILTER",
                    CurrentObservation = $"{worst.Symbol} {worst.Direction} during {worst.SessionName} has negative expectancy (${worst.Expectancy:0.##}/trade over {worst.SampleTrades} trades).",
                    ProposedImprovement = $"Require higher-timeframe structure confirmation or suspend {worst.Direction} entries on {worst.Symbol} during {worst.SessionName}.",
                    ExpectedImpact = $"Protects ${Math.Abs(worst.NetProfit):0.##} in avoidable drawdown.",
                    SupportingSampleSize = worst.SampleTrades,
                    RequiresExplicitUserApproval = true
                });
            }

            return report;
        }
    }
}
