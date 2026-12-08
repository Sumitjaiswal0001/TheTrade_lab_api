using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace ProjectAPI.Models.StrategyAstModel
{
    public class StrategyAst
    {
        [JsonProperty("strategyName")]
        public string StrategyName { get; set; } = "Untitled Strategy";

        [JsonProperty("description")]
        public string Description { get; set; }

        [JsonProperty("symbol")]
        public string Symbol { get; set; } = "XAUUSD";

        [JsonProperty("timeframe")]
        public string Timeframe { get; set; } = "M15";

        [JsonProperty("direction")]
        public string Direction { get; set; } = "LONG"; // LONG, SHORT, BOTH

        [JsonProperty("entryConditions")]
        public List<StrategyConditionNode> EntryConditions { get; set; } = new List<StrategyConditionNode>();

        [JsonProperty("exitConditions")]
        public List<StrategyConditionNode> ExitConditions { get; set; } = new List<StrategyConditionNode>();

        [JsonProperty("stopLossRule")]
        public StopLossConfig StopLossRule { get; set; } = new StopLossConfig();

        [JsonProperty("takeProfitRule")]
        public TakeProfitConfig TakeProfitRule { get; set; } = new TakeProfitConfig();

        [JsonProperty("riskManagement")]
        public RiskManagementConfig RiskManagement { get; set; } = new RiskManagementConfig();

        [JsonProperty("version")]
        public int Version { get; set; } = 1;

        [JsonProperty("createdAtUtc")]
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class StrategyConditionNode
    {
        [JsonProperty("leftOperand")]
        public string LeftOperand { get; set; } // e.g. "Price", "EMA(20)", "RSI(14)"

        [JsonProperty("operator")]
        public string Operator { get; set; } // ">", "<", ">=", "<=", "CROSS_ABOVE", "CROSS_BELOW", "EQUAL"

        [JsonProperty("rightOperand")]
        public string RightOperand { get; set; } // e.g. "EMA(50)", "50", "SwingLow"

        [JsonProperty("logicalOperator")]
        public string LogicalOperator { get; set; } = "AND"; // AND, OR
    }

    public class StopLossConfig
    {
        [JsonProperty("type")]
        public string Type { get; set; } = "ATR_MULTIPLE"; // FIXED_POINTS, SWING_LOW, SWING_HIGH, ATR_MULTIPLE, PERCENT

        [JsonProperty("value")]
        public decimal Value { get; set; } = 1.5m;
    }

    public class TakeProfitConfig
    {
        [JsonProperty("type")]
        public string Type { get; set; } = "RISK_REWARD"; // FIXED_POINTS, RISK_REWARD, ATR_MULTIPLE, PERCENT

        [JsonProperty("value")]
        public decimal Value { get; set; } = 2.0m;
    }

    public class RiskManagementConfig
    {
        [JsonProperty("riskPerTradePercent")]
        public decimal RiskPerTradePercent { get; set; } = 1.0m;

        [JsonProperty("maxDailyLossPercent")]
        public decimal MaxDailyLossPercent { get; set; } = 5.0m;

        [JsonProperty("maxOpenPositions")]
        public int MaxOpenPositions { get; set; } = 1;
    }

    public class StrategyCompilationResult
    {
        [JsonProperty("isSuccess")]
        public bool IsSuccess { get; set; }

        [JsonProperty("strategyAst")]
        public StrategyAst StrategyAst { get; set; }

        [JsonProperty("errors")]
        public List<string> Errors { get; set; } = new List<string>();

        [JsonProperty("warnings")]
        public List<string> Warnings { get; set; } = new List<string>();
    }
}
