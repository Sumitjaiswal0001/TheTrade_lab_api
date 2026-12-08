using System;
using System.Collections.Generic;
using System.Linq;

namespace Project.MetaApi
{
    public class PerformanceBreakdownItem
    {
        public string Key { get; set; }
        public int TotalTrades { get; set; }
        public int WinTrades { get; set; }
        public int LossTrades { get; set; }
        public decimal WinRate { get; set; }
        public decimal NetProfit { get; set; }
        public decimal GrossProfit { get; set; }
        public decimal GrossLoss { get; set; }
        public decimal ProfitFactor { get; set; }
    }

    public class DirectionPerformance
    {
        public int TotalTrades { get; set; }
        public int WinTrades { get; set; }
        public int LossTrades { get; set; }
        public decimal WinRate { get; set; }
        public decimal NetProfit { get; set; }
        public decimal TotalVolume { get; set; }
    }

    public class CurvePoint
    {
        public DateTime TimestampUtc { get; set; }
        public decimal Balance { get; set; }
        public decimal Equity { get; set; }
        public decimal DrawdownAmount { get; set; }
        public decimal DrawdownPercent { get; set; }
    }

    public class MetaApiAnalyticsReport
    {
        public int TotalTrades { get; set; }
        public int ClosedTrades { get; set; }
        public int OpenTrades { get; set; }
        public int IncompleteTrades { get; set; }
        public int WinningTrades { get; set; }
        public int LosingTrades { get; set; }
        public int BreakevenTrades { get; set; }
        public decimal WinRate { get; set; }
        public decimal GrossProfit { get; set; }
        public decimal GrossLoss { get; set; }
        public decimal TotalCommission { get; set; }
        public decimal TotalSwap { get; set; }
        public decimal TotalFee { get; set; }
        public decimal NetRealizedProfit { get; set; }
        public decimal FloatingProfit { get; set; }
        public decimal CurrentBalance { get; set; }
        public decimal CurrentEquity { get; set; }
        public decimal ProfitFactor { get; set; }
        public decimal Expectancy { get; set; }
        public decimal AvgWinningTrade { get; set; }
        public decimal AvgLosingTrade { get; set; }
        public decimal RiskRewardRatio { get; set; }
        public int MaxConsecutiveWins { get; set; }
        public int MaxConsecutiveLosses { get; set; }
        public decimal MaxDrawdownAmount { get; set; }
        public decimal MaxDrawdownPercent { get; set; }
        public double AvgTradeDurationSeconds { get; set; }
        public string AvgTradeDurationFormatted { get; set; }
        public DirectionPerformance LongPerformance { get; set; } = new DirectionPerformance();
        public DirectionPerformance ShortPerformance { get; set; } = new DirectionPerformance();
        public List<PerformanceBreakdownItem> SymbolPerformance { get; set; } = new List<PerformanceBreakdownItem>();
        public List<PerformanceBreakdownItem> DailyPerformance { get; set; } = new List<PerformanceBreakdownItem>();
        public List<PerformanceBreakdownItem> WeeklyPerformance { get; set; } = new List<PerformanceBreakdownItem>();
        public List<PerformanceBreakdownItem> MonthlyPerformance { get; set; } = new List<PerformanceBreakdownItem>();
        public List<PerformanceBreakdownItem> YearlyPerformance { get; set; } = new List<PerformanceBreakdownItem>();
        public List<CurvePoint> EquityCurve { get; set; } = new List<CurvePoint>();
    }

    /// <summary>
    /// Institutional Quantitative Analytics Engine for MetaApi synchronized records.
    /// Strictly excludes incomplete trades from completed-trade statistics.
    /// Accurately computes drawdowns, expectancy, and directional ratios.
    /// </summary>
    public static class MetaApiAnalyticsEngine
    {
        public static MetaApiAnalyticsReport GenerateReport(
            IEnumerable<Trade> trades,
            IEnumerable<AccountSnapshot> snapshots,
            decimal initialBalance = 0,
            decimal currentBalance = 0,
            decimal currentEquity = 0,
            decimal floatingProfit = 0)
        {
            var report = new MetaApiAnalyticsReport
            {
                CurrentBalance = currentBalance,
                CurrentEquity = currentEquity,
                FloatingProfit = floatingProfit
            };

            var allTrades = (trades ?? Enumerable.Empty<Trade>()).ToList();
            report.TotalTrades = allTrades.Count;
            report.IncompleteTrades = allTrades.Count(t => t.IsIncomplete);
            report.OpenTrades = allTrades.Count(t => !t.ClosePrice.HasValue || !t.CloseTime.HasValue);

            // Completed trades strictly exclude incomplete or open positions
            var closedTrades = allTrades
                .Where(t => t.ClosePrice.HasValue && t.CloseTime.HasValue && !t.IsIncomplete)
                .OrderBy(t => t.CloseTime.Value)
                .ToList();

            report.ClosedTrades = closedTrades.Count;
            if (report.ClosedTrades == 0)
            {
                // Generate baseline curve if snapshots exist
                BuildCurves(report, closedTrades, snapshots, initialBalance, currentBalance, currentEquity);
                return report;
            }

            // Wins, Losses, Breakevens
            var wins = closedTrades.Where(t => t.NetProfit > 0.0001m).ToList();
            var losses = closedTrades.Where(t => t.NetProfit < -0.0001m).ToList();
            var breakevens = closedTrades.Where(t => Math.Abs(t.NetProfit) <= 0.0001m).ToList();

            report.WinningTrades = wins.Count;
            report.LosingTrades = losses.Count;
            report.BreakevenTrades = breakevens.Count;

            report.WinRate = report.ClosedTrades > 0 
                ? Math.Round((decimal)report.WinningTrades / report.ClosedTrades * 100m, 2) 
                : 0m;

            // Financial PnL components
            report.GrossProfit = Math.Round(closedTrades.Sum(t => t.GrossProfit > 0 ? t.GrossProfit : (t.NetProfit > 0 ? t.NetProfit : 0m)), 2);
            report.GrossLoss = Math.Round(Math.Abs(closedTrades.Sum(t => t.GrossProfit < 0 ? t.GrossProfit : (t.NetProfit < 0 ? t.NetProfit : 0m))), 2);
            report.TotalCommission = Math.Round(closedTrades.Sum(t => t.Commission), 2);
            report.TotalSwap = Math.Round(closedTrades.Sum(t => t.Swap), 2);
            report.TotalFee = Math.Round(closedTrades.Sum(t => t.Fee), 2);
            report.NetRealizedProfit = Math.Round(closedTrades.Sum(t => t.NetProfit), 2);

            // Profit Factor: GrossProfit / GrossLoss
            if (report.GrossLoss > 0)
            {
                report.ProfitFactor = Math.Round(report.GrossProfit / report.GrossLoss, 2);
            }
            else if (report.GrossProfit > 0)
            {
                report.ProfitFactor = 999.99m; // No losses
            }
            else
            {
                report.ProfitFactor = 0m;
            }

            // Averages
            report.AvgWinningTrade = report.WinningTrades > 0 ? Math.Round(wins.Sum(t => t.NetProfit) / report.WinningTrades, 2) : 0m;
            report.AvgLosingTrade = report.LosingTrades > 0 ? Math.Round(losses.Sum(t => t.NetProfit) / report.LosingTrades, 2) : 0m;

            // Risk-Reward Ratio
            if (Math.Abs(report.AvgLosingTrade) > 0)
            {
                report.RiskRewardRatio = Math.Round(report.AvgWinningTrade / Math.Abs(report.AvgLosingTrade), 2);
            }

            // Expectancy: (WinRate * AvgWin) - (LossRate * |AvgLoss|)
            decimal winPct = report.ClosedTrades > 0 ? (decimal)report.WinningTrades / report.ClosedTrades : 0m;
            decimal lossPct = report.ClosedTrades > 0 ? (decimal)report.LosingTrades / report.ClosedTrades : 0m;
            report.Expectancy = Math.Round((winPct * report.AvgWinningTrade) - (lossPct * Math.Abs(report.AvgLosingTrade)), 2);

            // Consecutive Streaks
            int maxWins = 0, maxLosses = 0, currentWins = 0, currentLosses = 0;
            foreach (var t in closedTrades)
            {
                if (t.NetProfit > 0)
                {
                    currentWins++;
                    currentLosses = 0;
                    if (currentWins > maxWins) maxWins = currentWins;
                }
                else if (t.NetProfit < 0)
                {
                    currentLosses++;
                    currentWins = 0;
                    if (currentLosses > maxLosses) maxLosses = currentLosses;
                }
                else
                {
                    currentWins = 0;
                    currentLosses = 0;
                }
            }
            report.MaxConsecutiveWins = maxWins;
            report.MaxConsecutiveLosses = maxLosses;

            // Average Duration
            var validDurations = closedTrades
                .Where(t => t.TradeDurationSeconds.HasValue && t.TradeDurationSeconds.Value > 0)
                .Select(t => t.TradeDurationSeconds.Value)
                .ToList();

            if (validDurations.Count > 0)
            {
                report.AvgTradeDurationSeconds = validDurations.Average();
                report.AvgTradeDurationFormatted = TradeReconciliationEngine.FormatDuration(report.AvgTradeDurationSeconds);
            }
            else
            {
                var fallbackDurations = closedTrades
                    .Select(t => (t.CloseTime.Value - t.OpenTime).TotalSeconds)
                    .Where(s => s >= 0)
                    .ToList();
                if (fallbackDurations.Count > 0)
                {
                    report.AvgTradeDurationSeconds = fallbackDurations.Average();
                    report.AvgTradeDurationFormatted = TradeReconciliationEngine.FormatDuration(report.AvgTradeDurationSeconds);
                }
            }

            // Directional Performance
            var longTrades = closedTrades.Where(t => t.TradeType == 1).ToList();
            var shortTrades = closedTrades.Where(t => t.TradeType == 2).ToList();

            report.LongPerformance = BuildDirectionPerformance(longTrades);
            report.ShortPerformance = BuildDirectionPerformance(shortTrades);

            // Breakdowns: Symbol, Daily, Weekly, Monthly, Yearly
            report.SymbolPerformance = closedTrades
                .GroupBy(t => t.Symbol ?? "UNKNOWN")
                .Select(g => BuildBreakdownItem(g.Key, g.ToList()))
                .OrderByDescending(x => x.TotalTrades)
                .ToList();

            report.DailyPerformance = closedTrades
                .GroupBy(t => t.CloseTime.Value.ToString("yyyy-MM-dd"))
                .Select(g => BuildBreakdownItem(g.Key, g.ToList()))
                .OrderBy(x => x.Key)
                .ToList();

            report.WeeklyPerformance = closedTrades
                .GroupBy(t => $"{t.CloseTime.Value.Year}-W{System.Globalization.CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(t.CloseTime.Value, System.Globalization.CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday):D2}")
                .Select(g => BuildBreakdownItem(g.Key, g.ToList()))
                .OrderBy(x => x.Key)
                .ToList();

            report.MonthlyPerformance = closedTrades
                .GroupBy(t => t.CloseTime.Value.ToString("yyyy-MM"))
                .Select(g => BuildBreakdownItem(g.Key, g.ToList()))
                .OrderBy(x => x.Key)
                .ToList();

            report.YearlyPerformance = closedTrades
                .GroupBy(t => t.CloseTime.Value.ToString("yyyy"))
                .Select(g => BuildBreakdownItem(g.Key, g.ToList()))
                .OrderBy(x => x.Key)
                .ToList();

            // Equity and Balance Curves & Drawdown
            BuildCurves(report, closedTrades, snapshots, initialBalance, currentBalance, currentEquity);

            return report;
        }

        private static DirectionPerformance BuildDirectionPerformance(List<Trade> trades)
        {
            var res = new DirectionPerformance { TotalTrades = trades.Count };
            if (trades.Count == 0) return res;

            res.WinTrades = trades.Count(t => t.NetProfit > 0);
            res.LossTrades = trades.Count(t => t.NetProfit < 0);
            res.WinRate = Math.Round((decimal)res.WinTrades / res.TotalTrades * 100m, 2);
            res.NetProfit = Math.Round(trades.Sum(t => t.NetProfit), 2);
            res.TotalVolume = trades.Sum(t => t.Volume);
            return res;
        }

        private static PerformanceBreakdownItem BuildBreakdownItem(string key, List<Trade> trades)
        {
            int total = trades.Count;
            int wins = trades.Count(t => t.NetProfit > 0);
            int losses = trades.Count(t => t.NetProfit < 0);
            decimal grossWin = trades.Where(t => t.NetProfit > 0).Sum(t => t.NetProfit);
            decimal grossLoss = Math.Abs(trades.Where(t => t.NetProfit < 0).Sum(t => t.NetProfit));

            decimal pf = grossLoss > 0 ? Math.Round(grossWin / grossLoss, 2) : (grossWin > 0 ? 999.99m : 0m);

            return new PerformanceBreakdownItem
            {
                Key = key,
                TotalTrades = total,
                WinTrades = wins,
                LossTrades = losses,
                WinRate = total > 0 ? Math.Round((decimal)wins / total * 100m, 2) : 0m,
                NetProfit = Math.Round(trades.Sum(t => t.NetProfit), 2),
                GrossProfit = Math.Round(grossWin, 2),
                GrossLoss = Math.Round(grossLoss, 2),
                ProfitFactor = pf
            };
        }

        private static void BuildCurves(
            MetaApiAnalyticsReport report,
            List<Trade> closedTrades,
            IEnumerable<AccountSnapshot> snapshots,
            decimal initialBalance,
            decimal currentBalance,
            decimal currentEquity)
        {
            var snapshotList = (snapshots ?? Enumerable.Empty<AccountSnapshot>())
                .OrderBy(s => s.SnapshotTimeUtc)
                .ToList();

            if (snapshotList.Count > 0)
            {
                // Snapshot-driven curve provides highest fidelity
                decimal peakEquity = 0m;
                decimal maxDdAmount = 0m;
                decimal maxDdPct = 0m;

                foreach (var snap in snapshotList)
                {
                    if (snap.Equity > peakEquity) peakEquity = snap.Equity;

                    decimal ddAmt = peakEquity > 0 ? Math.Max(0m, peakEquity - snap.Equity) : 0m;
                    decimal ddPct = peakEquity > 0 ? Math.Round((ddAmt / peakEquity) * 100m, 2) : 0m;

                    if (ddAmt > maxDdAmount) maxDdAmount = ddAmt;
                    if (ddPct > maxDdPct) maxDdPct = ddPct;

                    report.EquityCurve.Add(new CurvePoint
                    {
                        TimestampUtc = snap.SnapshotTimeUtc,
                        Balance = snap.Balance,
                        Equity = snap.Equity,
                        DrawdownAmount = ddAmt,
                        DrawdownPercent = ddPct
                    });
                }

                report.MaxDrawdownAmount = Math.Round(maxDdAmount, 2);
                report.MaxDrawdownPercent = maxDdPct;
            }
            else
            {
                // Trade ledger cumulative curve fallback
                decimal runningBal = initialBalance > 0 ? initialBalance : 10000m;
                decimal peakBal = runningBal;
                decimal maxDdAmt = 0m;
                decimal maxDdPct = 0m;

                if (closedTrades.Count > 0)
                {
                    report.EquityCurve.Add(new CurvePoint
                    {
                        TimestampUtc = closedTrades.First().OpenTime,
                        Balance = runningBal,
                        Equity = runningBal,
                        DrawdownAmount = 0m,
                        DrawdownPercent = 0m
                    });

                    foreach (var t in closedTrades)
                    {
                        runningBal += t.NetProfit;
                        if (runningBal > peakBal) peakBal = runningBal;

                        decimal ddAmt = peakBal > 0 ? Math.Max(0m, peakBal - runningBal) : 0m;
                        decimal ddPct = peakBal > 0 ? Math.Round((ddAmt / peakBal) * 100m, 2) : 0m;

                        if (ddAmt > maxDdAmt) maxDdAmt = ddAmt;
                        if (ddPct > maxDdPct) maxDdPct = ddPct;

                        report.EquityCurve.Add(new CurvePoint
                        {
                            TimestampUtc = t.CloseTime.Value,
                            Balance = runningBal,
                            Equity = runningBal,
                            DrawdownAmount = ddAmt,
                            DrawdownPercent = ddPct
                        });
                    }
                }
                else
                {
                    report.EquityCurve.Add(new CurvePoint
                    {
                        TimestampUtc = DateTime.UtcNow,
                        Balance = currentBalance > 0 ? currentBalance : runningBal,
                        Equity = currentEquity > 0 ? currentEquity : runningBal,
                        DrawdownAmount = 0m,
                        DrawdownPercent = 0m
                    });
                }

                report.MaxDrawdownAmount = Math.Round(maxDdAmt, 2);
                report.MaxDrawdownPercent = maxDdPct;
            }
        }
    }
}
