using System;
using System.Collections.Generic;

namespace Project
{
    // =========================================================================
    // 1. AI CHART TERMINAL CONTRACTS (Sections 4 & 9)
    // =========================================================================

    public class CandleContextDto
    {
        public long Time { get; set; }
        public decimal Open { get; set; }
        public decimal High { get; set; }
        public decimal Low { get; set; }
        public decimal Close { get; set; }
        public decimal? Volume { get; set; }
    }

    public class ChartIndicatorsDto
    {
        public decimal? Ema9 { get; set; }
        public decimal? Ema20 { get; set; }
        public decimal? Ema50 { get; set; }
        public decimal? Ema200 { get; set; }
        public decimal? Rsi14 { get; set; }
        public decimal? Macd { get; set; }
        public decimal? MacdSignal { get; set; }
        public decimal? MacdHist { get; set; }
        public decimal? Atr14 { get; set; }
    }

    public class AiChartAnalysisRequestDto
    {
        public string Symbol { get; set; } = "BTCUSDT";
        public string Timeframe { get; set; } = "15m";
        public decimal CurrentPrice { get; set; }
        public List<CandleContextDto> Candles { get; set; } = new List<CandleContextDto>();
        public ChartIndicatorsDto Indicators { get; set; } = new ChartIndicatorsDto();
        public string ActiveStrategyName { get; set; }
        public string ActiveStrategyRules { get; set; }
    }

    public class SmcStructureDto
    {
        public string StructureType { get; set; } // BOS, CHoCH, SWING_HIGH, SWING_LOW, LIQUIDITY_SWEEP, ORDER_BLOCK, FVG
        public string Direction { get; set; } // BULLISH, BEARISH, NEUTRAL
        public decimal PriceLevel { get; set; }
        public decimal? PriceLevelHigh { get; set; }
        public decimal? PriceLevelLow { get; set; }
        public string Description { get; set; }
        public bool IsConfirmed { get; set; }
    }

    public class AiChartAnalysisResponseDto
    {
        public string Summary { get; set; }
        public string Symbol { get; set; }
        public string Timeframe { get; set; }
        public string MarketBias { get; set; } // Bullish, Bearish, Neutral
        public string MarketRegime { get; set; } // Trending, Ranging, Expanding, Compressing
        public string TrendStrength { get; set; } // Strong, Moderate, Weak
        public string VolatilityContext { get; set; }
        public List<string> BullishEvidence { get; set; } = new List<string>();
        public List<string> BearishEvidence { get; set; } = new List<string>();
        public List<SmcStructureDto> MarketStructure { get; set; } = new List<SmcStructureDto>();
        public List<string> MatchedConditions { get; set; } = new List<string>();
        public List<string> MissingConditions { get; set; } = new List<string>();
        public List<string> Invalidation { get; set; } = new List<string>();
        public List<string> RiskWarnings { get; set; } = new List<string>();
        public List<string> Limitations { get; set; } = new List<string>();
        public DateTime? DataTimestamp { get; set; } = DateTime.UtcNow;
        public string Model { get; set; }
        public bool IsFallbackModelUsed { get; set; }
        public long ExecutionTimeMs { get; set; }
    }

    public class AiChartQuestionRequestDto
    {
        public string Question { get; set; }
        public string Symbol { get; set; } = "BTCUSDT";
        public string Timeframe { get; set; } = "15m";
        public decimal CurrentPrice { get; set; }
        public List<CandleContextDto> Candles { get; set; } = new List<CandleContextDto>();
        public ChartIndicatorsDto Indicators { get; set; } = new ChartIndicatorsDto();
        public string ActiveStrategyName { get; set; }
    }

    public class AiChartQuestionResponseDto
    {
        public string Question { get; set; }
        public string Answer { get; set; }
        public string MarketStructureSummary { get; set; }
        public List<string> SpecificEvidence { get; set; } = new List<string>();
        public List<decimal> KeyPriceLevels { get; set; } = new List<decimal>();
        public string InvalidationLevel { get; set; }
        public string Model { get; set; }
        public DateTime AnsweredAtUtc { get; set; } = DateTime.UtcNow;
    }

    // =========================================================================
    // 2. AI STRATEGY RESEARCH CONTRACTS (Section 5)
    // =========================================================================

    public class AiStrategyResearchRequestDto
    {
        public string ActionType { get; set; } // "DRAFT_NEW", "IMPROVE_EXISTING", "COMPARE_VERSIONS"
        public string NaturalLanguageDescription { get; set; }
        public string TargetSymbol { get; set; } = "XAUUSD";
        public string TargetTimeframe { get; set; } = "15m";
        public string ExistingStrategyJson { get; set; }
        public string BacktestMetricsJson { get; set; }
    }

    public class StrategyConditionRuleDto
    {
        public string IndicatorOrPattern { get; set; }
        public string Operator { get; set; } // GreaterThan, LessThan, CrossesAbove, CrossesBelow, InsideZone
        public string Threshold { get; set; }
        public string Description { get; set; }
    }

    public class AiStrategyDraftDto
    {
        public string StrategyName { get; set; }
        public string Description { get; set; }
        public string TargetMarket { get; set; }
        public string PreferredTimeframe { get; set; }
        public decimal TargetRiskRewardRatio { get; set; }
        public decimal RecommendedRiskPercentPerTrade { get; set; }
        public List<StrategyConditionRuleDto> EntryRules { get; set; } = new List<StrategyConditionRuleDto>();
        public List<StrategyConditionRuleDto> ExitRules { get; set; } = new List<StrategyConditionRuleDto>();
        public List<string> SuggestedFilters { get; set; } = new List<string>();
        public List<string> InvalidationCriteria { get; set; } = new List<string>();
        public string PotentialOverfittingWarnings { get; set; }
    }

    public class AiStrategyResearchResponseDto
    {
        public string ActionType { get; set; }
        public string ResearchSummary { get; set; }
        public AiStrategyDraftDto StrategyDraft { get; set; }
        public List<string> RecommendedImprovements { get; set; } = new List<string>();
        public List<string> OverfittingRisks { get; set; } = new List<string>();
        public bool RequiresUserApproval { get; set; } = true;
        public string Model { get; set; }
        public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
    }

    // =========================================================================
    // 3. BACKTEST REPORT AI EXPLANATION CONTRACTS (Section 7)
    // =========================================================================

    public class BacktestDeterministicMetricsDto
    {
        public string StrategyName { get; set; }
        public string Symbol { get; set; }
        public string Timeframe { get; set; }
        public decimal InitialCapital { get; set; }
        public decimal FinalBalance { get; set; }
        public decimal NetProfit { get; set; }
        public decimal ReturnPercent { get; set; }
        public int TotalTrades { get; set; }
        public int WinningTrades { get; set; }
        public int LosingTrades { get; set; }
        public decimal WinRate { get; set; }
        public decimal ProfitFactor { get; set; }
        public decimal Expectancy { get; set; }
        public decimal MaxDrawdownAmount { get; set; }
        public decimal MaxDrawdownPercent { get; set; }
        public decimal AverageRMultiple { get; set; }
        public int MaxConsecutiveLosses { get; set; }
        public decimal LongTradesWinRate { get; set; }
        public decimal ShortTradesWinRate { get; set; }
    }

    public class AiBacktestExplanationRequestDto
    {
        public BacktestDeterministicMetricsDto Metrics { get; set; }
        public string SpecificQuestion { get; set; }
    }

    public class AiBacktestExplanationResponseDto
    {
        public string ExecutiveSummary { get; set; }
        public string EdgeVerdict { get; set; } // StrongEdge, MarginalEdge, Fragile, NoEdge
        public List<string> PerformanceHighlights { get; set; } = new List<string>();
        public List<string> CriticalWeaknesses { get; set; } = new List<string>();
        public string OverfittingRiskAssessment { get; set; } // Low, Moderate, High
        public List<string> OverfittingEvidence { get; set; } = new List<string>();
        public List<string> ActionableOptimizations { get; set; } = new List<string>();
        public string Model { get; set; }
        public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
    }

    // =========================================================================
    // 4. GATEWAY STATUS & HEALTH CONTRACT (Section 14)
    // =========================================================================

    public class AiGatewayStatusDto
    {
        public string Provider { get; set; } = "Google Gemini";
        public string PrimaryModel { get; set; }
        public bool PrimaryModelActive { get; set; }
        public long PrimaryModelLatencyMs { get; set; }
        public string FallbackModel { get; set; }
        public bool FallbackModelActive { get; set; }
        public long FallbackModelLatencyMs { get; set; }
        public bool FallbackEnabled { get; set; }
        public int MaxRetries { get; set; }
        public int RequestTimeoutSeconds { get; set; }
        public bool ApiKeyConfigured { get; set; }
        public DateTime CheckedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
