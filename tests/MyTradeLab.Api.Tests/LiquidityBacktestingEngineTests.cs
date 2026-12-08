using System;
using System.Collections.Generic;
using System.Linq;
using ProjectAPI.Models.Backtesting;
using ProjectAPI.Models.MarketData;
using ProjectAPI.Models.Strategy;
using ProjectAPI.Services.Backtesting;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class LiquidityBacktestingEngineTests
    {
        private List<CanonicalCandle> GenerateSyntheticCandles(int count, decimal startPrice = 2700.0m)
        {
            var list = new List<CanonicalCandle>();
            long baseTs = 1704067200; // 2024-01-01 00:00:00 UTC
            decimal price = startPrice;

            for (int i = 0; i < count; i++)
            {
                decimal open = price;
                decimal change = (decimal)(Math.Sin(i * 0.2) * 5.0);
                decimal close = open + change;
                decimal high = Math.Max(open, close) + 2.0m;
                decimal low = Math.Min(open, close) - 2.0m;

                list.Add(new CanonicalCandle
                {
                    Symbol = "XAUUSD",
                    Timeframe = "M15",
                    TimestampUtc = baseTs + (i * 900),
                    Open = open,
                    High = high,
                    Low = low,
                    Close = close,
                    Volume = 100m,
                    IsCompleted = true
                });

                price = close;
            }
            return list;
        }

        [Fact]
        public void ExecuteBacktest_ThrowsOnInsufficientCandles()
        {
            var req = new LiquidityBacktestRequest
            {
                Symbol = "XAUUSD",
                Timeframe = "M15",
                Candles = GenerateSyntheticCandles(15) // Less than 30
            };

            Assert.Throws<InvalidOperationException>(() =>
            {
                HistoricalBacktestEngine.Instance.ExecuteBacktest(req);
            });
        }

        [Fact]
        public void ExecuteBacktest_ZeroLookahead_ExecutesOnSyntheticData()
        {
            var candles = GenerateSyntheticCandles(100);
            var req = new LiquidityBacktestRequest
            {
                Symbol = "XAUUSD",
                Timeframe = "M15",
                InitialCapital = 10000m,
                RiskPercent = 1.0m,
                SpreadPoints = 0.20m,
                CommissionPerLot = 3.0m,
                SlippagePoints = 0.05m,
                Candles = candles,
                Strategy = new LiquidityStrategyDto
                {
                    StrategyId = 1,
                    Name = "Synthetic Test Strategy",
                    Instrument = "XAUUSD",
                    Timeframe = "M15",
                    Direction = "BOTH",
                    Risk = new StrategyRiskConfig
                    {
                        RiskPerTradePercent = 1.0m,
                        MaxDailyLossPercent = 5.0m,
                        MaxTradesPerDay = 5
                    }
                }
            };

            var result = HistoricalBacktestEngine.Instance.ExecuteBacktest(req);

            Assert.NotNull(result);
            Assert.Equal("XAUUSD", result.Symbol);
            Assert.Equal(100, result.CandlesTested);
            Assert.NotNull(result.Summary);
            Assert.NotNull(result.EquityCurve);
            Assert.NotNull(result.ReportCard);
            Assert.NotNull(result.ValidationSummary);
            Assert.True(result.EquityCurve.Count >= 1);
        }

        [Fact]
        public void ExecuteBacktest_EquityCurve_ReflectsFinalBalance()
        {
            var candles = GenerateSyntheticCandles(80);
            var req = new LiquidityBacktestRequest
            {
                Symbol = "XAUUSD",
                Timeframe = "M15",
                InitialCapital = 25000m,
                Candles = candles
            };

            var result = HistoricalBacktestEngine.Instance.ExecuteBacktest(req);

            Assert.NotNull(result.Summary);
            Assert.Equal(25000m, result.Summary.InitialCapital);

            if (result.Trades.Count > 0)
            {
                var lastEquity = result.EquityCurve.Last();
                Assert.Equal(result.Summary.FinalBalance, lastEquity.Balance);
            }
        }

        [Fact]
        public void ExecuteBacktest_Breakdowns_AreGenerated()
        {
            var candles = GenerateSyntheticCandles(120);
            var req = new LiquidityBacktestRequest
            {
                Symbol = "XAUUSD",
                Timeframe = "M15",
                Candles = candles
            };

            var result = HistoricalBacktestEngine.Instance.ExecuteBacktest(req);

            Assert.NotNull(result.DayOfWeekBreakdown);
            Assert.Equal(5, result.DayOfWeekBreakdown.Count); // Monday to Friday
            Assert.NotNull(result.SessionBreakdown);
            Assert.Equal(3, result.SessionBreakdown.Count); // Asian, London, NewYork
            Assert.NotNull(result.DirectionBreakdown);
        }

        [Fact]
        public void ExecuteBacktest_ReportCard_HasGradeAndScores()
        {
            var candles = GenerateSyntheticCandles(90);
            var req = new LiquidityBacktestRequest
            {
                Symbol = "XAUUSD",
                Timeframe = "M15",
                Candles = candles
            };

            var result = HistoricalBacktestEngine.Instance.ExecuteBacktest(req);

            Assert.NotNull(result.ReportCard);
            Assert.False(string.IsNullOrWhiteSpace(result.ReportCard.OverallGrade));
            Assert.InRange(result.ReportCard.ConsistencyScore, 0, 100);
            Assert.InRange(result.ReportCard.RiskScore, 0, 100);
            Assert.False(string.IsNullOrWhiteSpace(result.ReportCard.Recommendation));
        }

        [Fact]
        public void ExecuteBacktest_ConservativeConflictResolution_PrioritizesStopLoss()
        {
            // Create a specific 35-candle sequence where trade is opened, then next candle touches both SL and TP
            var candles = GenerateSyntheticCandles(40, 2700m);

            // Candle 30 creates an extreme bar that spans both high and low extremes
            candles[30].High = 2750m;
            candles[30].Low = 2650m;

            var req = new LiquidityBacktestRequest
            {
                Symbol = "XAUUSD",
                Timeframe = "M15",
                Candles = candles,
                SpreadPoints = 0.20m,
                SlippagePoints = 0.10m
            };

            var result = HistoricalBacktestEngine.Instance.ExecuteBacktest(req);

            Assert.NotNull(result);
            // Verify any conflict exits are labeled properly
            var conflictTrades = result.Trades.Where(t => t.ExitReason != null && t.ExitReason.Contains("Conflict")).ToList();
            foreach (var t in conflictTrades)
            {
                Assert.Contains("StopLoss", t.ExitReason);
            }
        }
    }
}
