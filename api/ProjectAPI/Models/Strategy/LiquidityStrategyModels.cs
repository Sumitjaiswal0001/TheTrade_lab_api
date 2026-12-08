using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace ProjectAPI.Models.Strategy
{
    public enum RuleRequirement
    {
        Disabled = 0,
        Optional = 1,
        Mandatory = 2
    }

    public class TradingSessionConfig
    {
        [JsonProperty("asian")]
        public bool Asian { get; set; } = false;

        [JsonProperty("london")]
        public bool London { get; set; } = true;

        [JsonProperty("newYork")]
        public bool NewYork { get; set; } = true;
    }

    public class OrderBlockRuleConfig
    {
        [JsonProperty("bullishOb")]
        public string BullishOb { get; set; } = "MANDATORY"; // MANDATORY, OPTIONAL, DISABLED

        [JsonProperty("bearishOb")]
        public string BearishOb { get; set; } = "MANDATORY";

        [JsonProperty("minDisplacementAtr")]
        public decimal MinDisplacementAtr { get; set; } = 1.5m;

        [JsonProperty("mitigationMode")]
        public string MitigationMode { get; set; } = "TOUCH"; // TOUCH, 50_PERCENT, FULL_CLOSE

        [JsonProperty("invalidationMode")]
        public string InvalidationMode { get; set; } = "BODY_CLOSE"; // WICK, BODY_CLOSE

        [JsonProperty("freshnessBars")]
        public int FreshnessBars { get; set; } = 30;

        [JsonProperty("weight")]
        public decimal Weight { get; set; } = 1.0m;
    }

    public class FvgRuleConfig
    {
        [JsonProperty("bullishFvg")]
        public string BullishFvg { get; set; } = "OPTIONAL";

        [JsonProperty("bearishFvg")]
        public string BearishFvg { get; set; } = "OPTIONAL";

        [JsonProperty("minGapPips")]
        public decimal MinGapPips { get; set; } = 1.0m;

        [JsonProperty("fillPercentage")]
        public decimal FillPercentage { get; set; } = 50.0m; // 50% Consequent Encroachment

        [JsonProperty("mitigationMode")]
        public string MitigationMode { get; set; } = "MIDPOINT";

        [JsonProperty("weight")]
        public decimal Weight { get; set; } = 1.0m;
    }

    public class LiquidityRuleConfig
    {
        [JsonProperty("buySideLiquidity")]
        public string BuySideLiquidity { get; set; } = "OPTIONAL";

        [JsonProperty("sellSideLiquidity")]
        public string SellSideLiquidity { get; set; } = "OPTIONAL";

        [JsonProperty("equalHighsLows")]
        public string EqualHighsLows { get; set; } = "OPTIONAL";

        [JsonProperty("liquiditySweep")]
        public string LiquiditySweep { get; set; } = "MANDATORY"; // Highly recommended for reversal setups

        [JsonProperty("stopHuntDetection")]
        public string StopHuntDetection { get; set; } = "OPTIONAL";

        [JsonProperty("weight")]
        public decimal Weight { get; set; } = 1.5m;
    }

    public class MarketStructureRuleConfig
    {
        [JsonProperty("bos")]
        public string Bos { get; set; } = "OPTIONAL";

        [JsonProperty("choch")]
        public string Choch { get; set; } = "MANDATORY";

        [JsonProperty("trendAlignment")]
        public string TrendAlignment { get; set; } = "MANDATORY"; // Structure trend alignment

        [JsonProperty("premiumDiscountZone")]
        public string PremiumDiscountZone { get; set; } = "MANDATORY"; // Buy in discount, Sell in premium

        [JsonProperty("weight")]
        public decimal Weight { get; set; } = 1.0m;
    }

    public class StrategyRiskConfig
    {
        [JsonProperty("stopLossType")]
        public string StopLossType { get; set; } = "ATR_MULTIPLE"; // ATR_MULTIPLE, SWING_EXTREME, ORDER_BLOCK_LEVEL, FIXED_PIPS

        [JsonProperty("atrMultiplier")]
        public decimal AtrMultiplier { get; set; } = 1.5m;

        [JsonProperty("riskRewardRatio")]
        public decimal RiskRewardRatio { get; set; } = 2.0m;

        [JsonProperty("riskPerTradePercent")]
        public decimal RiskPerTradePercent { get; set; } = 1.0m;

        [JsonProperty("maxDailyLossPercent")]
        public decimal MaxDailyLossPercent { get; set; } = 5.0m;

        [JsonProperty("maxTradesPerDay")]
        public int MaxTradesPerDay { get; set; } = 5;

        [JsonProperty("maxConsecutiveLosses")]
        public int MaxConsecutiveLosses { get; set; } = 3;
    }

    public class LiquidityStrategyDto
    {
        [JsonProperty("strategyId")]
        public int StrategyId { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; } = "New Liquidity Strategy";

        [JsonProperty("description")]
        public string Description { get; set; }

        [JsonProperty("status")]
        public int Status { get; set; } = 1; // 1 = Active, 2 = Inactive / Draft, 3 = Archived

        [JsonProperty("instrument")]
        public string Instrument { get; set; } = "XAUUSD";

        [JsonIgnore]
        public string Symbol
        {
            get => Instrument;
            set => Instrument = value;
        }

        [JsonProperty("timeframe")]
        public string Timeframe { get; set; } = "M15";

        [JsonProperty("higherTimeframe")]
        public string HigherTimeframe { get; set; } = "H1";

        [JsonProperty("lowerTimeframe")]
        public string LowerTimeframe { get; set; } = "M5";

        [JsonProperty("direction")]
        public string Direction { get; set; } = "BOTH"; // BUY, SELL, BOTH

        [JsonIgnore]
        public string DirectionBias
        {
            get => Direction;
            set => Direction = value;
        }

        [JsonProperty("maxSpread")]
        public decimal? MaxSpread { get; set; } = 3.0m;

        [JsonProperty("minVolatilityAtr")]
        public decimal? MinVolatilityAtr { get; set; } = 0.5m;

        [JsonProperty("sessions")]
        public TradingSessionConfig Sessions { get; set; } = new TradingSessionConfig();

        [JsonProperty("orderBlocks")]
        public OrderBlockRuleConfig OrderBlocks { get; set; } = new OrderBlockRuleConfig();

        [JsonProperty("fairValueGaps")]
        public FvgRuleConfig FairValueGaps { get; set; } = new FvgRuleConfig();

        [JsonProperty("liquidity")]
        public LiquidityRuleConfig Liquidity { get; set; } = new LiquidityRuleConfig();

        [JsonProperty("marketStructure")]
        public MarketStructureRuleConfig MarketStructure { get; set; } = new MarketStructureRuleConfig();

        [JsonProperty("risk")]
        public StrategyRiskConfig Risk { get; set; } = new StrategyRiskConfig();

        [JsonIgnore]
        public StrategyRiskConfig RiskManagement
        {
            get => Risk;
            set => Risk = value;
        }

        [JsonProperty("activeVersionId")]
        public int? ActiveVersionId { get; set; }

        [JsonProperty("versionNumber")]
        public int VersionNumber { get; set; } = 1;

        [JsonProperty("tradeCount")]
        public int TradeCount { get; set; }

        [JsonProperty("createdAtUtc")]
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        [JsonProperty("updatedAtUtc")]
        public DateTime? UpdatedAtUtc { get; set; }
    }

    public class ValidateLiveStrategyRequestDto
    {
        [JsonProperty("strategyId")]
        public int StrategyId { get; set; }

        [JsonProperty("strategy")]
        public LiquidityStrategyDto Strategy { get; set; }

        [JsonProperty("symbol")]
        public string Symbol { get; set; } = "XAUUSD";

        [JsonProperty("timeframe")]
        public string Timeframe { get; set; } = "M15";

        [JsonProperty("candles")]
        public List<ProjectAPI.Models.MarketData.CanonicalCandle> Candles { get; set; }

        [JsonProperty("liveBid")]
        public decimal? LiveBid { get; set; }

        [JsonProperty("liveAsk")]
        public decimal? LiveAsk { get; set; }

        [JsonProperty("accountEquity")]
        public decimal? AccountEquity { get; set; }
    }
}
