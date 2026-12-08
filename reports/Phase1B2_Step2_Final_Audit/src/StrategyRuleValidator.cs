using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Project;

namespace ProjectAPI.Services.StrategyGuardian
{
    public class StrategyValidationError
    {
        public string RuleId { get; set; }
        public string FieldName { get; set; }
        public string ErrorCode { get; set; }
        public string Message { get; set; }
        public string SuggestedCorrection { get; set; }

        public override string ToString() => $"[{ErrorCode}] {FieldName} (Rule: {RuleId}): {Message}";
    }

    public class StrategyValidationWarning
    {
        public string RuleId { get; set; }
        public string FieldName { get; set; }
        public string WarningCode { get; set; }
        public string Message { get; set; }

        public override string ToString() => $"[WARNING {WarningCode}] {FieldName} (Rule: {RuleId}): {Message}";
    }

    public class StrategyValidationResult
    {
        public bool IsValid => Errors.Count == 0 && UnsupportedRules.Count == 0;
        public List<StrategyValidationError> Errors { get; } = new List<StrategyValidationError>();
        public List<StrategyValidationWarning> Warnings { get; } = new List<StrategyValidationWarning>();
        public List<string> UnsupportedRules { get; } = new List<string>();
        public int ValidatedRuleCount { get; set; }
    }

    public interface IStrategyRuleValidator
    {
        StrategyValidationResult ValidateVersion(StrategyVersion version);
        StrategyValidationResult ValidateRules(IEnumerable<StrategyRule> rules, string primaryTimeframe = "M15");
    }

    public class StrategyRuleValidator : IStrategyRuleValidator
    {
        private static readonly Lazy<StrategyRuleValidator> _instance =
            new Lazy<StrategyRuleValidator>(() => new StrategyRuleValidator());

        public static StrategyRuleValidator Instance => _instance.Value;

        public static readonly HashSet<string> ValidTimeframes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "M1", "M5", "M15", "M30", "H1", "H4", "D1", "W1"
        };

        public static readonly HashSet<string> ValidOperators = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ">", "<", ">=", "<=", "==", "!=", "CROSS_ABOVE", "CROSS_BELOW", "CONFIRMED_ON_CLOSE", "EQUAL"
        };

        public static readonly HashSet<string> ValidDirectionBiases = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "LONG", "SHORT", "BIDIRECTIONAL"
        };

        public static readonly HashSet<string> SupportedIndicatorOrConcepts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "PRICE", "OPEN", "HIGH", "LOW", "CLOSE", "VOLUME",
            "EMA", "SMA", "RSI", "MACD", "ATR",
            "BOS", "CHOCH", "FVG", "ORDER_BLOCK", "LIQUIDITY_SWEEP", "SWING_HIGH", "SWING_LOW",
            "SESSION"
        };

        public static readonly HashSet<string> SupportedCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "INDICATOR", "MARKET_STRUCTURE", "SESSION", "ENTRY", "EXIT", "RISK", "FILTER"
        };

        public StrategyValidationResult ValidateVersion(StrategyVersion version)
        {
            var result = new StrategyValidationResult();

            if (version == null)
            {
                result.Errors.Add(new StrategyValidationError
                {
                    ErrorCode = "VERSION_NULL",
                    FieldName = "StrategyVersion",
                    Message = "Strategy version instance cannot be null.",
                    SuggestedCorrection = "Provide an initialized StrategyVersion instance."
                });
                return result;
            }

            // 1. Timeframe validation
            if (string.IsNullOrWhiteSpace(version.PrimaryTimeframe))
            {
                result.Errors.Add(new StrategyValidationError
                {
                    ErrorCode = "RULE_TIMEFRAME_INVALID",
                    FieldName = "PrimaryTimeframe",
                    Message = "Primary timeframe is required.",
                    SuggestedCorrection = "Specify a valid timeframe such as M5, M15, or H1."
                });
            }
            else if (!ValidTimeframes.Contains(version.PrimaryTimeframe.Trim()))
            {
                result.Errors.Add(new StrategyValidationError
                {
                    ErrorCode = "RULE_TIMEFRAME_INVALID",
                    FieldName = "PrimaryTimeframe",
                    Message = $"Primary timeframe '{version.PrimaryTimeframe}' is not supported.",
                    SuggestedCorrection = "Choose from: M1, M5, M15, M30, H1, H4, D1, W1."
                });
            }

            if (!string.IsNullOrWhiteSpace(version.HigherTimeframe) && !ValidTimeframes.Contains(version.HigherTimeframe.Trim()))
            {
                result.Errors.Add(new StrategyValidationError
                {
                    ErrorCode = "RULE_TIMEFRAME_INVALID",
                    FieldName = "HigherTimeframe",
                    Message = $"Higher timeframe '{version.HigherTimeframe}' is not supported.",
                    SuggestedCorrection = "Choose from: M1, M5, M15, M30, H1, H4, D1, W1."
                });
            }

            // 2. Direction bias validation
            if (string.IsNullOrWhiteSpace(version.DirectionBias) || !ValidDirectionBiases.Contains(version.DirectionBias.Trim()))
            {
                result.Errors.Add(new StrategyValidationError
                {
                    ErrorCode = "DIRECTION_BIAS_INVALID",
                    FieldName = "DirectionBias",
                    Message = $"Direction bias '{version.DirectionBias}' is invalid.",
                    SuggestedCorrection = "Must be LONG, SHORT, or BIDIRECTIONAL."
                });
            }

            // 3. Risk parameter ranges
            if (version.MaxRiskPerTradePercent.HasValue)
            {
                if (version.MaxRiskPerTradePercent.Value <= 0m || version.MaxRiskPerTradePercent.Value > 100m)
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        ErrorCode = "RISK_RANGE_INVALID",
                        FieldName = "MaxRiskPerTradePercent",
                        Message = $"MaxRiskPerTradePercent ({version.MaxRiskPerTradePercent.Value}%) must be between 0.01% and 100%.",
                        SuggestedCorrection = "Set risk between 0.1% and 5.0% for standard risk management."
                    });
                }
            }

            if (version.TargetRMultiple.HasValue)
            {
                if (version.TargetRMultiple.Value <= 0m)
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        ErrorCode = "TARGET_R_INVALID",
                        FieldName = "TargetRMultiple",
                        Message = $"TargetRMultiple ({version.TargetRMultiple.Value}) must be positive.",
                        SuggestedCorrection = "Specify a positive risk-reward multiple, such as 1.5 or 2.0."
                    });
                }
            }

            // 4. Validate TargetSymbolsJson
            if (!string.IsNullOrWhiteSpace(version.TargetSymbolsJson))
            {
                try
                {
                    var symbols = JsonConvert.DeserializeObject<List<string>>(version.TargetSymbolsJson);
                    if (symbols == null)
                    {
                        result.Errors.Add(new StrategyValidationError
                        {
                            ErrorCode = "RULE_CONFIGURATION_INCOMPLETE",
                            FieldName = "TargetSymbolsJson",
                            Message = "TargetSymbolsJson must deserialize to a valid list of symbol strings.",
                            SuggestedCorrection = "Provide format: [\"XAUUSD\", \"EURUSD\"]."
                        });
                    }
                }
                catch (Exception ex)
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        ErrorCode = "RULE_CONFIGURATION_INCOMPLETE",
                        FieldName = "TargetSymbolsJson",
                        Message = $"TargetSymbolsJson contains invalid JSON: {ex.Message}",
                        SuggestedCorrection = "Ensure valid JSON array syntax."
                    });
                }
            }

            // 5. Validate StopLossRuleJson if present
            if (!string.IsNullOrWhiteSpace(version.StopLossRuleJson))
            {
                ValidateStopLossJson(version.StopLossRuleJson, result);
            }

            // 6. Validate TakeProfitRuleJson if present
            if (!string.IsNullOrWhiteSpace(version.TakeProfitRuleJson))
            {
                ValidateTakeProfitJson(version.TakeProfitRuleJson, result);
            }

            // 7. Validate granular rules
            var rules = version.Rules ?? Enumerable.Empty<StrategyRule>();
            var rulesResult = ValidateRules(rules, version.PrimaryTimeframe);

            result.Errors.AddRange(rulesResult.Errors);
            result.Warnings.AddRange(rulesResult.Warnings);
            result.UnsupportedRules.AddRange(rulesResult.UnsupportedRules);
            result.ValidatedRuleCount = rulesResult.ValidatedRuleCount;

            return result;
        }

        public StrategyValidationResult ValidateRules(IEnumerable<StrategyRule> rules, string primaryTimeframe = "M15")
        {
            var result = new StrategyValidationResult();
            var ruleList = (rules ?? Enumerable.Empty<StrategyRule>()).ToList();
            result.ValidatedRuleCount = ruleList.Count;

            if (ruleList.Count == 0)
            {
                result.Errors.Add(new StrategyValidationError
                {
                    ErrorCode = "STRATEGY_EMPTY",
                    FieldName = "Rules",
                    Message = "Strategy has no defined rules.",
                    SuggestedCorrection = "Define at least one entry or market structure rule."
                });
                return result;
            }

            var seenRuleIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenLogicSignatures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < ruleList.Count; i++)
            {
                var rule = ruleList[i];
                string ruleDisplayId = string.IsNullOrWhiteSpace(rule.RuleId) ? $"Rule[{i}]" : rule.RuleId.Trim();

                // 1. Mandatory field checks
                if (string.IsNullOrWhiteSpace(rule.RuleId))
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        RuleId = ruleDisplayId,
                        FieldName = "RuleId",
                        ErrorCode = "RULE_CONFIGURATION_INCOMPLETE",
                        Message = "RuleId cannot be empty.",
                        SuggestedCorrection = "Provide a unique rule identifier (e.g. 'ENTRY_EMA_CROSS_01')."
                    });
                }
                else if (!seenRuleIds.Add(rule.RuleId.Trim()))
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        RuleId = ruleDisplayId,
                        FieldName = "RuleId",
                        ErrorCode = "RULE_DUPLICATE",
                        Message = $"Duplicate RuleId '{rule.RuleId.Trim()}' detected.",
                        SuggestedCorrection = "Assign distinct RuleIds to each rule."
                    });
                }

                if (string.IsNullOrWhiteSpace(rule.RuleCategory))
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        RuleId = ruleDisplayId,
                        FieldName = "RuleCategory",
                        ErrorCode = "RULE_CONFIGURATION_INCOMPLETE",
                        Message = "RuleCategory is required.",
                        SuggestedCorrection = "Use INDICATOR, MARKET_STRUCTURE, SESSION, ENTRY, EXIT, or RISK."
                    });
                }
                else if (!SupportedCategories.Contains(rule.RuleCategory.Trim()))
                {
                    result.Warnings.Add(new StrategyValidationWarning
                    {
                        RuleId = ruleDisplayId,
                        FieldName = "RuleCategory",
                        WarningCode = "CUSTOM_CATEGORY",
                        Message = $"Rule category '{rule.RuleCategory}' is non-standard."
                    });
                }

                // 2. Indicator / Concept support check
                if (string.IsNullOrWhiteSpace(rule.IndicatorOrConcept))
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        RuleId = ruleDisplayId,
                        FieldName = "IndicatorOrConcept",
                        ErrorCode = "RULE_CONFIGURATION_INCOMPLETE",
                        Message = "IndicatorOrConcept is required.",
                        SuggestedCorrection = "Specify EMA, RSI, MACD, ATR, BOS, CHOCH, FVG, ORDER_BLOCK, etc."
                    });
                }
                else
                {
                    string concept = rule.IndicatorOrConcept.Trim().ToUpperInvariant();
                    if (!SupportedIndicatorOrConcepts.Contains(concept))
                    {
                        result.UnsupportedRules.Add(concept);
                        result.Errors.Add(new StrategyValidationError
                        {
                            RuleId = ruleDisplayId,
                            FieldName = "IndicatorOrConcept",
                            ErrorCode = "RULE_TYPE_UNSUPPORTED",
                            Message = $"Indicator or concept '{rule.IndicatorOrConcept}' is not supported by the execution engine.",
                            SuggestedCorrection = $"Supported types: {string.Join(", ", SupportedIndicatorOrConcepts)}."
                        });
                    }
                    else
                    {
                        // Validate specific parameter requirements by concept
                        ValidateConceptParameters(rule, concept, ruleDisplayId, result);
                    }
                }

                // 3. Timeframe check
                if (string.IsNullOrWhiteSpace(rule.Timeframe))
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        RuleId = ruleDisplayId,
                        FieldName = "Timeframe",
                        ErrorCode = "RULE_TIMEFRAME_INVALID",
                        Message = "Timeframe is required for rule evaluation.",
                        SuggestedCorrection = $"Use a supported timeframe: {string.Join(", ", ValidTimeframes)}."
                    });
                }
                else if (!ValidTimeframes.Contains(rule.Timeframe.Trim()))
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        RuleId = ruleDisplayId,
                        FieldName = "Timeframe",
                        ErrorCode = "RULE_TIMEFRAME_INVALID",
                        Message = $"Timeframe '{rule.Timeframe}' is invalid.",
                        SuggestedCorrection = $"Supported timeframes: {string.Join(", ", ValidTimeframes)}."
                    });
                }

                // 4. Operator check
                if (string.IsNullOrWhiteSpace(rule.Operator))
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        RuleId = ruleDisplayId,
                        FieldName = "Operator",
                        ErrorCode = "RULE_CONFIGURATION_INCOMPLETE",
                        Message = "Comparison Operator is required.",
                        SuggestedCorrection = "Specify >, <, >=, <=, ==, !=, CROSS_ABOVE, CROSS_BELOW, or CONFIRMED_ON_CLOSE."
                    });
                }
                else if (!ValidOperators.Contains(rule.Operator.Trim()))
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        RuleId = ruleDisplayId,
                        FieldName = "Operator",
                        ErrorCode = "RULE_PARAMETER_INVALID",
                        Message = $"Operator '{rule.Operator}' is not supported.",
                        SuggestedCorrection = $"Supported operators: {string.Join(", ", ValidOperators)}."
                    });
                }

                // 5. Operands check
                if (string.IsNullOrWhiteSpace(rule.LeftOperand))
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        RuleId = ruleDisplayId,
                        FieldName = "LeftOperand",
                        ErrorCode = "RULE_CONFIGURATION_INCOMPLETE",
                        Message = "LeftOperand cannot be empty.",
                        SuggestedCorrection = "Provide a valid indicator, price, or market concept operand."
                    });
                }

                if (string.IsNullOrWhiteSpace(rule.RightOperand))
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        RuleId = ruleDisplayId,
                        FieldName = "RightOperand",
                        ErrorCode = "RULE_CONFIGURATION_INCOMPLETE",
                        Message = "RightOperand cannot be empty.",
                        SuggestedCorrection = "Provide a valid comparison target or threshold."
                    });
                }

                // Duplicate logic signature detection
                if (!string.IsNullOrWhiteSpace(rule.LeftOperand) && !string.IsNullOrWhiteSpace(rule.Operator) && !string.IsNullOrWhiteSpace(rule.RightOperand) && !string.IsNullOrWhiteSpace(rule.Timeframe))
                {
                    string signature = $"{rule.RuleCategory}|{rule.Timeframe.Trim().ToUpperInvariant()}|{rule.LeftOperand.Trim()}|{rule.Operator.Trim()}|{rule.RightOperand.Trim()}";
                    if (!seenLogicSignatures.Add(signature))
                    {
                        result.Warnings.Add(new StrategyValidationWarning
                        {
                            RuleId = ruleDisplayId,
                            FieldName = "LogicSignature",
                            WarningCode = "DUPLICATE_LOGIC",
                            Message = $"Redundant rule logic detected matching '{signature}'."
                        });
                    }
                }
            }

            // Contradiction detection (e.g. Opposite inequalities on same operands and timeframe)
            DetectContradictions(ruleList, result);

            return result;
        }

        private void ValidateConceptParameters(StrategyRule rule, string concept, string ruleDisplayId, StrategyValidationResult result)
        {
            if (string.IsNullOrWhiteSpace(rule.ParametersJson))
            {
                // Concepts that strictly require parameters
                if (concept == "EMA" || concept == "SMA" || concept == "RSI" || concept == "MACD" || concept == "ATR")
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        RuleId = ruleDisplayId,
                        FieldName = "ParametersJson",
                        ErrorCode = "RULE_PARAMETER_MISSING",
                        Message = $"Indicator '{concept}' requires a ParametersJson object with configuration parameters.",
                        SuggestedCorrection = "Provide parameters JSON (e.g. '{\"period\": 14}')."
                    });
                }
                return;
            }

            JObject paramObj;
            try
            {
                paramObj = JObject.Parse(rule.ParametersJson);
            }
            catch (Exception ex)
            {
                result.Errors.Add(new StrategyValidationError
                {
                    RuleId = ruleDisplayId,
                    FieldName = "ParametersJson",
                    ErrorCode = "RULE_PARAMETER_INVALID",
                    Message = $"ParametersJson is malformed JSON: {ex.Message}",
                    SuggestedCorrection = "Ensure valid JSON object format."
                });
                return;
            }

            switch (concept)
            {
                case "EMA":
                case "SMA":
                case "ATR":
                    ValidatePeriodParameter(paramObj, concept, ruleDisplayId, result);
                    break;

                case "RSI":
                    ValidatePeriodParameter(paramObj, "RSI", ruleDisplayId, result);
                    // Check right operand range if numeric
                    if (decimal.TryParse(rule.RightOperand, out decimal rsiLevel))
                    {
                        if (rsiLevel < 0m || rsiLevel > 100m)
                        {
                            result.Errors.Add(new StrategyValidationError
                            {
                                RuleId = ruleDisplayId,
                                FieldName = "RightOperand",
                                ErrorCode = "RULE_PARAMETER_INVALID",
                                Message = $"RSI comparison level ({rsiLevel}) must be between 0 and 100.",
                                SuggestedCorrection = "Use conventional RSI thresholds such as 30, 50, or 70."
                            });
                        }
                    }
                    break;

                case "MACD":
                    ValidateMacdParameters(paramObj, ruleDisplayId, result);
                    break;

                case "SESSION":
                    ValidateSessionParameters(paramObj, ruleDisplayId, result);
                    break;
            }
        }

        private void ValidatePeriodParameter(JObject paramObj, string indicatorName, string ruleDisplayId, StrategyValidationResult result)
        {
            var periodToken = paramObj["period"] ?? paramObj["Period"] ?? paramObj["lookback"] ?? paramObj["Lookback"];
            if (periodToken == null)
            {
                result.Errors.Add(new StrategyValidationError
                {
                    RuleId = ruleDisplayId,
                    FieldName = "ParametersJson.period",
                    ErrorCode = "RULE_PARAMETER_MISSING",
                    Message = $"Missing required 'period' parameter for {indicatorName}.",
                    SuggestedCorrection = "Include 'period': 14 (positive integer)."
                });
                return;
            }

            if (!int.TryParse(periodToken.ToString(), out int period) || period <= 0)
            {
                result.Errors.Add(new StrategyValidationError
                {
                    RuleId = ruleDisplayId,
                    FieldName = "ParametersJson.period",
                    ErrorCode = "RULE_PARAMETER_INVALID",
                    Message = $"Period parameter for {indicatorName} must be a positive integer. Got '{periodToken}'.",
                    SuggestedCorrection = "Set period > 0 (e.g. 9, 14, 20, 50, 200)."
                });
            }
            else if (period > 1000)
            {
                result.Warnings.Add(new StrategyValidationWarning
                {
                    RuleId = ruleDisplayId,
                    FieldName = "ParametersJson.period",
                    WarningCode = "LARGE_LOOKBACK",
                    Message = $"Period {period} for {indicatorName} is unusually large."
                });
            }
        }

        private void ValidateMacdParameters(JObject paramObj, string ruleDisplayId, StrategyValidationResult result)
        {
            var fastToken = paramObj["fastPeriod"] ?? paramObj["fast"] ?? paramObj["FastPeriod"];
            var slowToken = paramObj["slowPeriod"] ?? paramObj["slow"] ?? paramObj["SlowPeriod"];
            var signalToken = paramObj["signalPeriod"] ?? paramObj["signal"] ?? paramObj["SignalPeriod"];

            int fast = 12, slow = 26, signal = 9;
            bool fastValid = fastToken != null && int.TryParse(fastToken.ToString(), out fast) && fast > 0;
            bool slowValid = slowToken != null && int.TryParse(slowToken.ToString(), out slow) && slow > 0;
            bool signalValid = signalToken != null && int.TryParse(signalToken.ToString(), out signal) && signal > 0;

            if (!fastValid || !slowValid || !signalValid)
            {
                result.Errors.Add(new StrategyValidationError
                {
                    RuleId = ruleDisplayId,
                    FieldName = "ParametersJson",
                    ErrorCode = "RULE_PARAMETER_MISSING",
                    Message = "MACD requires positive integer parameters for fastPeriod, slowPeriod, and signalPeriod.",
                    SuggestedCorrection = "Provide '{\"fastPeriod\": 12, \"slowPeriod\": 26, \"signalPeriod\": 9}'."
                });
                return;
            }

            if (fast >= slow)
            {
                result.Errors.Add(new StrategyValidationError
                {
                    RuleId = ruleDisplayId,
                    FieldName = "ParametersJson.fastPeriod",
                    ErrorCode = "RULE_PARAMETER_INVALID",
                    Message = $"MACD fastPeriod ({fast}) must be strictly less than slowPeriod ({slow}).",
                    SuggestedCorrection = "Ensure fastPeriod < slowPeriod (standard is 12 and 26)."
                });
            }
        }

        private void ValidateSessionParameters(JObject paramObj, string ruleDisplayId, StrategyValidationResult result)
        {
            var sessionToken = paramObj["session"] ?? paramObj["name"] ?? paramObj["Session"];
            if (sessionToken != null)
            {
                string s = sessionToken.ToString().ToUpperInvariant();
                var allowed = new HashSet<string> { "ASIA", "LONDON", "NEW_YORK", "LONDON_CLOSE", "ALL" };
                if (!allowed.Contains(s))
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        RuleId = ruleDisplayId,
                        FieldName = "ParametersJson.session",
                        ErrorCode = "RULE_PARAMETER_INVALID",
                        Message = $"Unknown trading session '{s}'.",
                        SuggestedCorrection = "Use ASIA, LONDON, NEW_YORK, or LONDON_CLOSE."
                    });
                }
            }
        }

        private void DetectContradictions(List<StrategyRule> rules, StrategyValidationResult result)
        {
            for (int i = 0; i < rules.Count; i++)
            {
                for (int j = i + 1; j < rules.Count; j++)
                {
                    var r1 = rules[i];
                    var r2 = rules[j];

                    // Same category, timeframe, and left operand
                    if (string.Equals(r1.RuleCategory, r2.RuleCategory, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(r1.Timeframe, r2.Timeframe, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(r1.LeftOperand, r2.LeftOperand, StringComparison.OrdinalIgnoreCase))
                    {
                        // Case A: Exact same right operand with opposite operators
                        if (string.Equals(r1.RightOperand, r2.RightOperand, StringComparison.OrdinalIgnoreCase))
                        {
                            if ((r1.Operator == ">" && r2.Operator == "<") ||
                                (r1.Operator == "<" && r2.Operator == ">") ||
                                (r1.Operator == ">=" && r2.Operator == "<") ||
                                (r1.Operator == "<=" && r2.Operator == ">") ||
                                (r1.Operator == "==" && r2.Operator == "!="))
                            {
                                result.Errors.Add(new StrategyValidationError
                                {
                                    RuleId = $"{r1.RuleId} & {r2.RuleId}",
                                    FieldName = "Operator",
                                    ErrorCode = "RULE_CONTRADICTION",
                                    Message = $"Contradictory condition detected between {r1.RuleId} ('{r1.LeftOperand} {r1.Operator} {r1.RightOperand}') and {r2.RuleId} ('{r2.LeftOperand} {r2.Operator} {r2.RightOperand}').",
                                    SuggestedCorrection = "Resolve mutually exclusive rules."
                                });
                            }
                        }
                        // Case B: Numeric right operands with mutually exclusive ranges (e.g. RSI > 70 AND RSI < 30)
                        else if (decimal.TryParse(r1.RightOperand, out decimal num1) && decimal.TryParse(r2.RightOperand, out decimal num2))
                        {
                            if (((r1.Operator == ">" || r1.Operator == ">=") && (r2.Operator == "<" || r2.Operator == "<=") && num1 >= num2) ||
                                ((r2.Operator == ">" || r2.Operator == ">=") && (r1.Operator == "<" || r1.Operator == "<=") && num2 >= num1))
                            {
                                result.Errors.Add(new StrategyValidationError
                                {
                                    RuleId = $"{r1.RuleId} & {r2.RuleId}",
                                    FieldName = "Operator",
                                    ErrorCode = "RULE_CONTRADICTION",
                                    Message = $"Mutually exclusive range contradiction between {r1.RuleId} ('{r1.LeftOperand} {r1.Operator} {r1.RightOperand}') and {r2.RuleId} ('{r2.LeftOperand} {r2.Operator} {r2.RightOperand}').",
                                    SuggestedCorrection = "Resolve mutually exclusive conditions."
                                });
                            }
                        }
                    }
                }
            }
        }

        private void ValidateStopLossJson(string json, StrategyValidationResult result)
        {
            try
            {
                var obj = JObject.Parse(json);
                var type = obj["type"]?.ToString();
                var valToken = obj["value"] ?? obj["val"];

                if (string.IsNullOrWhiteSpace(type))
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        ErrorCode = "RULE_CONFIGURATION_INCOMPLETE",
                        FieldName = "StopLossRuleJson.type",
                        Message = "Stop loss rule requires a 'type' field (e.g. ATR_MULTIPLE, FIXED_POINTS, SWING_LOW, PERCENT).",
                        SuggestedCorrection = "Specify type: ATR_MULTIPLE, FIXED_POINTS, SWING_LOW, or PERCENT."
                    });
                }
                else if (valToken == null && (type == "ATR_MULTIPLE" || type == "FIXED_POINTS" || type == "PERCENT" || type == "POINTS"))
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        ErrorCode = "RULE_PARAMETER_MISSING",
                        FieldName = "StopLossRuleJson.value",
                        Message = $"Stop loss type '{type}' requires a positive 'value' parameter.",
                        SuggestedCorrection = "Provide '{\"type\": \"" + type + "\", \"value\": 1.5}'."
                    });
                }

                if (valToken != null && decimal.TryParse(valToken.ToString(), out decimal v) && v <= 0m)
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        ErrorCode = "RULE_PARAMETER_INVALID",
                        FieldName = "StopLossRuleJson.value",
                        Message = $"Stop loss value ({v}) must be strictly positive.",
                        SuggestedCorrection = "Set a positive numeric stop loss value."
                    });
                }
            }
            catch (Exception ex)
            {
                result.Errors.Add(new StrategyValidationError
                {
                    ErrorCode = "RULE_CONFIGURATION_INCOMPLETE",
                    FieldName = "StopLossRuleJson",
                    Message = $"Invalid JSON in StopLossRuleJson: {ex.Message}",
                    SuggestedCorrection = "Ensure valid JSON syntax."
                });
            }
        }

        private void ValidateTakeProfitJson(string json, StrategyValidationResult result)
        {
            try
            {
                var obj = JObject.Parse(json);
                var type = obj["type"]?.ToString();
                var valToken = obj["value"] ?? obj["val"];

                if (string.IsNullOrWhiteSpace(type))
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        ErrorCode = "RULE_CONFIGURATION_INCOMPLETE",
                        FieldName = "TakeProfitRuleJson.type",
                        Message = "Take profit rule requires a 'type' field (e.g. RISK_REWARD, FIXED_POINTS, ATR_MULTIPLE).",
                        SuggestedCorrection = "Specify type: RISK_REWARD, FIXED_POINTS, or ATR_MULTIPLE."
                    });
                }
                else if (valToken == null && (type == "RISK_REWARD" || type == "FIXED_POINTS" || type == "ATR_MULTIPLE" || type == "POINTS"))
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        ErrorCode = "RULE_PARAMETER_MISSING",
                        FieldName = "TakeProfitRuleJson.value",
                        Message = $"Take profit type '{type}' requires a positive 'value' parameter.",
                        SuggestedCorrection = "Provide '{\"type\": \"" + type + "\", \"value\": 2.0}'."
                    });
                }

                if (valToken != null && decimal.TryParse(valToken.ToString(), out decimal v) && v <= 0m)
                {
                    result.Errors.Add(new StrategyValidationError
                    {
                        ErrorCode = "RULE_PARAMETER_INVALID",
                        FieldName = "TakeProfitRuleJson.value",
                        Message = $"Take profit value ({v}) must be strictly positive.",
                        SuggestedCorrection = "Set a positive risk-reward or points value."
                    });
                }
            }
            catch (Exception ex)
            {
                result.Errors.Add(new StrategyValidationError
                {
                    ErrorCode = "RULE_CONFIGURATION_INCOMPLETE",
                    FieldName = "TakeProfitRuleJson",
                    Message = $"Invalid JSON in TakeProfitRuleJson: {ex.Message}",
                    SuggestedCorrection = "Ensure valid JSON syntax."
                });
            }
        }
    }
}
