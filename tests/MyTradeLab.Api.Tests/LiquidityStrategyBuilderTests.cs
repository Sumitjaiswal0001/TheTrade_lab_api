using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using ProjectAPI.Models.Strategy;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class LiquidityStrategyBuilderTests
    {
        [Fact]
        public void LiquidityStrategyDto_InitializesWithInstitutionalDefaults()
        {
            var dto = new LiquidityStrategyDto();

            Assert.Equal("New Liquidity Strategy", dto.Name);
            Assert.Equal("XAUUSD", dto.Instrument);
            Assert.Equal("M15", dto.Timeframe);
            Assert.Equal("H1", dto.HigherTimeframe);
            Assert.Equal("M5", dto.LowerTimeframe);
            Assert.Equal("BOTH", dto.Direction);
            Assert.Equal(1, dto.Status); // Active
            Assert.NotNull(dto.OrderBlocks);
            Assert.NotNull(dto.FairValueGaps);
            Assert.NotNull(dto.Liquidity);
            Assert.NotNull(dto.MarketStructure);
            Assert.NotNull(dto.Risk);
            Assert.NotNull(dto.Sessions);
        }

        [Fact]
        public void OrderBlocksConfig_SupportsDisplacementAndMitigation()
        {
            var ob = new OrderBlockRuleConfig
            {
                BullishOb = "MANDATORY",
                BearishOb = "MANDATORY",
                MinDisplacementAtr = 1.8m,
                MitigationMode = "50_PERCENT",
                InvalidationMode = "BODY_CLOSE",
                FreshnessBars = 25
            };

            Assert.Equal("MANDATORY", ob.BullishOb);
            Assert.Equal(1.8m, ob.MinDisplacementAtr);
            Assert.Equal("50_PERCENT", ob.MitigationMode);
            Assert.Equal(25, ob.FreshnessBars);
        }

        [Fact]
        public void FairValueGapsConfig_ConsequentEncroachmentDefaultsTo50Percent()
        {
            var fvg = new FvgRuleConfig();

            Assert.Equal(50.0m, fvg.FillPercentage);
            Assert.Equal(1.0m, fvg.MinGapPips);
            Assert.Equal("MIDPOINT", fvg.MitigationMode);
        }

        [Fact]
        public void LiquiditySweep_IsMandatoryByDefaultInInstitutionalSetup()
        {
            var liq = new LiquidityRuleConfig();

            Assert.Equal("MANDATORY", liq.LiquiditySweep);
            Assert.Equal(1.5m, liq.Weight);
        }

        [Fact]
        public void Serialization_RoundTripPreservesAllSMCFields()
        {
            var strategy = new LiquidityStrategyDto
            {
                StrategyId = 42,
                Name = "London Gold Liquidity Sweep",
                Instrument = "XAUUSD",
                Timeframe = "M15",
                HigherTimeframe = "H4",
                Direction = "BUY",
                MaxSpread = 2.5m,
                MinVolatilityAtr = 1.0m,
                Sessions = new TradingSessionConfig { London = true, NewYork = false, Asian = false },
                OrderBlocks = new OrderBlockRuleConfig { BullishOb = "MANDATORY", BearishOb = "DISABLED", MinDisplacementAtr = 2.0m },
                FairValueGaps = new FvgRuleConfig { BullishFvg = "MANDATORY", MinGapPips = 2.0m },
                Liquidity = new LiquidityRuleConfig { LiquiditySweep = "MANDATORY", BuySideLiquidity = "MANDATORY" },
                MarketStructure = new MarketStructureRuleConfig { Choch = "MANDATORY", Bos = "OPTIONAL" },
                Risk = new StrategyRiskConfig { AtrMultiplier = 1.5m, RiskRewardRatio = 3.0m, RiskPerTradePercent = 0.5m }
            };

            string json = JsonConvert.SerializeObject(strategy);
            var deserialized = JsonConvert.DeserializeObject<LiquidityStrategyDto>(json);

            Assert.NotNull(deserialized);
            Assert.Equal(42, deserialized.StrategyId);
            Assert.Equal("London Gold Liquidity Sweep", deserialized.Name);
            Assert.Equal("XAUUSD", deserialized.Instrument);
            Assert.True(deserialized.Sessions.London);
            Assert.False(deserialized.Sessions.NewYork);
            Assert.Equal(2.0m, deserialized.OrderBlocks.MinDisplacementAtr);
            Assert.Equal("MANDATORY", deserialized.FairValueGaps.BullishFvg);
            Assert.Equal(3.0m, deserialized.Risk.RiskRewardRatio);
            Assert.Equal(0.5m, deserialized.Risk.RiskPerTradePercent);
        }
    }
}
