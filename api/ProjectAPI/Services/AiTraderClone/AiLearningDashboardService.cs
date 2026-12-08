using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Threading.Tasks;
using Project;
using Project.AiTraderClone;
using ProjectAPI.Services.Mentor;

namespace ProjectAPI.Services.AiTraderClone
{
    /// <summary>
    /// Module 8: AI Learning Dashboard.
    /// Surfaces AI learning progress, personal trading strengths, common mistakes,
    /// best & weak setups, market regime / session / timeframe performance,
    /// risk-management score, and historical period comparisons.
    /// </summary>
    public class AiLearningDashboardService
    {
        private static readonly Lazy<AiLearningDashboardService> _instance =
            new Lazy<AiLearningDashboardService>(() => new AiLearningDashboardService());

        public static AiLearningDashboardService Instance => _instance.Value;

        public async Task<LearningDashboardDto> BuildDashboardForCallerAsync(
            int callerId,
            bool isSuperAdmin,
            int? tradingAccountId = null)
        {
            ExecutionGuard.AssertExecutionProhibited();

            List<Trade> closedTrades = new List<Trade>();
            List<Strategy> strategies = new List<Strategy>();
            List<Reflection> reflections = new List<Reflection>();
            List<PreMarketPlan> plans = new List<PreMarketPlan>();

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
                        reflections = await db.Reflections.Where(r => accIds.Contains(r.TradingAccountId) && r.Status != 0).Take(100).ToListAsync().ConfigureAwait(false);
                        plans = await db.PreMarketPlans.Where(p => accIds.Contains(p.TradingAccountId) && p.Status != 0).Take(100).ToListAsync().ConfigureAwait(false);
                    }

                    strategies = await db.Strategies
                        .Where(s => s.Status != 0 && (isSuperAdmin || s.CreatedBy == null || s.CreatedBy == callerId))
                        .ToListAsync()
                        .ConfigureAwait(false);
                }
            }
            catch { }

            var memory = AiTradingMemoryStore.Instance.GetSnapshot(callerId);
            return await BuildDashboardAsync(callerId, closedTrades, strategies, reflections, plans, memory).ConfigureAwait(false);
        }

        public async Task<LearningDashboardDto> BuildDashboardAsync(
            int callerId,
            List<Trade> closedTrades,
            List<Strategy> strategies = null,
            List<Reflection> reflections = null,
            List<PreMarketPlan> plans = null,
            AiTradingMemorySnapshotDto memory = null)
        {
            ExecutionGuard.AssertExecutionProhibited();

            closedTrades = (closedTrades ?? new List<Trade>()).Where(TradeReconciliationEngine.IsCompletedTrade).ToList();
            memory = memory ?? new AiTradingMemorySnapshotDto { CallerId = callerId };

            var brain = PersonalTradingBrainService.Instance.BuildProfile(callerId, closedTrades, strategies, reflections, plans, memory);
            var setupIntel = HistoricalSetupIntelligenceService.Instance.BuildReport(closedTrades);
            var mentorReport = await AiTradeMentorService.Instance
                .GeneratePeriodReportAsync(closedTrades, DateTime.UtcNow.AddDays(-30), DateTime.UtcNow)
                .ConfigureAwait(false);

            var dash = new LearningDashboardDto
            {
                PersonalBrain = brain,
                RiskManagementScore = brain.RiskBehavior.RiskDisciplineScore,
                DisciplineScore = mentorReport.DisciplineScore,
                ConsistencyScore = mentorReport.ConsistencyScore,
                MemoryEntriesCount = memory.FeedbackAndMistakes.Count,
                RecordedAnalysesCount = memory.RecentSetupAnalyses.Count,
                TradingStrengths = brain.LearnedStrengths.Concat(mentorReport.Strengths).Distinct().Take(6).ToList(),
                CommonMistakes = brain.RecurringMistakes.Select(m => $"{m.Tag.Replace("_", " ")} ({m.Occurrences}x, ${m.TotalPnlImpact:0.##}) — {m.RemediationAdvice}").Take(6).ToList(),
                BestPerformingSetups = setupIntel.PersonalJournalSetups.Where(s => s.NetProfit > 0m).OrderByDescending(s => s.Expectancy).Take(5).ToList(),
                WeakPerformingSetups = setupIntel.PersonalJournalSetups.Where(s => s.NetProfit < 0m).OrderBy(s => s.Expectancy).Take(5).ToList(),
                GeneratedAtUtc = DateTime.UtcNow
            };

            dash.SessionPerformance = brain.SessionStats.Select(s => new SetupBreakdownSliceDto
            {
                SliceName = s.SessionName,
                Trades = s.TradeCount,
                Wins = s.Wins,
                WinRate = s.WinRate,
                NetProfit = s.NetProfit,
                Expectancy = s.TradeCount > 0 ? Math.Round(s.NetProfit / s.TradeCount, 2) : 0m
            }).ToList();

            dash.TimeframePerformance = setupIntel.PersonalJournalSetups
                .SelectMany(s => s.TimeframePerformance)
                .GroupBy(t => t.SliceName, StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                {
                    int tot = g.Sum(x => x.Trades);
                    int wins = g.Sum(x => x.Wins);
                    decimal np = g.Sum(x => x.NetProfit);
                    return new SetupBreakdownSliceDto
                    {
                        SliceName = g.Key,
                        Trades = tot,
                        Wins = wins,
                        WinRate = tot > 0 ? Math.Round((decimal)wins / tot * 100m, 2) : 0m,
                        NetProfit = Math.Round(np, 2),
                        Expectancy = tot > 0 ? Math.Round(np / tot, 2) : 0m
                    };
                }).ToList();

            dash.MarketRegimePerformance = setupIntel.PersonalJournalSetups
                .SelectMany(s => s.MarketRegimePerformance)
                .GroupBy(t => t.SliceName, StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                {
                    int tot = g.Sum(x => x.Trades);
                    int wins = g.Sum(x => x.Wins);
                    decimal np = g.Sum(x => x.NetProfit);
                    return new SetupBreakdownSliceDto
                    {
                        SliceName = g.Key,
                        Trades = tot,
                        Wins = wins,
                        WinRate = tot > 0 ? Math.Round((decimal)wins / tot * 100m, 2) : 0m,
                        NetProfit = Math.Round(np, 2),
                        Expectancy = tot > 0 ? Math.Round(np / tot, 2) : 0m
                    };
                }).ToList();

            // Historical comparison: Recent 50% (or last 30 days) vs Prior 50% (or previous 30 days)
            DateTime cutoff = DateTime.UtcNow.AddDays(-30);
            var currentSlice = closedTrades.Where(t => (t.CloseTime ?? t.OpenTime) >= cutoff).ToList();
            var priorSlice = closedTrades.Where(t => (t.CloseTime ?? t.OpenTime) < cutoff && (t.CloseTime ?? t.OpenTime) >= cutoff.AddDays(-30)).ToList();

            if (priorSlice.Count == 0 && closedTrades.Count >= 4)
            {
                int half = closedTrades.Count / 2;
                currentSlice = closedTrades.Take(half).ToList();
                priorSlice = closedTrades.Skip(half).ToList();
            }

            var curM = RiskEngine.CalculateAggregateMetrics(currentSlice);
            var priM = RiskEngine.CalculateAggregateMetrics(priorSlice);
            dash.HistoricalComparison = new PeriodComparisonDeltaDto
            {
                CurrentLabel = "Recent Window",
                PriorLabel = "Prior Baseline",
                CurrentTrades = curM.TotalTrades,
                PriorTrades = priM.TotalTrades,
                CurrentWinRate = curM.WinRate,
                PriorWinRate = priM.WinRate,
                CurrentNetProfit = curM.NetProfit,
                PriorNetProfit = priM.NetProfit,
                ProfitDelta = Math.Round(curM.NetProfit - priM.NetProfit, 2),
                WinRateDelta = Math.Round(curM.WinRate - priM.WinRate, 2)
            };

            return dash;
        }
    }
}
