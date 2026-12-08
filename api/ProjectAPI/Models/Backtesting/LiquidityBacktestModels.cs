using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using ProjectAPI.Models.MarketData;
using ProjectAPI.Models.MarketStructure;
using ProjectAPI.Models.Strategy;

namespace ProjectAPI.Models.Backtesting
{
    public class LiquidityBacktestRequest
    {
        [JsonProperty("strategyId")]
        public int? StrategyId { get; set; }

        [JsonProperty("strategy")]
        public LiquidityStrategyDto Strategy { get; set; }

        [JsonProperty("symbol")]
        public string Symbol { get; set; } = "XAUUSD";

        [JsonProperty("timeframe")]
        public string Timeframe { get; set; } = "M15";

        [JsonProperty("startDateUtc")]
        public DateTime? StartDateUtc { get; set; }

        [JsonProperty("endDateUtc")]
        public DateTime? EndDateUtc { get; set; }

        [JsonProperty("initialCapital")]
        public decimal InitialCapital { get; set; } = 10000m;

        [JsonProperty("riskPercent")]
        public decimal RiskPercent { get; set; } = 1.0m;

        [JsonProperty("spreadPoints")]
        public decimal SpreadPoints { get; set; } = 0.20m;

        [JsonProperty("commissionPerLot")]
        public decimal CommissionPerLot { get; set; } = 3.0m;

        [JsonProperty("slippagePoints")]
        public decimal SlippagePoints { get; set; } = 0.10m;

        [JsonProperty("maxBars")]
        public int MaxBars { get; set; } = 1000;

        [JsonProperty("candles")]
        public List<CanonicalCandle> Candles { get; set; }
    }

    public class BacktestTradeRecord
    {
        [JsonProperty("tradeNumber")]
        public int TradeNumber { get; set; }

        [JsonProperty("direction")]
        public string Direction { get; set; } // "BUY", "SELL"

        [JsonProperty("entryTime")]
        public long EntryTime { get; set; }

        [JsonProperty("entryDate")]
        public string EntryDate { get; set; }

        [JsonProperty("entryPrice")]
        public decimal EntryPrice { get; set; }

        [JsonProperty("exitTime")]
        public long ExitTime { get; set; }

        [JsonProperty("exitDate")]
        public string ExitDate { get; set; }

        [JsonProperty("exitPrice")]
        public decimal ExitPrice { get; set; }

        [JsonProperty("exitReason")]
        public string ExitReason { get; set; } // "TakeProfit", "StopLoss", "EndOfData", "RiskLimit"

        [JsonProperty("stopLoss")]
        public decimal StopLoss { get; set; }

        [JsonProperty("takeProfit")]
        public decimal TakeProfit { get; set; }

        [JsonProperty("lotSize")]
        public decimal LotSize { get; set; }

        [JsonProperty("grossProfit")]
        public decimal GrossProfit { get; set; }

        [JsonProperty("commission")]
        public decimal Commission { get; set; }

        [JsonProperty("netProfit")]
        public decimal NetProfit { get; set; }

        [JsonProperty("runningBalance")]
        public decimal RunningBalance { get; set; }

        [JsonProperty("rMultiple")]
        public decimal RMultiple { get; set; }

        [JsonProperty("durationBars")]
        public int DurationBars { get; set; }

        [JsonProperty("marketRegime")]
        public string MarketRegime { get; set; }

        [JsonProperty("session")]
        public string Session { get; set; }

        [JsonProperty("dayOfWeek")]
        public string DayOfWeek { get; set; }

        [JsonProperty("confluenceScore")]
        public int ConfluenceScore { get; set; }

        [JsonProperty("setupEvidenceSummary")]
        public string SetupEvidenceSummary { get; set; }
    }

    public class EquityCurvePoint
    {
        [JsonProperty("time")]
        public long Time { get; set; }

        [JsonProperty("balance")]
        public decimal Balance { get; set; }

        [JsonProperty("equity")]
        public decimal Equity { get; set; }

        [JsonProperty("drawdownPercent")]
        public decimal DrawdownPercent { get; set; }
    }

    public class DrawdownCurvePoint
    {
        [JsonProperty("time")]
        public long Time { get; set; }

        [JsonProperty("drawdownPercent")]
        public decimal DrawdownPercent { get; set; }
    }

    public class MonthlyPerformance
    {
        [JsonProperty("monthYear")]
        public string MonthYear { get; set; }

        [JsonProperty("tradeCount")]
        public int TradeCount { get; set; }

        [JsonProperty("winningTrades")]
        public int WinningTrades { get; set; }

        [JsonProperty("losingTrades")]
        public int LosingTrades { get; set; }

        [JsonProperty("netProfit")]
        public decimal NetProfit { get; set; }

        [JsonProperty("winRate")]
        public decimal WinRate { get; set; }
    }

    public class WeeklyPerformance
    {
        [JsonProperty("weekLabel")]
        public string WeekLabel { get; set; }

        [JsonProperty("tradeCount")]
        public int TradeCount { get; set; }

        [JsonProperty("netProfit")]
        public decimal NetProfit { get; set; }
    }

    public class DayOfWeekPerformance
    {
        [JsonProperty("day")]
        public string Day { get; set; }

        [JsonProperty("tradeCount")]
        public int TradeCount { get; set; }

        [JsonProperty("netProfit")]
        public decimal NetProfit { get; set; }

        [JsonProperty("winRate")]
        public decimal WinRate { get; set; }
    }

    public class SessionPerformance
    {
        [JsonProperty("session")]
        public string Session { get; set; }

        [JsonProperty("tradeCount")]
        public int TradeCount { get; set; }

        [JsonProperty("netProfit")]
        public decimal NetProfit { get; set; }

        [JsonProperty("winRate")]
        public decimal WinRate { get; set; }
    }

    public class RegimePerformance
    {
        [JsonProperty("regime")]
        public string Regime { get; set; }

        [JsonProperty("tradeCount")]
        public int TradeCount { get; set; }

        [JsonProperty("netProfit")]
        public decimal NetProfit { get; set; }

        [JsonProperty("winRate")]
        public decimal WinRate { get; set; }
    }

    public class DirectionPerformance
    {
        [JsonProperty("buyTrades")]
        public int BuyTrades { get; set; }

        [JsonProperty("buyWinRate")]
        public decimal BuyWinRate { get; set; }

        [JsonProperty("buyNetProfit")]
        public decimal BuyNetProfit { get; set; }

        [JsonProperty("sellTrades")]
        public int SellTrades { get; set; }

        [JsonProperty("sellWinRate")]
        public decimal SellWinRate { get; set; }

        [JsonProperty("sellNetProfit")]
        public decimal SellNetProfit { get; set; }
    }

    public class StrategyReportCard
    {
        [JsonProperty("overallGrade")]
        public string OverallGrade { get; set; } // "A+", "A", "B", "C", "D", "F"

        [JsonProperty("consistencyScore")]
        public int ConsistencyScore { get; set; } // 0 - 100

        [JsonProperty("riskScore")]
        public int RiskScore { get; set; } // 0 - 100

        [JsonProperty("recommendation")]
        public string Recommendation { get; set; }

        [JsonProperty("keyInsights")]
        public List<string> KeyInsights { get; set; } = new List<string>();

        [JsonProperty("riskWarnings")]
        public List<string> RiskWarnings { get; set; } = new List<string>();
    }

    public class ValidationSummary
    {
        [JsonProperty("inSampleNetProfit")]
        public decimal InSampleNetProfit { get; set; }

        [JsonProperty("inSampleWinRate")]
        public decimal InSampleWinRate { get; set; }

        [JsonProperty("inSampleTrades")]
        public int InSampleTrades { get; set; }

        [JsonProperty("outSampleNetProfit")]
        public decimal OutSampleNetProfit { get; set; }

        [JsonProperty("outSampleWinRate")]
        public decimal OutSampleWinRate { get; set; }

        [JsonProperty("outSampleTrades")]
        public int OutSampleTrades { get; set; }

        [JsonProperty("stabilityRatio")]
        public decimal StabilityRatio { get; set; }

        [JsonProperty("sampleSufficiencyVerdict")]
        public string SampleSufficiencyVerdict { get; set; }
    }

    public class LiquidityBacktestSummary
    {
        [JsonProperty("initialCapital")]
        public decimal InitialCapital { get; set; }

        [JsonProperty("finalBalance")]
        public decimal FinalBalance { get; set; }

        [JsonProperty("netProfit")]
        public decimal NetProfit { get; set; }

        [JsonProperty("netProfitPercent")]
        public decimal NetProfitPercent { get; set; }

        [JsonProperty("grossProfit")]
        public decimal GrossProfit { get; set; }

        [JsonProperty("grossLoss")]
        public decimal GrossLoss { get; set; }

        [JsonProperty("totalSetupsDetected")]
        public int TotalSetupsDetected { get; set; }

        [JsonProperty("validatedSetups")]
        public int ValidatedSetups { get; set; }

        [JsonProperty("executableSignals")]
        public int ExecutableSignals { get; set; }

        [JsonProperty("totalTrades")]
        public int TotalTrades { get; set; }

        [JsonProperty("winningTrades")]
        public int WinningTrades { get; set; }

        [JsonProperty("losingTrades")]
        public int LosingTrades { get; set; }

        [JsonProperty("breakevenTrades")]
        public int BreakevenTrades { get; set; }

        [JsonProperty("winRate")]
        public decimal WinRate { get; set; }

        [JsonProperty("lossRate")]
        public decimal LossRate { get; set; }

        [JsonProperty("profitFactor")]
        public decimal ProfitFactor { get; set; }

        [JsonProperty("maxDrawdownAmount")]
        public decimal MaxDrawdownAmount { get; set; }

        [JsonProperty("maxDrawdownPercent")]
        public decimal MaxDrawdownPercent { get; set; }

        [JsonProperty("expectancy")]
        public decimal Expectancy { get; set; }

        [JsonProperty("averageWin")]
        public decimal AverageWin { get; set; }

        [JsonProperty("averageLoss")]
        public decimal AverageLoss { get; set; }

        [JsonProperty("winLossRatio")]
        public decimal WinLossRatio { get; set; }

        [JsonProperty("averageRiskReward")]
        public decimal AverageRiskReward { get; set; }

        [JsonProperty("averageRMultiple")]
        public decimal AverageRMultiple { get; set; }

        [JsonProperty("maxConsecutiveWins")]
        public int MaxConsecutiveWins { get; set; }

        [JsonProperty("maxConsecutiveLosses")]
        public int MaxConsecutiveLosses { get; set; }

        [JsonProperty("sharpeRatio")]
        public decimal SharpeRatio { get; set; }

        [JsonProperty("executionAssumptions")]
        public string ExecutionAssumptions { get; set; } = "Chronological fills on T+1 open (zero lookahead). Conservative conflict resolution (SL prioritized). Spread, commission, and slippage deducted.";
    }

    public class LiquidityBacktestResult
    {
        [JsonProperty("runId")]
        public string RunId { get; set; }

        [JsonProperty("strategyId")]
        public int StrategyId { get; set; }

        [JsonProperty("strategyName")]
        public string StrategyName { get; set; }

        [JsonProperty("symbol")]
        public string Symbol { get; set; }

        [JsonProperty("timeframe")]
        public string Timeframe { get; set; }

        [JsonProperty("candlesTested")]
        public int CandlesTested { get; set; }

        [JsonProperty("startDateUtc")]
        public DateTime StartDateUtc { get; set; }

        [JsonProperty("endDateUtc")]
        public DateTime EndDateUtc { get; set; }

        [JsonProperty("summary")]
        public LiquidityBacktestSummary Summary { get; set; }

        [JsonProperty("trades")]
        public List<BacktestTradeRecord> Trades { get; set; } = new List<BacktestTradeRecord>();

        [JsonProperty("equityCurve")]
        public List<EquityCurvePoint> EquityCurve { get; set; } = new List<EquityCurvePoint>();

        [JsonProperty("drawdownCurve")]
        public List<DrawdownCurvePoint> DrawdownCurve { get; set; } = new List<DrawdownCurvePoint>();

        [JsonProperty("monthlyBreakdown")]
        public List<MonthlyPerformance> MonthlyBreakdown { get; set; } = new List<MonthlyPerformance>();

        [JsonProperty("weeklyBreakdown")]
        public List<WeeklyPerformance> WeeklyBreakdown { get; set; } = new List<WeeklyPerformance>();

        [JsonProperty("dayOfWeekBreakdown")]
        public List<DayOfWeekPerformance> DayOfWeekBreakdown { get; set; } = new List<DayOfWeekPerformance>();

        [JsonProperty("sessionBreakdown")]
        public List<SessionPerformance> SessionBreakdown { get; set; } = new List<SessionPerformance>();

        [JsonProperty("regimeBreakdown")]
        public List<RegimePerformance> RegimeBreakdown { get; set; } = new List<RegimePerformance>();

        [JsonProperty("directionBreakdown")]
        public DirectionPerformance DirectionBreakdown { get; set; } = new DirectionPerformance();

        [JsonProperty("reportCard")]
        public StrategyReportCard ReportCard { get; set; }

        [JsonProperty("validationSummary")]
        public ValidationSummary ValidationSummary { get; set; }
    }
}
