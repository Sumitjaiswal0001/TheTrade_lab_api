using System;
using System.Collections.Generic;
using System.Linq;

namespace ProjectAPI.Services.Risk
{
    public class MonteCarloRequest
    {
        public decimal StartingBalance { get; set; } = 10000m;
        public int PermutationsCount { get; set; } = 10000;
        public int TradesPerRun { get; set; } = 100;
        public decimal MaxDrawdownThresholdPct { get; set; } = 10.0m;
        public decimal DailyDrawdownThresholdPct { get; set; } = 5.0m;
        public List<decimal> HistoricalTradePnLs { get; set; } = new List<decimal>();
        public List<decimal> HistoricalTradeVolumes { get; set; } = new List<decimal>();
        public List<DateTime> HistoricalTradeCloseTimes { get; set; } = new List<DateTime>();
    }

    public class MonteCarloPercentile
    {
        public int Percentile { get; set; }
        public decimal FinalEquity { get; set; }
        public decimal MaxDrawdownPct { get; set; }
        public decimal NetProfit { get; set; }
    }

    public class EconomicEventItem
    {
        public string Id { get; set; }
        public string Currency { get; set; }
        public string EventName { get; set; }
        public string Impact { get; set; } = "HIGH";
        public DateTime ReleaseTimeUtc { get; set; }
        public string Forecast { get; set; }
        public string Previous { get; set; }
        public bool IsImminent { get; set; }
    }

    public class MonteCarloResult
    {
        public decimal StartingBalance { get; set; }
        public int TotalPermutations { get; set; }
        public int TradesPerRun { get; set; }
        public decimal RiskOfRuinProbability { get; set; }
        public decimal MaxExpectedDrawdownPct { get; set; }
        public int MaxExpectedLosingStreak { get; set; }
        public decimal ProfitConsistencyScore { get; set; }
        public decimal LotSizeVariance { get; set; }
        public decimal MaxSingleDayProfit { get; set; }
        public decimal TotalRealizedProfit { get; set; }
        public List<MonteCarloPercentile> ConfidenceIntervals { get; set; } = new List<MonteCarloPercentile>();
        public List<List<decimal>> SampleEquityPaths { get; set; } = new List<List<decimal>>();
        public List<EconomicEventItem> HighImpactEconomicEvents { get; set; } = new List<EconomicEventItem>();
        public bool HasActiveEconomicWarning { get; set; }
        public string EconomicWarningMessage { get; set; }
    }

    public static class MonteCarloEngine
    {
        private static readonly Random _random = new Random();

        public static MonteCarloResult RunSimulation(MonteCarloRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            decimal startingBalance = request.StartingBalance > 0 ? request.StartingBalance : 10000m;
            int permutations = request.PermutationsCount > 0 ? Math.Min(request.PermutationsCount, 20000) : 10000;
            int tradesPerRun = request.TradesPerRun > 0 ? Math.Min(request.TradesPerRun, 500) : 100;
            decimal ruinThresholdPct = request.MaxDrawdownThresholdPct > 0 ? request.MaxDrawdownThresholdPct : 10.0m;

            List<decimal> pnls = request.HistoricalTradePnLs != null && request.HistoricalTradePnLs.Count > 0
                ? request.HistoricalTradePnLs
                : GenerateDefaultBootstrapPool();

            int ruinBreachCount = 0;
            List<decimal> runDrawdowns = new List<decimal>(permutations);
            List<decimal> runFinalEquities = new List<decimal>(permutations);
            List<int> runMaxLossStreaks = new List<int>(permutations);

            List<List<decimal>> samplePaths = new List<List<decimal>>();
            int sampleCount = 8;
            int sampleInterval = Math.Max(1, permutations / sampleCount);
            int poolSize = pnls.Count;

            for (int p = 0; p < permutations; p++)
            {
                decimal currentEquity = startingBalance;
                decimal peakEquity = startingBalance;
                decimal maxDdPct = 0;
                bool hitRuin = false;

                int currentLossStreak = 0;
                int maxStreak = 0;

                List<decimal> pathPoints = (p % sampleInterval == 0 && samplePaths.Count < sampleCount)
                    ? new List<decimal>(tradesPerRun + 1) { startingBalance }
                    : null;

                for (int t = 0; t < tradesPerRun; t++)
                {
                    int randomIndex = _random.Next(poolSize);
                    decimal tradePnl = pnls[randomIndex];

                    currentEquity += tradePnl;
                    if (currentEquity > peakEquity) peakEquity = currentEquity;

                    decimal currentDd = peakEquity > 0 ? ((peakEquity - currentEquity) / peakEquity) * 100m : 0;
                    if (currentDd > maxDdPct) maxDdPct = currentDd;

                    decimal totalDdFromStart = startingBalance > 0 ? ((startingBalance - currentEquity) / startingBalance) * 100m : 0;
                    if (totalDdFromStart >= ruinThresholdPct)
                    {
                        hitRuin = true;
                    }

                    if (tradePnl < 0)
                    {
                        currentLossStreak++;
                        if (currentLossStreak > maxStreak) maxStreak = currentLossStreak;
                    }
                    else if (tradePnl > 0)
                    {
                        currentLossStreak = 0;
                    }

                    if (pathPoints != null)
                    {
                        pathPoints.Add(Math.Round(currentEquity, 2));
                    }
                }

                if (hitRuin) ruinBreachCount++;
                runDrawdowns.Add(maxDdPct);
                runFinalEquities.Add(currentEquity);
                runMaxLossStreaks.Add(maxStreak);

                if (pathPoints != null)
                {
                    samplePaths.Add(pathPoints);
                }
            }

            decimal ruinProb = Math.Round(((decimal)ruinBreachCount / permutations) * 100m, 2);

            runFinalEquities.Sort();
            runDrawdowns.Sort();
            runMaxLossStreaks.Sort();

            List<MonteCarloPercentile> confidenceIntervals = new List<MonteCarloPercentile>
            {
                new MonteCarloPercentile
                {
                    Percentile = 5,
                    FinalEquity = Math.Round(GetPercentileValue(runFinalEquities, 0.05), 2),
                    MaxDrawdownPct = Math.Round(GetPercentileValue(runDrawdowns, 0.95), 2),
                    NetProfit = Math.Round(GetPercentileValue(runFinalEquities, 0.05) - startingBalance, 2)
                },
                new MonteCarloPercentile
                {
                    Percentile = 25,
                    FinalEquity = Math.Round(GetPercentileValue(runFinalEquities, 0.25), 2),
                    MaxDrawdownPct = Math.Round(GetPercentileValue(runDrawdowns, 0.75), 2),
                    NetProfit = Math.Round(GetPercentileValue(runFinalEquities, 0.25) - startingBalance, 2)
                },
                new MonteCarloPercentile
                {
                    Percentile = 50,
                    FinalEquity = Math.Round(GetPercentileValue(runFinalEquities, 0.50), 2),
                    MaxDrawdownPct = Math.Round(GetPercentileValue(runDrawdowns, 0.50), 2),
                    NetProfit = Math.Round(GetPercentileValue(runFinalEquities, 0.50) - startingBalance, 2)
                },
                new MonteCarloPercentile
                {
                    Percentile = 75,
                    FinalEquity = Math.Round(GetPercentileValue(runFinalEquities, 0.75), 2),
                    MaxDrawdownPct = Math.Round(GetPercentileValue(runDrawdowns, 0.25), 2),
                    NetProfit = Math.Round(GetPercentileValue(runFinalEquities, 0.75) - startingBalance, 2)
                },
                new MonteCarloPercentile
                {
                    Percentile = 95,
                    FinalEquity = Math.Round(GetPercentileValue(runFinalEquities, 0.95), 2),
                    MaxDrawdownPct = Math.Round(GetPercentileValue(runDrawdowns, 0.05), 2),
                    NetProfit = Math.Round(GetPercentileValue(runFinalEquities, 0.95) - startingBalance, 2)
                }
            };

            decimal maxSingleDayProfit;
            decimal totalRealizedProfit;
            decimal consistencyScore = CalculateConsistencyScore(request.HistoricalTradePnLs, request.HistoricalTradeCloseTimes, out maxSingleDayProfit, out totalRealizedProfit);
            decimal lotVariance = CalculateLotVariance(request.HistoricalTradeVolumes);

            List<EconomicEventItem> economicEvents = GetHighImpactEconomicEvents();
            EconomicEventItem imminentEvent = economicEvents.FirstOrDefault(e => e.IsImminent);

            return new MonteCarloResult
            {
                StartingBalance = startingBalance,
                TotalPermutations = permutations,
                TradesPerRun = tradesPerRun,
                RiskOfRuinProbability = ruinProb,
                MaxExpectedDrawdownPct = Math.Round(GetPercentileValue(runDrawdowns, 0.95), 2),
                MaxExpectedLosingStreak = (int)GetPercentileValue(runMaxLossStreaks.Select(x => (decimal)x).ToList(), 0.95),
                ProfitConsistencyScore = consistencyScore,
                LotSizeVariance = lotVariance,
                MaxSingleDayProfit = maxSingleDayProfit,
                TotalRealizedProfit = totalRealizedProfit,
                ConfidenceIntervals = confidenceIntervals,
                SampleEquityPaths = samplePaths,
                HighImpactEconomicEvents = economicEvents,
                HasActiveEconomicWarning = imminentEvent != null,
                EconomicWarningMessage = imminentEvent != null
                    ? $"HIGH IMPACT WARNING: {imminentEvent.Currency} - {imminentEvent.EventName} scheduled at {imminentEvent.ReleaseTimeUtc:HH:mm} UTC. Extreme slippage and spread widening expected."
                    : null
            };
        }

        private static decimal GetPercentileValue(List<decimal> sortedList, double percentile)
        {
            if (sortedList == null || sortedList.Count == 0) return 0;
            int index = (int)Math.Floor(percentile * (sortedList.Count - 1));
            index = Math.Max(0, Math.Min(index, sortedList.Count - 1));
            return sortedList[index];
        }

        private static decimal CalculateConsistencyScore(
            List<decimal> pnls,
            List<DateTime> dates,
            out decimal maxSingleDayProfit,
            out decimal totalRealizedProfit)
        {
            maxSingleDayProfit = 0;
            totalRealizedProfit = 0;

            if (pnls == null || pnls.Count == 0) return 100m;

            totalRealizedProfit = pnls.Sum();
            if (totalRealizedProfit <= 0) return 100m;

            Dictionary<string, decimal> dailyProfits = new Dictionary<string, decimal>();
            for (int i = 0; i < pnls.Count; i++)
            {
                string dayKey = (dates != null && i < dates.Count)
                    ? dates[i].ToString("yyyy-MM-dd")
                    : $"day_{i}";

                if (!dailyProfits.ContainsKey(dayKey)) dailyProfits[dayKey] = 0;
                dailyProfits[dayKey] += pnls[i];
            }

            maxSingleDayProfit = dailyProfits.Values.Count > 0 ? dailyProfits.Values.Max() : 0;
            if (maxSingleDayProfit <= 0) return 100m;

            decimal ratio = (maxSingleDayProfit / totalRealizedProfit) * 100m;
            decimal score = Math.Max(0, 100m - ratio);
            return Math.Round(score, 2);
        }

        private static decimal CalculateLotVariance(List<decimal> volumes)
        {
            if (volumes == null || volumes.Count <= 1) return 0;
            decimal mean = volumes.Average();
            decimal sumSquares = volumes.Sum(v => (v - mean) * (v - mean));
            return Math.Round(sumSquares / (volumes.Count - 1), 4);
        }

        private static List<decimal> GenerateDefaultBootstrapPool()
        {
            return new List<decimal>
            {
                145.0m, -100.0m, 220.0m, -100.0m, -100.0m,
                350.0m, -100.0m, 180.0m, -100.0m, 290.0m,
                -100.0m, 160.0m, -100.0m, 310.0m, -100.0m
            };
        }

        public static List<EconomicEventItem> GetHighImpactEconomicEvents()
        {
            DateTime now = DateTime.UtcNow;
            return new List<EconomicEventItem>
            {
                new EconomicEventItem
                {
                    Id = "US_NFP",
                    Currency = "USD",
                    EventName = "Non-Farm Employment Change (NFP)",
                    Impact = "HIGH",
                    ReleaseTimeUtc = now.Date.AddHours(13).AddMinutes(30),
                    Forecast = "175K",
                    Previous = "142K",
                    IsImminent = Math.Abs((now.Date.AddHours(13).AddMinutes(30) - now).TotalMinutes) < 60
                },
                new EconomicEventItem
                {
                    Id = "US_FOMC",
                    Currency = "USD",
                    EventName = "Federal Funds Rate & FOMC Statement",
                    Impact = "HIGH",
                    ReleaseTimeUtc = now.Date.AddHours(18).AddMinutes(0),
                    Forecast = "5.00%",
                    Previous = "5.25%",
                    IsImminent = Math.Abs((now.Date.AddHours(18).AddMinutes(0) - now).TotalMinutes) < 60
                },
                new EconomicEventItem
                {
                    Id = "US_CPI",
                    Currency = "USD",
                    EventName = "Consumer Price Index (CPI m/m)",
                    Impact = "HIGH",
                    ReleaseTimeUtc = now.Date.AddDays(1).AddHours(12).AddMinutes(30),
                    Forecast = "0.2%",
                    Previous = "0.2%",
                    IsImminent = false
                },
                new EconomicEventItem
                {
                    Id = "EU_ECB",
                    Currency = "EUR",
                    EventName = "ECB Main Refinancing Rate",
                    Impact = "HIGH",
                    ReleaseTimeUtc = now.Date.AddDays(2).AddHours(12).AddMinutes(15),
                    Forecast = "3.65%",
                    Previous = "3.65%",
                    IsImminent = false
                }
            };
        }
    }
}
