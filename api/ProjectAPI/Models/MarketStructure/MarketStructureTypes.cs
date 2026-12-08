using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace ProjectAPI.Models.MarketStructure
{
    public enum MarketStructureEventType
    {
        SwingHigh = 1,
        SwingLow = 2,
        BOS = 3,              // Break of Structure
        CHOCH = 4,            // Change of Character
        BuySideLiquidity = 5, // BSL pool
        SellSideLiquidity = 6,// SSL pool
        LiquiditySweep = 7,   // BSL or SSL sweep
        Displacement = 8,     // Strong institutional momentum candle
        FairValueGap = 9,     // FVG imbalance
        OrderBlock = 10,      // Bullish/Bearish institutional order block
        PremiumDiscount = 11, // Equilibrium, Premium, Discount zone
        DealingRange = 12     // Active trading range boundaries
    }

    public enum StructureDirection
    {
        Neutral = 0,
        Bullish = 1,
        Bearish = 2
    }

    public enum ConfirmationStatus
    {
        Provisional = 0, // Forming bar or right-bars pending close
        Confirmed = 1    // Closed bar fully validated
    }

    public enum ConfirmationTrigger
    {
        Close = 0, // Body Close breaks the level (conservative institutional standard)
        Wick = 1   // Extreme Wick (High/Low) breaks the level
    }

    public class PriceZone
    {
        [JsonProperty("top")]
        public decimal Top { get; set; }

        [JsonProperty("bottom")]
        public decimal Bottom { get; set; }

        [JsonProperty("midpoint")]
        public decimal Midpoint => Math.Round((Top + Bottom) / 2m, 5);

        public PriceZone() { }

        public PriceZone(decimal top, decimal bottom)
        {
            Top = Math.Max(top, bottom);
            Bottom = Math.Min(top, bottom);
        }

        public bool Contains(decimal price)
        {
            return price >= Bottom && price <= Top;
        }
    }

    public class SmcEventEvidence
    {
        [JsonProperty("eventId")]
        public string EventId { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 12);

        [JsonProperty("symbol")]
        public string Symbol { get; set; }

        [JsonProperty("timeframe")]
        public string Timeframe { get; set; }

        [JsonProperty("eventType")]
        public MarketStructureEventType EventType { get; set; }

        [JsonProperty("eventTypeName")]
        public string EventTypeName => EventType.ToString();

        [JsonProperty("direction")]
        public StructureDirection Direction { get; set; }

        [JsonProperty("directionName")]
        public string DirectionName => Direction.ToString();

        [JsonProperty("confirmationStatus")]
        public ConfirmationStatus ConfirmationStatus { get; set; } = ConfirmationStatus.Confirmed;

        [JsonProperty("eventTimestampUtc")]
        public long EventTimestampUtc { get; set; }

        [JsonProperty("isoEventTimestampUtc")]
        public string IsoEventTimestampUtc => DateTimeOffset.FromUnixTimeSeconds(EventTimestampUtc).UtcDateTime.ToString("o");

        /// <summary>
        /// Explicit timestamp at which this event was finalized and observable in the market.
        /// For fractal swings and patterns requiring right-bar confirmation, ConfirmedTimestampUtc > EventTimestampUtc.
        /// Prevents lookahead bias in historical replay and backtesting.
        /// </summary>
        [JsonProperty("confirmedTimestampUtc")]
        public long ConfirmedTimestampUtc { get; set; }

        [JsonProperty("isoConfirmedTimestampUtc")]
        public string IsoConfirmedTimestampUtc => DateTimeOffset.FromUnixTimeSeconds(ConfirmedTimestampUtc).UtcDateTime.ToString("o");

        [JsonProperty("barIndex")]
        public int BarIndex { get; set; }

        [JsonProperty("confirmedBarIndex")]
        public int ConfirmedBarIndex { get; set; }

        [JsonProperty("priceLevel")]
        public decimal PriceLevel { get; set; }

        [JsonProperty("priceZone")]
        public PriceZone PriceZone { get; set; }

        [JsonProperty("detectionRule")]
        public string DetectionRule { get; set; }

        [JsonProperty("supportingEvidence")]
        public string SupportingEvidence { get; set; }

        [JsonProperty("supportingCandleTimestamps")]
        public List<long> SupportingCandleTimestamps { get; set; } = new List<long>();

        [JsonProperty("dataQualityStatus")]
        public string DataQualityStatus { get; set; } = "Verified";

        [JsonProperty("isMitigated")]
        public bool IsMitigated { get; set; }

        [JsonProperty("mitigatedTimestampUtc")]
        public long? MitigatedTimestampUtc { get; set; }
    }

    public class MarketStructureConfig
    {
        public int SwingLeftBars { get; set; } = 3;
        public int SwingRightBars { get; set; } = 3;
        public ConfirmationTrigger ConfirmationMode { get; set; } = ConfirmationTrigger.Close;
        public decimal DisplacementAtrMultiplier { get; set; } = 1.8m;
        public int DisplacementAtrPeriod { get; set; } = 14;
        public decimal DisplacementBodyRatio { get; set; } = 0.60m;
        public int OrderBlockLookbackBars { get; set; } = 3;
        public decimal MinFvgSizePips { get; set; } = 1.0m;
        public int MaxActiveOrderBlocks { get; set; } = 10;
        public int MaxActiveFvgs { get; set; } = 15;
        public decimal OteRetracementLower { get; set; } = 0.62m;
        public decimal OteRetracementUpper { get; set; } = 0.79m;
    }

    public class DealingRangeState
    {
        [JsonProperty("symbol")]
        public string Symbol { get; set; }

        [JsonProperty("rangeHigh")]
        public decimal RangeHigh { get; set; }

        [JsonProperty("rangeLow")]
        public decimal RangeLow { get; set; }

        [JsonProperty("equilibrium")]
        public decimal Equilibrium => Math.Round((RangeHigh + RangeLow) / 2m, 5);

        [JsonProperty("rangeHighTimestampUtc")]
        public long RangeHighTimestampUtc { get; set; }

        [JsonProperty("rangeLowTimestampUtc")]
        public long RangeLowTimestampUtc { get; set; }

        [JsonProperty("currentPrice")]
        public decimal CurrentPrice { get; set; }

        [JsonProperty("currentZone")]
        public string CurrentZone // Premium, Discount, Equilibrium
        {
            get
            {
                if (RangeHigh <= RangeLow) return "Undefined";
                if (CurrentPrice > Equilibrium) return "Premium";
                if (CurrentPrice < Equilibrium) return "Discount";
                return "Equilibrium";
            }
        }

        [JsonProperty("rangePercent")]
        public decimal RangePercent
        {
            get
            {
                if (RangeHigh <= RangeLow) return 50m;
                decimal span = RangeHigh - RangeLow;
                return Math.Round(((CurrentPrice - RangeLow) / span) * 100m, 2);
            }
        }

        [JsonProperty("optimalTradeEntryZone")]
        public PriceZone OptimalTradeEntryZone // 62% to 79% retracement
        {
            get
            {
                decimal span = RangeHigh - RangeLow;
                decimal ote62 = RangeHigh - (span * 0.62m);
                decimal ote79 = RangeHigh - (span * 0.79m);
                return new PriceZone(ote62, ote79);
            }
        }
    }

    public class MultiTimeframeAlignment
    {
        [JsonProperty("htfTimeframe")]
        public string HtfTimeframe { get; set; }

        [JsonProperty("htfBias")]
        public StructureDirection HtfBias { get; set; }

        [JsonProperty("ltfTimeframe")]
        public string LtfTimeframe { get; set; }

        [JsonProperty("ltfTrend")]
        public StructureDirection LtfTrend { get; set; }

        [JsonProperty("isAligned")]
        public bool IsAligned => HtfBias != StructureDirection.Neutral && HtfBias == LtfTrend;

        [JsonProperty("alignmentSummary")]
        public string AlignmentSummary { get; set; }
    }

    public class MarketStructureAnalysisResult
    {
        [JsonProperty("symbol")]
        public string Symbol { get; set; }

        [JsonProperty("timeframe")]
        public string Timeframe { get; set; }

        [JsonProperty("totalBarsAnalyzed")]
        public int TotalBarsAnalyzed { get; set; }

        [JsonProperty("currentBias")]
        public StructureDirection CurrentBias { get; set; } = StructureDirection.Neutral;

        [JsonProperty("dealingRange")]
        public DealingRangeState DealingRange { get; set; }

        [JsonProperty("events")]
        public List<SmcEventEvidence> Events { get; set; } = new List<SmcEventEvidence>();

        [JsonProperty("activeOrderBlocks")]
        public List<SmcEventEvidence> ActiveOrderBlocks { get; set; } = new List<SmcEventEvidence>();

        [JsonProperty("activeFairValueGaps")]
        public List<SmcEventEvidence> ActiveFairValueGaps { get; set; } = new List<SmcEventEvidence>();

        [JsonProperty("liquidityPools")]
        public List<SmcEventEvidence> LiquidityPools { get; set; } = new List<SmcEventEvidence>();

        [JsonProperty("mtfAlignment")]
        public MultiTimeframeAlignment MtfAlignment { get; set; }

        [JsonProperty("generatedAtUtc")]
        public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
