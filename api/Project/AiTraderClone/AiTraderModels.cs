using System;
using System.Collections.Generic;

namespace Project.AiTraderClone
{
    public class AiTelemetrySnapshotDto
    {
        public int TotalAiCalls { get; set; }
        public int CacheHits { get; set; }
        public int MarketSnapshotCacheHits { get; set; }
        public long EstimatedPromptTokens { get; set; }
        public long EstimatedCompletionTokens { get; set; }
        public long EstimatedTokensSavedByCache { get; set; }
    }

    public class ExecutionSafetyStatusDto
    {
        public bool IsExecutionProhibited { get; set; } = ExecutionGuard.IsExecutionProhibited;
        public bool IsBrokerReadOnly { get; set; } = true;
        public bool AutoOrderPlacementEnabled { get; set; } = false;
        public bool AutoStrategyModificationEnabled { get; set; } = false;
        public string PolicyStatement { get; set; } = ExecutionGuard.PolicyStatement;
        public string ActiveAiProvider { get; set; } = "Gemini + DeterministicQuant";
        public AiTelemetrySnapshotDto TokenTelemetry { get; set; } = new AiTelemetrySnapshotDto();
        public DateTime CheckedAtUtc { get; set; } = DateTime.UtcNow;
    }

    // =========================================================================
    // MODULE 1: PERSONAL TRADING BRAIN
    // =========================================================================

    public class PersonalMistakeStatDto
    {
        public string Tag { get; set; }
        public int Occurrences { get; set; }
        public decimal TotalPnlImpact { get; set; }
        public decimal PercentOfLosses { get; set; }
        public string RemediationAdvice { get; set; }
    }

    public class PersonalSetupStatDto
    {
        public string SetupName { get; set; }
        public int? StrategyId { get; set; }
        public int TradeCount { get; set; }
        public int Wins { get; set; }
        public int Losses { get; set; }
        public int Breakevens { get; set; }
        public decimal WinRate { get; set; }
        public decimal NetProfit { get; set; }
        public decimal ProfitFactor { get; set; }
        public decimal AverageRMultiple { get; set; }
        public decimal Expectancy { get; set; }
        public decimal MaxDrawdownPercent { get; set; }
        public bool IsEdgePositive { get; set; }
    }

    public class PersonalSessionStatDto
    {
        public string SessionName { get; set; }
        public int TradeCount { get; set; }
        public int Wins { get; set; }
        public int Losses { get; set; }
        public decimal WinRate { get; set; }
        public decimal NetProfit { get; set; }
        public decimal ProfitFactor { get; set; }
        public decimal AverageRMultiple { get; set; }
    }

    public class PersonalInstrumentStatDto
    {
        public string Symbol { get; set; }
        public int TradeCount { get; set; }
        public int Wins { get; set; }
        public decimal WinRate { get; set; }
        public decimal NetProfit { get; set; }
        public decimal BuyWinRate { get; set; }
        public decimal SellWinRate { get; set; }
        public decimal BuyNetProfit { get; set; }
        public decimal SellNetProfit { get; set; }
        public decimal AverageRMultiple { get; set; }
    }

    public class PersonalRiskBehaviorDto
    {
        public decimal StopLossUsageRatePercent { get; set; }
        public decimal TakeProfitUsageRatePercent { get; set; }
        public decimal AverageRiskRewardPlanned { get; set; }
        public decimal AverageRealizedRMultiple { get; set; }
        public decimal AverageLotSize { get; set; }
        public decimal MaxLotSize { get; set; }
        public int OvertradingDaysCount { get; set; }
        public int RevengeTradeCount { get; set; }
        public int ExcessiveLossTradesCount { get; set; }
        public int MaxConsecutiveLosses { get; set; }
        public int CurrentStreak { get; set; } // positive = wins, negative = losses
        public string RiskAppetiteClassification { get; set; } // Conservative, Balanced, Aggressive, Erratic
        public int RiskDisciplineScore { get; set; } // 0 - 100
    }

    public class PersonalTradingDnaDto
    {
        public decimal AverageWinningHoldMinutes { get; set; }
        public decimal AverageLosingHoldMinutes { get; set; }
        public List<string> MostProfitableConditions { get; set; } = new List<string>();
        public List<string> MostCommonLosingConditions { get; set; } = new List<string>();
        public List<string> BestTradingSessions { get; set; } = new List<string>();
        public List<string> PreferredTimeframes { get; set; } = new List<string>();
        public List<string> MostReliableEntryConfirmations { get; set; } = new List<string>();
        public List<string> RecurringDisciplineViolations { get; set; } = new List<string>();
        public List<string> HistoricalRiskRewardTendencies { get; set; } = new List<string>();
        public List<string> EntryExitPatterns { get; set; } = new List<string>();
        public List<string> ObservedFacts { get; set; } = new List<string>();
        public List<string> AiHypotheses { get; set; } = new List<string>();
        public DateTime CalibratedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class PersonalTradingProfileDto
    {
        public int CallerId { get; set; }
        public int TotalClosedTradesAnalyzed { get; set; }
        public int OpenPositionsCount { get; set; }
        public int StrategiesDefinedCount { get; set; }
        public int JournalNotesCount { get; set; }
        public int ReflectionsCount { get; set; }
        public decimal OverallWinRate { get; set; }
        public decimal TotalNetProfit { get; set; }
        public decimal ProfitFactor { get; set; }
        public decimal ExpectancyPerTrade { get; set; }
        public decimal AverageHoldingMinutes { get; set; }
        public string PreferredDirection { get; set; } // LONG, SHORT, BALANCED, INSUFFICIENT_DATA
        public string PreferredSession { get; set; }
        public string WeakestSession { get; set; }
        public string PreferredInstrument { get; set; }
        public string BestSetupName { get; set; }
        public string WeakestSetupName { get; set; }
        public string LearningMaturityLevel { get; set; } // ColdStart, Emerging, Calibrated, DeeplyTrained
        public int LearningProgressPercent { get; set; }
        public List<PersonalSetupStatDto> SetupStats { get; set; } = new List<PersonalSetupStatDto>();
        public List<PersonalSessionStatDto> SessionStats { get; set; } = new List<PersonalSessionStatDto>();
        public List<PersonalInstrumentStatDto> InstrumentStats { get; set; } = new List<PersonalInstrumentStatDto>();
        public List<PersonalMistakeStatDto> RecurringMistakes { get; set; } = new List<PersonalMistakeStatDto>();
        public PersonalRiskBehaviorDto RiskBehavior { get; set; } = new PersonalRiskBehaviorDto();
        public PersonalTradingDnaDto TradingDna { get; set; } = new PersonalTradingDnaDto();
        public List<string> LearnedStrengths { get; set; } = new List<string>();
        public List<string> LearnedWeaknesses { get; set; } = new List<string>();
        public List<string> FeedbackHighlights { get; set; } = new List<string>();
        public string SummaryNarrative { get; set; }
        public DateTime ProfileUpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    // =========================================================================
    // MODULE 2 & 3: INDEPENDENT MARKET INTELLIGENCE & AI CHART ANALYST
    // =========================================================================

    public class SmcKeyZoneDto
    {
        public string ZoneType { get; set; } // BOS, CHOCH, FVG, ORDER_BLOCK, BSL, SSL, SWEEP
        public string Direction { get; set; } // BULLISH, BEARISH, NEUTRAL
        public decimal PriceHigh { get; set; }
        public decimal PriceLow { get; set; }
        public decimal Midpoint { get; set; }
        public long EventTimestampUtc { get; set; }
        public bool IsMitigated { get; set; }
        public string Explanation { get; set; }
    }

    public class NarrativeEventStepDto
    {
        public int StepOrder { get; set; }
        public string Timeframe { get; set; }
        public string EventType { get; set; }
        public decimal PriceLevel { get; set; }
        public long EventTimestampUtc { get; set; }
        public string IsoTimestampUtc { get; set; }
        public string Description { get; set; }
    }

    public class IndependentMarketAnalysisDto
    {
        public string Symbol { get; set; }
        public string Timeframe { get; set; }
        public string HigherTimeframe { get; set; }
        public decimal CurrentPrice { get; set; }
        public bool HasSufficientData { get; set; }
        public string InsufficientDataReason { get; set; }
        public int BarsAnalyzed { get; set; }
        public int HtfBarsAnalyzed { get; set; }
        public long LatestLtfTimestampUtc { get; set; }
        public long LatestHtfTimestampUtc { get; set; }
        public string HigherTimeframeBias { get; set; } // BULLISH, BEARISH, NEUTRAL, INSUFFICIENT_DATA
        public string LowerTimeframeBias { get; set; } // BULLISH, BEARISH, NEUTRAL, INSUFFICIENT_DATA
        public bool IsHtfLtfAligned { get; set; }
        public string IndependentMarketBias { get; set; } // BULLISH, BEARISH, NEUTRAL, INSUFFICIENT_DATA
        public string MarketStructureSummary { get; set; }
        public string ChronologicalNarrative { get; set; }
        public List<NarrativeEventStepDto> MarketNarrativeSteps { get; set; } = new List<NarrativeEventStepDto>();
        public string MarketRegime { get; set; } // TRENDING_BULL, TRENDING_BEAR, RANGING, EXPANSION, COMPRESSION, INSUFFICIENT_DATA
        public string DealingRangeZone { get; set; } // PREMIUM, DISCOUNT, EQUILIBRIUM, UNDEFINED
        public decimal DealingRangePercent { get; set; }
        public decimal DealingRangeHigh { get; set; }
        public decimal DealingRangeLow { get; set; }
        public string LiquidityCondition { get; set; }
        public string ActiveTradingSession { get; set; }
        public decimal? Atr14 { get; set; }
        public decimal? Ema20 { get; set; }
        public decimal? Ema50 { get; set; }
        public decimal? Rsi14 { get; set; }
        public decimal? AvgVolumeRatio { get; set; }
        public string OpportunityDirection { get; set; } // BUY, SELL, NONE
        public int TechnicalConfluenceScore { get; set; }
        public bool FromSnapshotCache { get; set; }
        public string DataSource { get; set; } // DeltaExchangeLive, MT5LiveTick, UnifiedDatabase, TwelveData, ClientChartSeries, Unavailable
        public bool IsDataStale { get; set; }
        public long LastCandleAgeSeconds { get; set; }
        public string DataFreshnessGrade { get; set; } // LIVE, ACCEPTABLE, STALE, MISSING
        public string SetupClassification { get; set; } // VALID, WAIT, INVALID
        public decimal? PotentialEntryPrice { get; set; }
        public decimal? InvalidationLevel { get; set; }
        public List<string> ScannerReasons { get; set; } = new List<string>();
        public List<string> MissingConfirmations { get; set; } = new List<string>();
        public List<SmcKeyZoneDto> KeyZones { get; set; } = new List<SmcKeyZoneDto>();
        public List<string> Evidence { get; set; } = new List<string>();
        public List<string> Warnings { get; set; } = new List<string>();
        public DateTime AnalyzedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class MarketScanResultDto
    {
        public int InstrumentsScanned { get; set; }
        public List<IndependentMarketAnalysisDto> Opportunities { get; set; } = new List<IndependentMarketAnalysisDto>();
        public DateTime ScannedAtUtc { get; set; } = DateTime.UtcNow;
    }

    // =========================================================================
    // MODULE 4 & 5: SETUP VALIDATOR (SECTION 5 RESPONSE FORMAT) & RISK ENGINE
    // =========================================================================

    public class DecisionRiskEvaluationDto
    {
        public string Symbol { get; set; }
        public string Direction { get; set; }
        public decimal? EntryPrice { get; set; }
        public decimal? StopLoss { get; set; }
        public decimal? TakeProfit { get; set; }
        public decimal StopLossDistance { get; set; }
        public decimal TakeProfitDistance { get; set; }
        public decimal? PlannedRiskReward { get; set; }
        public decimal AccountBalance { get; set; }
        public decimal RequestedRiskPercent { get; set; }
        public decimal EstimatedPositionRiskAmount { get; set; }
        public decimal RecommendedLots { get; set; }
        public bool IsPoorRiskReward { get; set; }
        public bool IsOvertradingRisk { get; set; }
        public bool IsRevengeTradingRisk { get; set; }
        public int TradesTodayCount { get; set; }
        public int RecentConsecutiveLosses { get; set; }
        public int RiskScore { get; set; } // 0 - 100 (higher = safer)
        public List<string> RiskWarnings { get; set; } = new List<string>();
        public List<string> Suggestions { get; set; } = new List<string>();
    }

    public class SetupSimilarityQueryDto
    {
        public string Symbol { get; set; }
        public string Direction { get; set; }
        public string SetupName { get; set; }
        public string SessionName { get; set; }
        public string Timeframe { get; set; }
        public string HtfBias { get; set; }
        public string LiquidityContext { get; set; }
        public string EntryConfirmation { get; set; }
        public string MarketRegime { get; set; }
    }

    public class SimilarSetupCaseDto
    {
        public string CaseSource { get; set; } // PERSONAL_JOURNAL or ANALYZED_LOG
        public int? TradeId { get; set; }
        public string Symbol { get; set; }
        public string Direction { get; set; }
        public string SetupName { get; set; }
        public string SessionName { get; set; }
        public DateTime TimestampUtc { get; set; }
        public decimal NetProfit { get; set; }
        public decimal? RealizedRMultiple { get; set; }
        public int SimilarityScore { get; set; } // 0 - 100
        public List<string> MatchedConditions { get; set; } = new List<string>();
        public List<string> DifferingConditions { get; set; } = new List<string>();
    }

    public class SimilarHistoricalSetupsReportDto
    {
        public string DataSourceLabel { get; set; } = "PERSONAL_JOURNAL";
        public int SimilarCasesCount { get; set; }
        public int WinsCount { get; set; }
        public int LossesCount { get; set; }
        public decimal HistoricalWinRate { get; set; }
        public decimal AverageRealizedR { get; set; }
        public decimal Expectancy { get; set; }
        public int WorstLosingStreak { get; set; }
        public string SampleSufficiencyLabel { get; set; } // INSUFFICIENT_SAMPLE, SMALL_SAMPLE, MODERATE_SAMPLE, STATISTICALLY_INFORMATIVE
        public bool IsStatisticallySignificant { get; set; }
        public string ConfidenceLimitations { get; set; }
        public List<SimilarSetupCaseDto> SimilarCases { get; set; } = new List<SimilarSetupCaseDto>();
        public DateTime ComputedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class UnifiedDecisionReportDto
    {
        public string FinalDecision { get; set; } // VALID, INVALID, WAIT
        public string GateReason { get; set; }
        public List<string> SupportsSetup { get; set; } = new List<string>();
        public List<string> ContradictsSetup { get; set; } = new List<string>();
        public List<string> MissingConfirmations { get; set; } = new List<string>();
        public List<string> InvalidationTriggers { get; set; } = new List<string>();
        public string HistoricalEvidenceSummary { get; set; }
        public List<string> RiskWarnings { get; set; } = new List<string>();
        public Dictionary<string, string> DataTimestamps { get; set; } = new Dictionary<string, string>();
    }

    public class AiStructuredSetupAnalysisDto
    {
        public string AnalysisId { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 16);
        public string Instrument { get; set; }
        public string CurrentTimeframe { get; set; }
        public string HigherTimeframe { get; set; }
        public string HigherTimeframeBias { get; set; }
        public string MarketStructure { get; set; }
        public string ChronologicalNarrative { get; set; }
        public string LiquidityConditions { get; set; }
        public string IdentifiedSetup { get; set; }
        public string Direction { get; set; } // BUY, SELL, WAIT
        public string EntryZone { get; set; }
        public decimal? EntryZoneLow { get; set; }
        public decimal? EntryZoneHigh { get; set; }
        public decimal? SuggestedEntry { get; set; }
        public string StopLossZone { get; set; }
        public decimal? SuggestedStopLoss { get; set; }
        public List<decimal> TargetZones { get; set; } = new List<decimal>();
        public decimal? PlannedRiskReward { get; set; }
        public string PersonalStrategyCompatibility { get; set; }
        public int PersonalCompatibilityScore { get; set; }
        public string IndependentMarketBias { get; set; }
        public string BrainVsMarketAlignment { get; set; } // ALIGNED, CONFLICTING, INSUFFICIENT_DATA
        public HistoricalSetupStatDto HistoricalSetupStatistics { get; set; }
        public SimilarHistoricalSetupsReportDto SimilarHistoricalSetups { get; set; }
        public UnifiedDecisionReportDto UnifiedDecision { get; set; }
        public List<string> RiskWarnings { get; set; } = new List<string>();
        public List<string> MissingConfirmations { get; set; } = new List<string>();
        public List<string> SatisfiedConfirmations { get; set; } = new List<string>();
        public string FinalVerdict { get; set; } // Valid, Invalid, Wait
        public int Confidence { get; set; } // 0 - 100
        public string Explanation { get; set; }
        public List<string> SupportingEvidence { get; set; } = new List<string>();
        public bool HasSufficientData { get; set; }
        public string ProviderUsed { get; set; }
        public decimal? InvalidationLevel { get; set; }
        public string DataSource { get; set; }
        public bool IsDataStale { get; set; }
        public long LastCandleAgeSeconds { get; set; }
        public string DataFreshnessGrade { get; set; }
        public DecisionRiskEvaluationDto RiskEvaluation { get; set; }
        public IndependentMarketAnalysisDto MarketIntelligence { get; set; }
        public string ReadOnlyNotice { get; set; } = ExecutionGuard.PolicyStatement;
        public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
    }

    // =========================================================================
    // MODULE 6: STRATEGY GUARDIAN & TRADE MONITOR
    // =========================================================================

    public class GuardianTradeAlertDto
    {
        public string AlertId { get; set; }
        public string Source { get; set; } // DeltaExchange, MT5, Journal
        public string Symbol { get; set; }
        public string Direction { get; set; }
        public decimal EntryPrice { get; set; }
        public decimal CurrentPrice { get; set; }
        public decimal? StopLoss { get; set; }
        public decimal? TakeProfit { get; set; }
        public decimal UnrealizedPnl { get; set; }
        public decimal? CurrentRMultiple { get; set; }
        public decimal? InvalidationLevel { get; set; }
        public string DataSource { get; set; }
        public long? MarketTimestampUtc { get; set; }
        public string HealthStatus { get; set; } // HEALTHY, CAUTION, INVALIDATION_RISK, CRITICAL
        public bool StrategyInvalidated { get; set; }
        public bool StructureShiftDetected { get; set; }
        public bool LiquidityExitRiskDetected { get; set; }
        public string SuggestedAction { get; set; } // HOLD, TIGHTEN_SL, PARTIAL_PROFIT, REVIEW_EXIT (advisory only)
        public List<string> Warnings { get; set; } = new List<string>();
        public List<string> SupportingEvidence { get; set; } = new List<string>();
        public bool DispatchedInApp { get; set; }
        public bool DispatchedBrowserReady { get; set; }
        public DateTime CheckedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class CompletedTradeAuditDto
    {
        public int TradeId { get; set; }
        public string Symbol { get; set; }
        public string Direction { get; set; }
        public decimal NetProfit { get; set; }
        public decimal? RMultiple { get; set; }
        public int AdherenceScore { get; set; }
        public List<string> AuditFindings { get; set; } = new List<string>();
        public DateTime? CloseTimeUtc { get; set; }
    }

    public class GuardianMonitorReportDto
    {
        public bool IsReadOnly { get; set; } = ExecutionGuard.IsExecutionProhibited;
        public string OverallStatus { get; set; } // SAFE, CAUTION, DANGER
        public int OpenTradesMonitored { get; set; }
        public int InvalidationAlertsCount { get; set; }
        public List<GuardianTradeAlertDto> OpenTradeAlerts { get; set; } = new List<GuardianTradeAlertDto>();
        public List<CompletedTradeAuditDto> RecentCompletedAudits { get; set; } = new List<CompletedTradeAuditDto>();
        public DateTime MonitoredAtUtc { get; set; } = DateTime.UtcNow;
    }

    // =========================================================================
    // MODULE 7 & 11: HISTORICAL SETUP INTELLIGENCE & STRATEGY DISCOVERY
    // =========================================================================

    public class SetupBreakdownSliceDto
    {
        public string SliceName { get; set; }
        public int Trades { get; set; }
        public int Wins { get; set; }
        public decimal WinRate { get; set; }
        public decimal NetProfit { get; set; }
        public decimal Expectancy { get; set; }
    }

    public class HistoricalSetupStatDto
    {
        public string DataSourceLabel { get; set; } // PERSONAL_JOURNAL or BACKTEST_SIMULATION (never mixed)
        public string SetupName { get; set; }
        public int SetupFrequency { get; set; }
        public decimal WinRate { get; set; }
        public decimal AveragePlannedRR { get; set; }
        public decimal AverageRealizedRR { get; set; }
        public decimal PlannedVsRealizedDeltaRR { get; set; }
        public decimal Expectancy { get; set; }
        public decimal NetProfit { get; set; }
        public decimal ProfitFactor { get; set; }
        public decimal MaxDrawdownPercent { get; set; }
        public int MaxLosingStreak { get; set; }
        public int CurrentLosingStreak { get; set; }
        public int SimilarityPercent { get; set; }
        public string BestSession { get; set; }
        public string BestTimeframe { get; set; }
        public string BestRegime { get; set; }
        public List<SetupBreakdownSliceDto> SessionPerformance { get; set; } = new List<SetupBreakdownSliceDto>();
        public List<SetupBreakdownSliceDto> TimeframePerformance { get; set; } = new List<SetupBreakdownSliceDto>();
        public List<SetupBreakdownSliceDto> MarketRegimePerformance { get; set; } = new List<SetupBreakdownSliceDto>();
        public bool HasSufficientData { get; set; }
    }

    public class HistoricalSetupIntelligenceReportDto
    {
        public List<HistoricalSetupStatDto> PersonalJournalSetups { get; set; } = new List<HistoricalSetupStatDto>();
        public List<HistoricalSetupStatDto> BacktestSetups { get; set; } = new List<HistoricalSetupStatDto>();
        public string SeparationNotice { get; set; } = "Personal Journal executions and Historical Backtest simulations are reported separately and never mixed.";
        public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class StrategyImprovementSuggestionDto
    {
        public int? StrategyId { get; set; }
        public string StrategyName { get; set; }
        public string SuggestionCategory { get; set; } // FILTER, RISK, TIMING, EXIT, REGIME
        public string CurrentObservation { get; set; }
        public string ProposedImprovement { get; set; }
        public string ExpectedImpact { get; set; }
        public int SupportingSampleSize { get; set; }
        public bool RequiresExplicitUserApproval { get; set; } = true;
    }

    public class DiscoveredConditionComboDto
    {
        public string DataSourceLabel { get; set; } // PERSONAL_JOURNAL or BACKTEST_SIMULATION
        public string Symbol { get; set; }
        public string SessionName { get; set; }
        public string Direction { get; set; }
        public string SetupName { get; set; }
        public int SampleTrades { get; set; }
        public decimal WinRate { get; set; }
        public decimal Expectancy { get; set; }
        public decimal NetProfit { get; set; }
        public string Classification { get; set; } // HIGH_EDGE, WEAK_LEAK
    }

    public class StrategyDiscoveryReportDto
    {
        public bool AutoStrategyModificationAllowed { get; set; } = false;
        public List<DiscoveredConditionComboDto> RecurringProfitableSetups { get; set; } = new List<DiscoveredConditionComboDto>();
        public List<DiscoveredConditionComboDto> PoorPerformingSetups { get; set; } = new List<DiscoveredConditionComboDto>();
        public List<StrategyImprovementSuggestionDto> ImprovementSuggestions { get; set; } = new List<StrategyImprovementSuggestionDto>();
        public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
    }

    // =========================================================================
    // MODULE 8, 9 & 10: LEARNING DASHBOARD, AI TRADING MEMORY, DECISION COMPARISON
    // =========================================================================

    public class AiMemoryFeedbackEntryDto
    {
        public string EntryId { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 12);
        public string Category { get; set; } // PREFERENCE, MISTAKE, FEEDBACK, DECISION, RULE_NOTE
        public string Symbol { get; set; }
        public string Timeframe { get; set; }
        public string Title { get; set; }
        public string Notes { get; set; }
        public string OutcomeTag { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class DecisionComparisonItemDto
    {
        public string ComparisonId { get; set; }
        public int? TradeId { get; set; }
        public string AnalysisId { get; set; }
        public string Symbol { get; set; }
        public string Timeframe { get; set; }
        public DateTime DecisionTimeUtc { get; set; }
        public string ActualDecision { get; set; }
        public string PersonalBrainRecommendation { get; set; }
        public string IndependentMarketBias { get; set; }
        public string ActualOutcome { get; set; }
        public decimal? RealizedNetProfit { get; set; }
        public decimal? RealizedRMultiple { get; set; }
        public string AgreementStatus { get; set; } // FULL_AGREEMENT, PARTIAL_AGREEMENT, DIVERGENT
        public string AgreementRationale { get; set; }
        public bool? WasOutcomeAlignedWithAi { get; set; }
    }

    public class OutcomeAttributionDto
    {
        public string AttributionId { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 12);
        public string AnalysisId { get; set; }
        public int? TradeId { get; set; }
        public string Symbol { get; set; }
        public string OriginalVerdict { get; set; }
        public string OriginalMarketBias { get; set; }
        public string ActualOutcome { get; set; }
        public decimal? RealizedNetProfit { get; set; }
        public decimal? RealizedRMultiple { get; set; }
        public List<string> CorrectAssumptions { get; set; } = new List<string>();
        public List<string> IncorrectAssumptions { get; set; } = new List<string>();
        public string StrategyAdherenceRating { get; set; } // HIGH, MODERATE, LOW
        public List<string> ExecutionMistakesObserved { get; set; } = new List<string>();
        public string DerivedInsight { get; set; }
        public DateTime RecordedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class LearningVersionEntryDto
    {
        public int VersionNumber { get; set; }
        public DateTime RecordedAtUtc { get; set; } = DateTime.UtcNow;
        public int ClosedTradesSampled { get; set; }
        public decimal WinRate { get; set; }
        public decimal Expectancy { get; set; }
        public int RiskDisciplineScore { get; set; }
        public string TriggerEvent { get; set; } // BRAIN_CALIBRATION, OUTCOME_ATTRIBUTION, FEEDBACK
        public string KeyInsight { get; set; }
    }

    public class AiTradingMemorySnapshotDto
    {
        public int CallerId { get; set; }
        public PersonalTradingProfileDto LatestBrainProfile { get; set; }
        public List<string> StrategyVersionSummaries { get; set; } = new List<string>();
        public List<AiMemoryFeedbackEntryDto> FeedbackAndMistakes { get; set; } = new List<AiMemoryFeedbackEntryDto>();
        public List<AiStructuredSetupAnalysisDto> RecentSetupAnalyses { get; set; } = new List<AiStructuredSetupAnalysisDto>();
        public List<DecisionComparisonItemDto> DecisionComparisons { get; set; } = new List<DecisionComparisonItemDto>();
        public List<OutcomeAttributionDto> OutcomeAttributions { get; set; } = new List<OutcomeAttributionDto>();
        public List<LearningVersionEntryDto> LearningHistory { get; set; } = new List<LearningVersionEntryDto>();
        public List<LiveAiAlertEventDto> AlertHistory { get; set; } = new List<LiveAiAlertEventDto>();
        public DateTime LastUpdatedUtc { get; set; } = DateTime.UtcNow;
    }

    // =========================================================================
    // PHASE 10: LIVE AI TRADING INTELLIGENCE & PERSISTENT ALERT EVENTS
    // =========================================================================

    public class LiveAiAlertEventDto
    {
        public string AlertId { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 12);
        public string AlertType { get; set; } // STRUCTURE_CHANGE, SETUP_VALIDATED, SETUP_INVALIDATED, STRATEGY_VIOLATION, RISK_WARNING, MISSING_STOP_LOSS, STALE_FEED
        public string Severity { get; set; } // INFO, WARNING, CRITICAL
        public string Symbol { get; set; }
        public string Timeframe { get; set; }
        public decimal TriggerPrice { get; set; }
        public string ConditionFingerprint { get; set; }
        public string Message { get; set; }
        public bool WasDeduplicated { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class LiveAiIntelligenceSnapshotDto
    {
        public bool IsReadOnly { get; set; } = ExecutionGuard.IsExecutionProhibited;
        public string ActiveSymbol { get; set; }
        public string ActiveTimeframe { get; set; }
        public ExecutionSafetyStatusDto SafetyStatus { get; set; }
        public MarketScanResultDto LiveScanner { get; set; }
        public AiStructuredSetupAnalysisDto CurrentUnifiedAnalysis { get; set; }
        public GuardianMonitorReportDto OpenTradeIntelligence { get; set; }
        public List<LiveAiAlertEventDto> AlertHistory { get; set; } = new List<LiveAiAlertEventDto>();
        public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class PeriodComparisonDeltaDto
    {
        public string CurrentLabel { get; set; }
        public string PriorLabel { get; set; }
        public int CurrentTrades { get; set; }
        public int PriorTrades { get; set; }
        public decimal CurrentWinRate { get; set; }
        public decimal PriorWinRate { get; set; }
        public decimal CurrentNetProfit { get; set; }
        public decimal PriorNetProfit { get; set; }
        public decimal ProfitDelta { get; set; }
        public decimal WinRateDelta { get; set; }
    }

    public class LearningDashboardDto
    {
        public PersonalTradingProfileDto PersonalBrain { get; set; }
        public int RiskManagementScore { get; set; }
        public int DisciplineScore { get; set; }
        public int ConsistencyScore { get; set; }
        public int MemoryEntriesCount { get; set; }
        public int RecordedAnalysesCount { get; set; }
        public List<string> TradingStrengths { get; set; } = new List<string>();
        public List<string> CommonMistakes { get; set; } = new List<string>();
        public List<HistoricalSetupStatDto> BestPerformingSetups { get; set; } = new List<HistoricalSetupStatDto>();
        public List<HistoricalSetupStatDto> WeakPerformingSetups { get; set; } = new List<HistoricalSetupStatDto>();
        public List<SetupBreakdownSliceDto> SessionPerformance { get; set; } = new List<SetupBreakdownSliceDto>();
        public List<SetupBreakdownSliceDto> TimeframePerformance { get; set; } = new List<SetupBreakdownSliceDto>();
        public List<SetupBreakdownSliceDto> MarketRegimePerformance { get; set; } = new List<SetupBreakdownSliceDto>();
        public PeriodComparisonDeltaDto HistoricalComparison { get; set; }
        public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
