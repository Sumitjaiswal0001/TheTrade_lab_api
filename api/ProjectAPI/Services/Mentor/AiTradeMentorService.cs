using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Project;

namespace ProjectAPI.Services.Mentor
{
    public class MentorAnalysisPeriodRequest
    {
        public DateTime StartDateUtc { get; set; }
        public DateTime EndDateUtc { get; set; }
        public int? TradingAccountId { get; set; }
    }

    public class MentorPeriodReportDto
    {
        [JsonProperty("periodType")]
        public string PeriodType { get; set; } // DAILY, WEEKLY, MONTHLY, CUSTOM

        [JsonProperty("startDateUtc")]
        public DateTime StartDateUtc { get; set; }

        [JsonProperty("endDateUtc")]
        public DateTime EndDateUtc { get; set; }

        // Scores (0 - 100)
        [JsonProperty("disciplineScore")]
        public int DisciplineScore { get; set; }

        [JsonProperty("riskManagementScore")]
        public int RiskManagementScore { get; set; }

        [JsonProperty("strategyExecutionScore")]
        public int StrategyExecutionScore { get; set; }

        [JsonProperty("tradeSelectionScore")]
        public int TradeSelectionScore { get; set; }

        [JsonProperty("consistencyScore")]
        public int ConsistencyScore { get; set; }

        // Deterministic Financial Metrics
        [JsonProperty("totalTrades")]
        public int TotalTrades { get; set; }

        [JsonProperty("winningTrades")]
        public int WinningTrades { get; set; }

        [JsonProperty("losingTrades")]
        public int LosingTrades { get; set; }

        [JsonProperty("winRate")]
        public decimal WinRate { get; set; }

        [JsonProperty("netProfit")]
        public decimal NetProfit { get; set; }

        [JsonProperty("profitFactor")]
        public decimal ProfitFactor { get; set; }

        [JsonProperty("averageRMultiple")]
        public decimal AverageRMultiple { get; set; }

        [JsonProperty("maxDrawdownPercent")]
        public decimal MaxDrawdownPercent { get; set; }

        // Behavioral & Pattern Findings
        [JsonProperty("strengths")]
        public List<string> Strengths { get; set; } = new List<string>();

        [JsonProperty("mistakes")]
        public List<string> Mistakes { get; set; } = new List<string>();

        [JsonProperty("behavioralEvidence")]
        public List<string> BehavioralEvidence { get; set; } = new List<string>();

        [JsonProperty("financialImpactNotes")]
        public List<string> FinancialImpactNotes { get; set; } = new List<string>();

        [JsonProperty("priorityImprovements")]
        public List<string> PriorityImprovements { get; set; } = new List<string>();

        [JsonProperty("nextSessionActionPlan")]
        public List<string> NextSessionActionPlan { get; set; } = new List<string>();
    }

    public class PeriodComparisonResult
    {
        public int CurrentPeriodTradeCount { get; set; }
        public int PriorPeriodTradeCount { get; set; }
        public decimal CurrentNetProfit { get; set; }
        public decimal PriorNetProfit { get; set; }
        public decimal ProfitDelta { get; set; }
        public int TradeVolumeDelta { get; set; }
        public string DisciplineTrend { get; set; }
    }

    public interface IAiTradeMentorService
    {
        Task<MentorPeriodReportDto> GeneratePeriodReportAsync(List<Trade> trades, DateTime startUtc, DateTime endUtc, decimal currentDrawdown = 0m);
        Task<PeriodComparisonResult> ComparePeriodsAsync(List<Trade> currentPeriodTrades, List<Trade> priorPeriodTrades);
    }

    public class AiTradeMentorService : IAiTradeMentorService
    {
        private static readonly Lazy<AiTradeMentorService> _instance =
            new Lazy<AiTradeMentorService>(() => new AiTradeMentorService());

        public static AiTradeMentorService Instance => _instance.Value;

        public Task<MentorPeriodReportDto> GeneratePeriodReportAsync(List<Trade> trades, DateTime startUtc, DateTime endUtc, decimal currentDrawdown = 0m)
        {
            var report = new MentorPeriodReportDto
            {
                StartDateUtc = startUtc,
                EndDateUtc = endUtc,
                PeriodType = (endUtc - startUtc).TotalDays <= 2 ? "DAILY" : ((endUtc - startUtc).TotalDays <= 9 ? "WEEKLY" : "MONTHLY"),
                MaxDrawdownPercent = currentDrawdown
            };

            if (trades == null || trades.Count == 0)
            {
                report.DisciplineScore = 100;
                report.RiskManagementScore = 100;
                report.StrategyExecutionScore = 100;
                report.TradeSelectionScore = 100;
                report.ConsistencyScore = 100;
                report.Strengths.Add("Zero forced trades during quiescent market conditions. Capital preserved.");
                report.NextSessionActionPlan.Add("Review upcoming economic catalysts before placing first order.");
                return Task.FromResult(report);
            }

            // 1. Deterministic Metrics
            int total = trades.Count;
            int wins = trades.Count(t => t.NetProfit > 0);
            int losses = trades.Count(t => t.NetProfit < 0);
            decimal grossWins = trades.Where(t => t.NetProfit > 0).Sum(t => t.NetProfit);
            decimal grossLosses = Math.Abs(trades.Where(t => t.NetProfit < 0).Sum(t => t.NetProfit));
            decimal netPnl = trades.Sum(t => t.NetProfit);
            decimal winRate = total > 0 ? Math.Round(((decimal)wins / total) * 100m, 1) : 0m;
            decimal pf = grossLosses > 0 ? Math.Round(grossWins / grossLosses, 2) : (grossWins > 0 ? 999.0m : 0m);

            var rVals = trades.Where(t => t.RMultiple.HasValue).Select(t => t.RMultiple.Value).ToList();
            decimal avgR = rVals.Count > 0 ? Math.Round(rVals.Average(), 2) : 0m;

            report.TotalTrades = total;
            report.WinningTrades = wins;
            report.LosingTrades = losses;
            report.WinRate = winRate;
            report.NetProfit = netPnl;
            report.ProfitFactor = pf;
            report.AverageRMultiple = avgR;

            // 2. Behavioral Patterns & Evidence
            int discScore = 85;
            int riskScore = 85;
            int execScore = 85;

            // Check A: Stop Loss Violations
            int noSlCount = trades.Count(t => t.StopLoss == null || t.StopLoss <= 0);
            if (noSlCount > 0)
            {
                discScore -= Math.Min(35, noSlCount * 15);
                riskScore -= Math.Min(35, noSlCount * 15);
                report.Mistakes.Add($"UNPROTECTED_ORDERS: {noSlCount} trade(s) executed without a stop loss.");
                report.BehavioralEvidence.Add($"Evidence: Trade IDs without protective stops: {string.Join(", ", trades.Where(t => t.StopLoss == null || t.StopLoss <= 0).Take(5).Select(t => "#" + t.TradeId))}.");
                report.FinancialImpactNotes.Add("Unprotected trades expose account to catastrophic tail risk.");
            }

            // Check B: Revenge Trading Pattern
            // Definition: Trade entered within 10 minutes of a losing trade with increased volume
            int revengeCount = 0;
            var ordered = trades.OrderBy(t => t.CloseTime ?? t.OpenTime).ToList();
            for (int i = 1; i < ordered.Count; i++)
            {
                var prev = ordered[i - 1];
                var curr = ordered[i];
                if (prev.NetProfit < 0 && prev.CloseTime.HasValue)
                {
                    double gapMinutes = (curr.OpenTime - prev.CloseTime.Value).TotalMinutes;
                    if (gapMinutes >= 0 && gapMinutes <= 15 && curr.Volume > prev.Volume)
                    {
                        revengeCount++;
                    }
                }
            }

            if (revengeCount > 0)
            {
                discScore -= Math.Min(30, revengeCount * 15);
                report.Mistakes.Add($"REVENGE_TRADING: Detected {revengeCount} trade(s) entered within 15 minutes of a loss with escalated lot sizing.");
                report.BehavioralEvidence.Add("Evidence: Sizing increased immediately following negative outcomes, indicating emotional urgency to recoup capital.");
            }

            // Check C: Premature Exits
            int prematureCount = trades.Count(t => t.NetProfit > 0 && t.RMultiple.HasValue && t.RMultiple.Value < 0.8m);
            if (prematureCount > 0)
            {
                execScore -= Math.Min(25, prematureCount * 8);
                report.Mistakes.Add($"PREMATURE_EXITS: {prematureCount} winning trade(s) were closed under 0.8R.");
                report.FinancialImpactNotes.Add("Cutting winners short degrades expectancy, making the system dependent on high win rates.");
            }

            // Strengths
            if (winRate >= 50m) report.Strengths.Add($"Healthy win rate maintained at {winRate}%.");
            if (noSlCount == 0) report.Strengths.Add("100% stop loss discipline: every trade logged a defined risk boundary.");
            if (pf >= 1.5m) report.Strengths.Add($"Institutional profit factor of {pf} demonstrating positive asymmetry.");
            if (report.Strengths.Count == 0) report.Strengths.Add("Consistent trade journaling and parameter logging across sessions.");

            // Scores bounds
            report.DisciplineScore = Math.Max(15, Math.Min(100, discScore));
            report.RiskManagementScore = Math.Max(15, Math.Min(100, riskScore));
            report.StrategyExecutionScore = Math.Max(15, Math.Min(100, execScore));
            report.TradeSelectionScore = Math.Max(15, Math.Min(100, (int)Math.Round((winRate * 0.6m) + (pf * 10m))));
            report.ConsistencyScore = Math.Max(15, Math.Min(100, (report.DisciplineScore + report.RiskManagementScore) / 2));

            // Priority Improvements
            if (noSlCount > 0) report.PriorityImprovements.Add("Enforce mandatory stop loss at order creation without exception.");
            if (revengeCount > 0) report.PriorityImprovements.Add("Mandate a mandatory 30-minute cooling-off period after any stop out.");
            if (prematureCount > 0) report.PriorityImprovements.Add("Allow target R:R setups to reach structural liquidity pools before manual interventions.");
            if (report.PriorityImprovements.Count == 0) report.PriorityImprovements.Add("Maintain current risk discipline and review weekly playbook adherence.");

            // Action Plan
            report.NextSessionActionPlan.Add("Pre-calculate maximum dollar risk before market open.");
            report.NextSessionActionPlan.Add("Check high-impact macro news blackout times.");
            report.NextSessionActionPlan.Add("Log setup strategy and emotional state for every execution.");

            return Task.FromResult(report);
        }

        public Task<PeriodComparisonResult> ComparePeriodsAsync(List<Trade> currentPeriodTrades, List<Trade> priorPeriodTrades)
        {
            decimal currPnl = currentPeriodTrades?.Sum(t => t.NetProfit) ?? 0m;
            decimal priorPnl = priorPeriodTrades?.Sum(t => t.NetProfit) ?? 0m;
            int currCount = currentPeriodTrades?.Count ?? 0;
            int priorCount = priorPeriodTrades?.Count ?? 0;

            var comparison = new PeriodComparisonResult
            {
                CurrentPeriodTradeCount = currCount,
                PriorPeriodTradeCount = priorCount,
                CurrentNetProfit = currPnl,
                PriorNetProfit = priorPnl,
                ProfitDelta = currPnl - priorPnl,
                TradeVolumeDelta = currCount - priorCount,
                DisciplineTrend = currPnl >= priorPnl ? "IMPROVING" : "REGRESSING"
            };

            return Task.FromResult(comparison);
        }
    }
}
