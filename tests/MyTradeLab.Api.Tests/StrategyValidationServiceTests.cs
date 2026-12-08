using System;
using System.Collections.Generic;
using ProjectAPI.Models.MarketData;
using ProjectAPI.Models.MarketStructure;
using ProjectAPI.Models.Strategy;
using ProjectAPI.Services.MarketStructure;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class StrategyValidationServiceTests
    {
        private List<CanonicalCandle> GenerateSyntheticCandles(int count, decimal basePrice = 2700m, decimal step = 1.0m)
        {
            var list = new List<CanonicalCandle>();
            long baseTs = 1730000000; // Arbitrary starting timestamp

            for (int i = 0; i < count; i++)
            {
                decimal open = basePrice + (i * step);
                decimal high = open + 3.0m;
                decimal low = open - 2.0m;
                decimal close = open + 1.5m;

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
            }

            return list;
        }

        [Fact]
        public void InsufficientCandles_ReturnsWaitWithExplanation()
        {
            var service = new StrategyValidationService();
            var strategy = new LiquidityStrategyDto();
            var fewCandles = GenerateSyntheticCandles(10); // Less than 20 bars

            var verdict = service.ValidateStrategy(fewCandles, strategy);

            Assert.Equal("WAIT", verdict.Decision);
            Assert.Contains("Insufficient historical candle bars", verdict.WaitReason);
            Assert.Contains("Minimum Candle History (20 bars)", verdict.MissingRules);
        }

        [Fact]
        public void LowVolatility_ReturnsWaitWhenAtrBelowMinimum()
        {
            var service = new StrategyValidationService();
            var strategy = new LiquidityStrategyDto
            {
                MinVolatilityAtr = 10.0m // High requirement
            };
            var candles = GenerateSyntheticCandles(30, 2700m, 0.1m); // Low volatility bars

            var verdict = service.ValidateStrategy(candles, strategy);

            Assert.Equal("WAIT", verdict.Decision);
            Assert.Equal("Invalidated", verdict.SetupStage);
            Assert.Contains("below required minimum", verdict.WaitReason);
        }

        [Fact]
        public void PremiumDiscount_BlocksLongWhenPriceInPremium()
        {
            var service = new StrategyValidationService();
            var strategy = new LiquidityStrategyDto
            {
                Direction = "BUY",
                MarketStructure = new MarketStructureRuleConfig
                {
                    PremiumDiscountZone = "MANDATORY"
                }
            };

            var candles = GenerateSyntheticCandles(40, 2700m, 1.0m);
            // Inject a mock smc result with Premium zone
            var mockSmc = new MarketStructureAnalysisResult
            {
                DealingRange = new DealingRangeState
                {
                    RangeHigh = 2750m,
                    RangeLow = 2650m,
                    CurrentPrice = 2740m // In Premium territory (> 2700 equilibrium)
                }
            };

            var verdict = service.ValidateStrategy(candles, strategy, mockSmc, 10000m, 2740m, 2740.5m);

            Assert.Equal("WAIT", verdict.Decision);
            Assert.Equal("Invalidated", verdict.SetupStage);
            Assert.Contains("Price must be in Discount Zone for BUY", verdict.MissingRules);
            Assert.Contains("Premium territory", verdict.WaitReason);
        }

        [Fact]
        public void LiquiditySweep_BlocksEntryWhenMandatorySweepMissing()
        {
            var service = new StrategyValidationService();
            var strategy = new LiquidityStrategyDto
            {
                Direction = "BUY",
                MarketStructure = new MarketStructureRuleConfig { PremiumDiscountZone = "DISABLED" },
                Liquidity = new LiquidityRuleConfig { LiquiditySweep = "MANDATORY" }
            };

            var candles = GenerateSyntheticCandles(40, 2700m, 1.0m);
            var mockSmc = new MarketStructureAnalysisResult
            {
                DealingRange = new DealingRangeState { RangeHigh = 2800m, RangeLow = 2600m, CurrentPrice = 2650m },
                Events = new List<SmcEventEvidence>() // No sweep events
            };

            var verdict = service.ValidateStrategy(candles, strategy, mockSmc, 10000m, 2650m, 2650.5m);

            Assert.Equal("WAIT", verdict.Decision);
            Assert.Contains("Confirmed SSL Sweep below swing low", verdict.MissingRules);
            Assert.Contains("No sell-side liquidity (SSL) sweep confirmed", verdict.WaitReason);
        }

        [Fact]
        public void ValidBullishConfluence_GeneratesBuyVerdictWithStopLossAndRiskReward()
        {
            var service = new StrategyValidationService();
            var strategy = new LiquidityStrategyDto
            {
                Instrument = "XAUUSD",
                Direction = "BUY",
                MarketStructure = new MarketStructureRuleConfig
                {
                    PremiumDiscountZone = "MANDATORY",
                    Choch = "OPTIONAL"
                },
                Liquidity = new LiquidityRuleConfig
                {
                    LiquiditySweep = "MANDATORY"
                },
                OrderBlocks = new OrderBlockRuleConfig
                {
                    BullishOb = "MANDATORY"
                },
                Risk = new StrategyRiskConfig
                {
                    AtrMultiplier = 1.5m,
                    RiskRewardRatio = 2.0m,
                    RiskPerTradePercent = 1.0m
                }
            };

            var candles = GenerateSyntheticCandles(50, 2700m, 0.5m);

            // Construct mock institutional SMC confluences:
            // 1. Discount zone: 2650 price in 2600-2800 range
            // 2. Confirmed SSL sweep
            // 3. Active Bullish Order Block
            var sweepEvent = new SmcEventEvidence
            {
                EventType = MarketStructureEventType.LiquiditySweep,
                Direction = StructureDirection.Bullish,
                PriceLevel = 2645m,
                DetectionRule = "Extreme Low False Breakout (SSL Sweep)",
                EventTimestampUtc = 1730010000
            };

            var obEvent = new SmcEventEvidence
            {
                EventType = MarketStructureEventType.OrderBlock,
                Direction = StructureDirection.Bullish,
                PriceZone = new PriceZone(2655m, 2640m),
                PriceLevel = 2647.5m,
                DetectionRule = "Pre-Expansion Down-Close Origin Candle",
                EventTimestampUtc = 1730005000
            };

            var mockSmc = new MarketStructureAnalysisResult
            {
                DealingRange = new DealingRangeState { RangeHigh = 2800m, RangeLow = 2600m, CurrentPrice = 2650m },
                Events = new List<SmcEventEvidence> { sweepEvent, obEvent },
                ActiveOrderBlocks = new List<SmcEventEvidence> { obEvent }
            };

            var verdict = service.ValidateStrategy(candles, strategy, mockSmc, 10000m, 2650m, 2650.5m);

            Assert.Equal("BUY", verdict.Decision);
            Assert.Equal("Confirmed", verdict.SetupStage);
            Assert.NotNull(verdict.EntryPrice);
            Assert.NotNull(verdict.StopLoss);
            Assert.NotNull(verdict.TakeProfit);
            Assert.True(verdict.StopLoss < verdict.EntryPrice);
            Assert.True(verdict.TakeProfit > verdict.EntryPrice);
            Assert.Equal(2.0m, verdict.RiskRewardRatio);
            Assert.True(verdict.RecommendedLotSize > 0);
        }
    }
}
