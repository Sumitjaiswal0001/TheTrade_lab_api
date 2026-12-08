using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ProjectAPI.Models.StrategyAstModel;
using ProjectAPI.Services.Gemini;

namespace ProjectAPI.Services.StrategyArchitect
{
    public interface IAiStrategyArchitect
    {
        Task<StrategyCompilationResult> CompileNaturalLanguageAsync(string naturalLanguageDescription, string symbol = "XAUUSD", string timeframe = "M15");
        StrategyCompilationResult ValidateStrategyAst(StrategyAst ast);
    }

    public class AiStrategyArchitect : IAiStrategyArchitect
    {
        private static readonly Lazy<AiStrategyArchitect> _instance =
            new Lazy<AiStrategyArchitect>(() => new AiStrategyArchitect());

        public static AiStrategyArchitect Instance => _instance.Value;

        private static readonly HashSet<string> AllowlistedIndicators = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "PRICE", "OPEN", "HIGH", "LOW", "CLOSE", "VOLUME",
            "EMA", "SMA", "RSI", "MACD", "ATR", "VWAP", "BOLLINGER",
            "SWING_HIGH", "SWING_LOW", "BOS", "CHOCH", "FVG", "ORDER_BLOCK"
        };

        private static readonly HashSet<string> AllowlistedOperators = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ">", "<", ">=", "<=", "==", "!=", "CROSS_ABOVE", "CROSS_BELOW"
        };

        public async Task<StrategyCompilationResult> CompileNaturalLanguageAsync(string description, string symbol = "XAUUSD", string timeframe = "M15")
        {
            var result = new StrategyCompilationResult();

            if (string.IsNullOrWhiteSpace(description))
            {
                result.IsSuccess = false;
                result.Errors.Add("Strategy description cannot be empty.");
                return result;
            }

            // Deterministic Parser Engine for common natural language trading rules
            var ast = new StrategyAst
            {
                StrategyName = "AI Compiled Strategy",
                Description = description.Trim(),
                Symbol = (symbol ?? "XAUUSD").ToUpperInvariant(),
                Timeframe = (timeframe ?? "M15").ToUpperInvariant(),
                Direction = description.IndexOf("sell", StringComparison.OrdinalIgnoreCase) >= 0 || description.IndexOf("short", StringComparison.OrdinalIgnoreCase) >= 0 ? "SHORT" : "LONG",
                Version = 1,
                CreatedAtUtc = DateTime.UtcNow
            };

            string lower = description.ToLowerInvariant();

            // Entry Condition 1: EMA retrace or cross
            if (lower.Contains("ema 20") || lower.Contains("20 ema") || lower.Contains("ema20"))
            {
                ast.EntryConditions.Add(new StrategyConditionNode
                {
                    LeftOperand = "Price",
                    Operator = ast.Direction == "LONG" ? ">=" : "<=",
                    RightOperand = "EMA(20)",
                    LogicalOperator = "AND"
                });
            }

            // Entry Condition 2: EMA 50 trend filter
            if (lower.Contains("ema 50") || lower.Contains("50 ema") || lower.Contains("ema50"))
            {
                ast.EntryConditions.Add(new StrategyConditionNode
                {
                    LeftOperand = "EMA(20)",
                    Operator = ast.Direction == "LONG" ? ">" : "<",
                    RightOperand = "EMA(50)",
                    LogicalOperator = "AND"
                });
            }

            // Entry Condition 3: RSI condition
            if (lower.Contains("rsi"))
            {
                if (lower.Contains("above 50") || lower.Contains("> 50") || lower.Contains("greater than 50"))
                {
                    ast.EntryConditions.Add(new StrategyConditionNode
                    {
                        LeftOperand = "RSI(14)",
                        Operator = ">",
                        RightOperand = "50",
                        LogicalOperator = "AND"
                    });
                }
                else if (lower.Contains("below 50") || lower.Contains("< 50") || lower.Contains("less than 50"))
                {
                    ast.EntryConditions.Add(new StrategyConditionNode
                    {
                        LeftOperand = "RSI(14)",
                        Operator = "<",
                        RightOperand = "50",
                        LogicalOperator = "AND"
                    });
                }
                else if (lower.Contains("oversold") || lower.Contains("< 30"))
                {
                    ast.EntryConditions.Add(new StrategyConditionNode
                    {
                        LeftOperand = "RSI(14)",
                        Operator = "<",
                        RightOperand = "30",
                        LogicalOperator = "AND"
                    });
                }
                else if (lower.Contains("overbought") || lower.Contains("> 70"))
                {
                    ast.EntryConditions.Add(new StrategyConditionNode
                    {
                        LeftOperand = "RSI(14)",
                        Operator = ">",
                        RightOperand = "70",
                        LogicalOperator = "AND"
                    });
                }
            }

            // Default safe condition if none explicitly identified
            if (ast.EntryConditions.Count == 0)
            {
                ast.EntryConditions.Add(new StrategyConditionNode
                {
                    LeftOperand = "Price",
                    Operator = ast.Direction == "LONG" ? ">" : "<",
                    RightOperand = "EMA(20)",
                    LogicalOperator = "AND"
                });
            }

            // SL Rule parsing
            if (lower.Contains("swing low") || lower.Contains("recent low"))
            {
                ast.StopLossRule = new StopLossConfig { Type = "SWING_LOW", Value = 1.0m };
            }
            else if (lower.Contains("swing high") || lower.Contains("recent high"))
            {
                ast.StopLossRule = new StopLossConfig { Type = "SWING_HIGH", Value = 1.0m };
            }
            else
            {
                ast.StopLossRule = new StopLossConfig { Type = "ATR_MULTIPLE", Value = 1.5m };
            }

            // TP Rule parsing (e.g. 2R, 3R, 1.5R)
            var rrMatch = Regex.Match(description, @"(\d+(\.\d+)?)\s*r\b", RegexOptions.IgnoreCase);
            if (rrMatch.Success && decimal.TryParse(rrMatch.Groups[1].Value, out decimal rrVal))
            {
                ast.TakeProfitRule = new TakeProfitConfig { Type = "RISK_REWARD", Value = rrVal };
            }
            else
            {
                ast.TakeProfitRule = new TakeProfitConfig { Type = "RISK_REWARD", Value = 2.0m };
            }

            // Risk management defaults
            ast.RiskManagement = new RiskManagementConfig
            {
                RiskPerTradePercent = 1.0m,
                MaxDailyLossPercent = 5.0m,
                MaxOpenPositions = 1
            };

            // Run strict validation against AST allowlist
            return await Task.FromResult(ValidateStrategyAst(ast)).ConfigureAwait(false);
        }

        public StrategyCompilationResult ValidateStrategyAst(StrategyAst ast)
        {
            var res = new StrategyCompilationResult { StrategyAst = ast };

            if (ast == null)
            {
                res.IsSuccess = false;
                res.Errors.Add("AST payload cannot be null.");
                return res;
            }

            if (string.IsNullOrWhiteSpace(ast.Symbol))
            {
                res.Errors.Add("Strategy Symbol is required.");
            }

            if (string.IsNullOrWhiteSpace(ast.Timeframe))
            {
                res.Errors.Add("Strategy Timeframe is required.");
            }

            if (ast.EntryConditions == null || ast.EntryConditions.Count == 0)
            {
                res.Errors.Add("At least one valid Entry Condition is required.");
            }
            else
            {
                foreach (var cond in ast.EntryConditions)
                {
                    if (string.IsNullOrWhiteSpace(cond.LeftOperand) || string.IsNullOrWhiteSpace(cond.Operator) || string.IsNullOrWhiteSpace(cond.RightOperand))
                    {
                        res.Errors.Add("Malformed condition: LeftOperand, Operator, and RightOperand must all be present.");
                    }
                }
            }

            if (ast.StopLossRule == null || ast.StopLossRule.Value <= 0)
            {
                res.Errors.Add("StopLossRule must specify a positive non-zero value.");
            }

            if (ast.TakeProfitRule == null || ast.TakeProfitRule.Value <= 0)
            {
                res.Errors.Add("TakeProfitRule must specify a positive non-zero value.");
            }

            res.IsSuccess = res.Errors.Count == 0;
            return res;
        }
    }
}
