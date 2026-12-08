using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using Newtonsoft.Json.Linq;
using Project;
using ProjectAPI.Services.StrategyGuardian;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    [Collection("StrategyGuardianDatabase")]
    public class StrategyGuardianLifecycleTests
    {
        private const string IsolatedTestConnectionString =
            "data source=.\\SQLEXPRESS01;initial catalog=MyTradeLab_Test;integrated security=True;trustservercertificate=True;MultipleActiveResultSets=True;";

        static StrategyGuardianLifecycleTests()
        {
            var instance = System.Data.Entity.SqlServer.SqlProviderServices.Instance;
        }

        private StrategyVersionLifecycleService CreateLifecycleService()
        {
            return new StrategyVersionLifecycleService(
                () => new MyTradeLabContext(IsolatedTestConnectionString),
                StrategyRuleValidator.Instance
            );
        }

        #region Phase B: StrategyRuleValidator Unit Tests (Deterministic, In-Memory)

        [Fact]
        public void ValidateRules_ValidEmaCrossRule_PassesSuccessfully()
        {
            var validator = new StrategyRuleValidator();
            var rules = new List<StrategyRule>
            {
                new StrategyRule
                {
                    RuleId = "ENTRY_EMA_01",
                    RuleCategory = "INDICATOR",
                    IndicatorOrConcept = "EMA",
                    Timeframe = "M15",
                    Operator = "CROSS_ABOVE",
                    LeftOperand = "EMA_9",
                    RightOperand = "EMA_21",
                    ParametersJson = "{\"period\": 9}",
                    IsRequired = true,
                    EvaluationOrder = 1
                }
            };

            var result = validator.ValidateRules(rules, "M15");

            Assert.True(result.IsValid);
            Assert.Empty(result.Errors);
            Assert.Empty(result.UnsupportedRules);
            Assert.Equal(1, result.ValidatedRuleCount);
        }

        [Fact]
        public void ValidateRules_ValidRsiThresholdRule_PassesSuccessfully()
        {
            var validator = new StrategyRuleValidator();
            var rules = new List<StrategyRule>
            {
                new StrategyRule
                {
                    RuleId = "ENTRY_RSI_01",
                    RuleCategory = "INDICATOR",
                    IndicatorOrConcept = "RSI",
                    Timeframe = "H1",
                    Operator = "<",
                    LeftOperand = "RSI_14",
                    RightOperand = "30",
                    ParametersJson = "{\"period\": 14}",
                    IsRequired = true,
                    EvaluationOrder = 1
                }
            };

            var result = validator.ValidateRules(rules, "H1");

            Assert.True(result.IsValid);
            Assert.Empty(result.Errors);
            Assert.Empty(result.UnsupportedRules);
        }

        [Fact]
        public void ValidateRules_MissingRequiredParameter_ReturnsValidationError()
        {
            var validator = new StrategyRuleValidator();
            var rules = new List<StrategyRule>
            {
                new StrategyRule
                {
                    RuleId = "ENTRY_EMA_NOPARAM",
                    RuleCategory = "INDICATOR",
                    IndicatorOrConcept = "EMA",
                    Timeframe = "M15",
                    Operator = ">",
                    LeftOperand = "EMA",
                    RightOperand = "CLOSE",
                    ParametersJson = null, // Missing parameters JSON
                    IsRequired = true,
                    EvaluationOrder = 1
                }
            };

            var result = validator.ValidateRules(rules, "M15");

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, e => e.ErrorCode == "RULE_PARAMETER_MISSING");
        }

        [Fact]
        public void ValidateRules_InvalidParameterType_ReturnsValidationError()
        {
            var validator = new StrategyRuleValidator();
            var rules = new List<StrategyRule>
            {
                new StrategyRule
                {
                    RuleId = "ENTRY_EMA_BADPARAM",
                    RuleCategory = "INDICATOR",
                    IndicatorOrConcept = "EMA",
                    Timeframe = "M15",
                    Operator = ">",
                    LeftOperand = "EMA",
                    RightOperand = "CLOSE",
                    ParametersJson = "{\"period\": \"invalid_string\"}",
                    IsRequired = true,
                    EvaluationOrder = 1
                }
            };

            var result = validator.ValidateRules(rules, "M15");

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, e => e.ErrorCode == "RULE_PARAMETER_INVALID");
        }

        [Fact]
        public void ValidateRules_OutOfRangeParameter_ReturnsValidationError()
        {
            var validator = new StrategyRuleValidator();
            var rules = new List<StrategyRule>
            {
                new StrategyRule
                {
                    RuleId = "ENTRY_RSI_OUT_OF_RANGE",
                    RuleCategory = "INDICATOR",
                    IndicatorOrConcept = "RSI",
                    Timeframe = "M15",
                    Operator = ">",
                    LeftOperand = "RSI_14",
                    RightOperand = "150", // RSI level cannot exceed 100
                    ParametersJson = "{\"period\": 14}",
                    IsRequired = true,
                    EvaluationOrder = 1
                }
            };

            var result = validator.ValidateRules(rules, "M15");

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, e => e.ErrorCode == "RULE_PARAMETER_INVALID" && e.FieldName == "RightOperand");
        }

        [Fact]
        public void ValidateRules_UnsupportedRuleType_ReturnsUnsupportedRuleError()
        {
            var validator = new StrategyRuleValidator();
            var rules = new List<StrategyRule>
            {
                new StrategyRule
                {
                    RuleId = "ENTRY_UNSUPPORTED_01",
                    RuleCategory = "INDICATOR",
                    IndicatorOrConcept = "ASTROLOGICAL_ALIGNMENT",
                    Timeframe = "D1",
                    Operator = "==",
                    LeftOperand = "JUPITER",
                    RightOperand = "MARS",
                    ParametersJson = "{}",
                    IsRequired = true,
                    EvaluationOrder = 1
                }
            };

            var result = validator.ValidateRules(rules, "D1");

            Assert.False(result.IsValid);
            Assert.Contains("ASTROLOGICAL_ALIGNMENT", result.UnsupportedRules);
            Assert.Contains(result.Errors, e => e.ErrorCode == "RULE_TYPE_UNSUPPORTED");
        }

        [Fact]
        public void ValidateRules_InvalidTimeframe_ReturnsValidationError()
        {
            var validator = new StrategyRuleValidator();
            var rules = new List<StrategyRule>
            {
                new StrategyRule
                {
                    RuleId = "ENTRY_BAD_TF",
                    RuleCategory = "INDICATOR",
                    IndicatorOrConcept = "SMA",
                    Timeframe = "M47", // Non-standard timeframe
                    Operator = ">",
                    LeftOperand = "SMA_50",
                    RightOperand = "CLOSE",
                    ParametersJson = "{\"period\": 50}",
                    IsRequired = true,
                    EvaluationOrder = 1
                }
            };

            var result = validator.ValidateRules(rules, "M47");

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, e => e.ErrorCode == "RULE_TIMEFRAME_INVALID");
        }

        [Fact]
        public void ValidateRules_DuplicateRuleId_ReturnsValidationError()
        {
            var validator = new StrategyRuleValidator();
            var rules = new List<StrategyRule>
            {
                new StrategyRule
                {
                    RuleId = "ENTRY_DUPLICATE_ID",
                    RuleCategory = "INDICATOR",
                    IndicatorOrConcept = "EMA",
                    Timeframe = "M15",
                    Operator = ">",
                    LeftOperand = "EMA_9",
                    RightOperand = "CLOSE",
                    ParametersJson = "{\"period\": 9}",
                    EvaluationOrder = 1
                },
                new StrategyRule
                {
                    RuleId = "ENTRY_DUPLICATE_ID", // Duplicate
                    RuleCategory = "INDICATOR",
                    IndicatorOrConcept = "RSI",
                    Timeframe = "M15",
                    Operator = "<",
                    LeftOperand = "RSI_14",
                    RightOperand = "30",
                    ParametersJson = "{\"period\": 14}",
                    EvaluationOrder = 2
                }
            };

            var result = validator.ValidateRules(rules, "M15");

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, e => e.ErrorCode == "RULE_DUPLICATE");
        }

        [Fact]
        public void ValidateRules_ContradictoryRules_DetectsContradiction()
        {
            var validator = new StrategyRuleValidator();
            var rules = new List<StrategyRule>
            {
                new StrategyRule
                {
                    RuleId = "RULE_A",
                    RuleCategory = "INDICATOR",
                    IndicatorOrConcept = "RSI",
                    Timeframe = "M15",
                    Operator = ">",
                    LeftOperand = "RSI_14",
                    RightOperand = "70",
                    ParametersJson = "{\"period\": 14}",
                    EvaluationOrder = 1
                },
                new StrategyRule
                {
                    RuleId = "RULE_B",
                    RuleCategory = "INDICATOR",
                    IndicatorOrConcept = "RSI",
                    Timeframe = "M15",
                    Operator = "<",
                    LeftOperand = "RSI_14",
                    RightOperand = "30",
                    ParametersJson = "{\"period\": 14}",
                    EvaluationOrder = 2
                }
            };

            var result = validator.ValidateRules(rules, "M15");

            // Contradiction detected on simultaneous opposite requirements
            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, e => e.ErrorCode == "RULE_CONTRADICTION");
        }

        [Fact]
        public void ValidateRules_EmptyRuleSet_ReturnsStrategyEmptyError()
        {
            var validator = new StrategyRuleValidator();
            var emptyRules = new List<StrategyRule>();

            var result = validator.ValidateRules(emptyRules, "M15");

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, e => e.ErrorCode == "STRATEGY_EMPTY");
        }

        [Fact]
        public void ValidateRules_MultipleValidRules_PassesCleanly()
        {
            var validator = new StrategyRuleValidator();
            var rules = new List<StrategyRule>
            {
                new StrategyRule
                {
                    RuleId = "RULE_TREND_EMA",
                    RuleCategory = "INDICATOR",
                    IndicatorOrConcept = "EMA",
                    Timeframe = "H1",
                    Operator = ">",
                    LeftOperand = "CLOSE",
                    RightOperand = "EMA_200",
                    ParametersJson = "{\"period\": 200}",
                    EvaluationOrder = 1
                },
                new StrategyRule
                {
                    RuleId = "RULE_MOMENTUM_RSI",
                    RuleCategory = "INDICATOR",
                    IndicatorOrConcept = "RSI",
                    Timeframe = "M15",
                    Operator = "<",
                    LeftOperand = "RSI_14",
                    RightOperand = "40",
                    ParametersJson = "{\"period\": 14}",
                    EvaluationOrder = 2
                },
                new StrategyRule
                {
                    RuleId = "RULE_STRUCTURE_CHOCH",
                    RuleCategory = "MARKET_STRUCTURE",
                    IndicatorOrConcept = "CHOCH",
                    Timeframe = "M15",
                    Operator = "CONFIRMED_ON_CLOSE",
                    LeftOperand = "CLOSE",
                    RightOperand = "SWING_HIGH",
                    ParametersJson = "{\"lookback\": 20}",
                    EvaluationOrder = 3
                },
                new StrategyRule
                {
                    RuleId = "RULE_SESSION_FILTER",
                    RuleCategory = "SESSION",
                    IndicatorOrConcept = "SESSION",
                    Timeframe = "M15",
                    Operator = "==",
                    LeftOperand = "CURRENT_SESSION",
                    RightOperand = "LONDON",
                    ParametersJson = "{\"startHourUtc\": 8, \"endHourUtc\": 16}",
                    EvaluationOrder = 4
                }
            };

            var result = validator.ValidateRules(rules, "M15");

            Assert.True(result.IsValid);
            Assert.Empty(result.Errors);
            Assert.Equal(4, result.ValidatedRuleCount);
        }

        [Fact]
        public void ValidateRules_WarningsDistinctFromErrors_IsValidRemainsTrue()
        {
            var validator = new StrategyRuleValidator();
            var rules = new List<StrategyRule>
            {
                new StrategyRule
                {
                    RuleId = "RULE_LARGE_LOOKBACK",
                    RuleCategory = "CUSTOM_FILTER", // Non-standard category generates warning
                    IndicatorOrConcept = "SMA",
                    Timeframe = "D1",
                    Operator = ">",
                    LeftOperand = "CLOSE",
                    RightOperand = "SMA_1200",
                    ParametersJson = "{\"period\": 1200}", // Large lookback generates warning
                    EvaluationOrder = 1
                }
            };

            var result = validator.ValidateRules(rules, "D1");

            // Warnings present, but IsValid must be TRUE because no errors exist
            Assert.NotEmpty(result.Warnings);
            Assert.Empty(result.Errors);
            Assert.True(result.IsValid);
        }

        [Fact]
        public void ValidateRules_NonMutation_DoesNotModifyInputObjects()
        {
            var validator = new StrategyRuleValidator();
            var originalParameters = "{\"period\": 14}";
            var rule = new StrategyRule
            {
                RuleId = "IMMUTABILITY_CHECK",
                RuleCategory = "INDICATOR",
                IndicatorOrConcept = "RSI",
                Timeframe = "M15",
                Operator = "<",
                LeftOperand = "RSI_14",
                RightOperand = "30",
                ParametersJson = originalParameters,
                EvaluationOrder = 1
            };

            var rules = new List<StrategyRule> { rule };
            validator.ValidateRules(rules, "M15");

            Assert.Equal("IMMUTABILITY_CHECK", rule.RuleId);
            Assert.Equal(originalParameters, rule.ParametersJson);
            Assert.Equal(1, rule.EvaluationOrder);
            Assert.Single(rules);
        }

        [Fact]
        public void ValidateVersion_ValidVersionWithRules_Passes()
        {
            var validator = new StrategyRuleValidator();
            var version = new StrategyVersion
            {
                PrimaryTimeframe = "M15",
                HigherTimeframe = "H1",
                DirectionBias = "LONG",
                MaxRiskPerTradePercent = 1.5m,
                TargetRMultiple = 2.0m,
                TargetSymbolsJson = "[\"EURUSD\", \"GBPUSD\"]",
                Rules = new List<StrategyRule>
                {
                    new StrategyRule
                    {
                        RuleId = "V_VALID_01",
                        RuleCategory = "INDICATOR",
                        IndicatorOrConcept = "EMA",
                        Timeframe = "M15",
                        Operator = ">",
                        LeftOperand = "CLOSE",
                        RightOperand = "EMA_50",
                        ParametersJson = "{\"period\": 50}",
                        EvaluationOrder = 1
                    }
                }
            };

            var result = validator.ValidateVersion(version);

            Assert.True(result.IsValid);
            Assert.Empty(result.Errors);
        }

        [Fact]
        public void ValidateVersion_InvalidDirectionBias_Fails()
        {
            var validator = new StrategyRuleValidator();
            var version = new StrategyVersion
            {
                PrimaryTimeframe = "M15",
                DirectionBias = "SIDEWAYS_ONLY", // Invalid direction bias
                Rules = new List<StrategyRule>
                {
                    new StrategyRule
                    {
                        RuleId = "V_INVALID_BIAS",
                        RuleCategory = "INDICATOR",
                        IndicatorOrConcept = "EMA",
                        Timeframe = "M15",
                        Operator = ">",
                        LeftOperand = "CLOSE",
                        RightOperand = "EMA_20",
                        ParametersJson = "{\"period\": 20}",
                        EvaluationOrder = 1
                    }
                }
            };

            var result = validator.ValidateVersion(version);

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, e => e.ErrorCode == "DIRECTION_BIAS_INVALID");
        }

        #endregion

        #region Phase C & D: Lifecycle & Activation Integration Tests (MyTradeLab_Test ONLY)

        private (Strategy strategy, StrategyVersion version) CreateIsolatedTestStrategy(string initialState, int? ownerStaffLoginId = 1, bool addValidRules = true)
        {
            using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
            {
                var strat = new Strategy
                {
                    Name = $"INTEG_TEST_{Guid.NewGuid().ToString("N").Substring(0, 8)}",
                    Description = "Strategy for lifecycle integration test",
                    Timeframe = "M15",
                    Status = 1,
                    CreatedBy = ownerStaffLoginId,
                    CreatedDate = DateTime.UtcNow
                };
                db.Strategies.Add(strat);
                db.SaveChanges();

                var version = new StrategyVersion
                {
                    StrategyId = strat.StrategyId,
                    VersionNumber = 1,
                    LifecycleState = initialState,
                    PrimaryTimeframe = "M15",
                    HigherTimeframe = "H1",
                    DirectionBias = "LONG",
                    MaxRiskPerTradePercent = 1.0m,
                    TargetRMultiple = 2.0m,
                    TargetSymbolsJson = "[\"EURUSD\"]",
                    CreatedAtUtc = DateTime.UtcNow,
                    CreatedBy = ownerStaffLoginId ?? 1
                };
                db.StrategyVersions.Add(version);
                db.SaveChanges();

                if (addValidRules)
                {
                    var rule = new StrategyRule
                    {
                        StrategyVersionId = version.StrategyVersionId,
                        RuleId = $"RULE_{strat.StrategyId}_01",
                        RuleCategory = "INDICATOR",
                        IndicatorOrConcept = "EMA",
                        Timeframe = "M15",
                        Operator = ">",
                        LeftOperand = "CLOSE",
                        RightOperand = "EMA_20",
                        ParametersJson = "{\"period\": 20}",
                        IsRequired = true,
                        EvaluationOrder = 1
                    };
                    db.StrategyRules.Add(rule);
                    db.SaveChanges();
                }

                // Initial audit record
                var audit = new StrategyVersionAudit
                {
                    StrategyVersionId = version.StrategyVersionId,
                    FromState = "NONE",
                    ToState = initialState,
                    ActionBy = ownerStaffLoginId ?? 1,
                    ActionAtUtc = DateTime.UtcNow,
                    ReasonOrNote = "Initial test setup"
                };
                db.StrategyVersionAudits.Add(audit);
                db.SaveChanges();

                return (strat, version);
            }
        }

        private void CleanupIsolatedTestStrategy(int strategyId)
        {
            using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
            {
                var strat = db.Strategies.Include(s => s.Versions).FirstOrDefault(s => s.StrategyId == strategyId);
                if (strat == null) return;

                // Clear pointer first to break FK
                strat.ActiveVersionId = null;
                db.SaveChanges();

                var versionIds = strat.Versions.Select(v => v.StrategyVersionId).ToList();

                // 1. Delete audits
                var audits = db.StrategyVersionAudits.Where(a => versionIds.Contains(a.StrategyVersionId)).ToList();
                if (audits.Any())
                {
                    db.StrategyVersionAudits.RemoveRange(audits);
                    db.SaveChanges();
                }

                // 2. Delete rules
                var rules = db.StrategyRules.Where(r => versionIds.Contains(r.StrategyVersionId)).ToList();
                if (rules.Any())
                {
                    db.StrategyRules.RemoveRange(rules);
                    db.SaveChanges();
                }

                // 3. Delete versions
                var versions = db.StrategyVersions.Where(v => v.StrategyId == strategyId).ToList();
                if (versions.Any())
                {
                    db.StrategyVersions.RemoveRange(versions);
                    db.SaveChanges();
                }

                // 4. Delete strategy
                db.Strategies.Remove(strat);
                db.SaveChanges();
            }
        }

        [Fact]
        public void TransitionState_DraftToPendingReview_WithValidRules_Succeeds()
        {
            var (strat, version) = CreateIsolatedTestStrategy("DRAFT", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                var result = service.TransitionState(version.StrategyVersionId, "PENDING_REVIEW", actorStaffLoginId: 1);

                Assert.True(result.IsSuccess);
                Assert.Equal("DRAFT", result.FromState);
                Assert.Equal("PENDING_REVIEW", result.ToState);

                // Verify persisted state
                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    var updated = db.StrategyVersions.First(v => v.StrategyVersionId == version.StrategyVersionId);
                    Assert.Equal("PENDING_REVIEW", updated.LifecycleState);
                }
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void TransitionState_DraftToPendingReview_WithInvalidRules_IsRejected()
        {
            var (strat, version) = CreateIsolatedTestStrategy("DRAFT", ownerStaffLoginId: 1, addValidRules: false); // No rules -> invalid!
            try
            {
                var service = CreateLifecycleService();
                var result = service.TransitionState(version.StrategyVersionId, "PENDING_REVIEW", actorStaffLoginId: 1);

                Assert.False(result.IsSuccess);
                Assert.Equal("VALIDATION_FAILED", result.ErrorCode);

                // Verify state remained DRAFT
                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    var current = db.StrategyVersions.First(v => v.StrategyVersionId == version.StrategyVersionId);
                    Assert.Equal("DRAFT", current.LifecycleState);
                }
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void TransitionState_PendingReviewToApproved_WhenAuthorized_Succeeds()
        {
            var (strat, version) = CreateIsolatedTestStrategy("PENDING_REVIEW", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                var result = service.TransitionState(version.StrategyVersionId, "APPROVED", actorStaffLoginId: 1);

                Assert.True(result.IsSuccess);
                Assert.Equal("APPROVED", result.ToState);

                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    var updated = db.StrategyVersions.First(v => v.StrategyVersionId == version.StrategyVersionId);
                    Assert.Equal("APPROVED", updated.LifecycleState);
                    Assert.Equal(1, updated.ApprovedBy);
                    Assert.NotNull(updated.ApprovedAtUtc);
                }
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void TransitionState_PendingReviewToApproved_WhenUnauthorized_IsRejected()
        {
            var (strat, version) = CreateIsolatedTestStrategy("PENDING_REVIEW", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                // User 999 is not owner and not super admin
                var result = service.TransitionState(version.StrategyVersionId, "APPROVED", actorStaffLoginId: 999);

                Assert.False(result.IsSuccess);
                Assert.Equal("FORBIDDEN", result.ErrorCode);

                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    var current = db.StrategyVersions.First(v => v.StrategyVersionId == version.StrategyVersionId);
                    Assert.Equal("PENDING_REVIEW", current.LifecycleState);
                }
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void ActivateVersion_ApprovedToActive_Succeeds_UpdatesStrategyActiveVersionId()
        {
            var (strat, version) = CreateIsolatedTestStrategy("APPROVED", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                var result = service.ActivateVersion(strat.StrategyId, version.StrategyVersionId, actorStaffLoginId: 1);

                Assert.True(result.IsSuccess);
                Assert.Equal("ACTIVE", result.ToState);

                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    var updatedStrat = db.Strategies.First(s => s.StrategyId == strat.StrategyId);
                    var updatedVersion = db.StrategyVersions.First(v => v.StrategyVersionId == version.StrategyVersionId);

                    Assert.Equal(version.StrategyVersionId, updatedStrat.ActiveVersionId);
                    Assert.Equal("ACTIVE", updatedVersion.LifecycleState);
                    Assert.NotNull(updatedVersion.ActivatedAtUtc);
                }
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void TransitionState_IllegalTransition_DraftToActive_IsRejected()
        {
            var (strat, version) = CreateIsolatedTestStrategy("DRAFT", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                // Attempt direct jump from DRAFT to ACTIVE
                var result = service.TransitionState(version.StrategyVersionId, "ACTIVE", actorStaffLoginId: 1);

                // DRAFT to ACTIVE must be rejected by lifecycle transition matrix
                Assert.False(result.IsSuccess);
                Assert.True(result.ErrorCode == "ILLEGAL_TRANSITION" || result.ErrorCode == "ILLEGAL_ACTIVATION_STATE");

                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    var current = db.StrategyVersions.First(v => v.StrategyVersionId == version.StrategyVersionId);
                    Assert.Equal("DRAFT", current.LifecycleState);
                }
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void TransitionState_IllegalTransition_ArchivedToActive_IsRejected()
        {
            var (strat, version) = CreateIsolatedTestStrategy("ARCHIVED", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                var result = service.TransitionState(version.StrategyVersionId, "ACTIVE", actorStaffLoginId: 1);

                Assert.False(result.IsSuccess);
                Assert.Equal("ILLEGAL_TRANSITION", result.ErrorCode);
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void TransitionState_IllegalTransition_SupersededToActive_IsRejected()
        {
            var (strat, version) = CreateIsolatedTestStrategy("SUPERSEDED", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                var result = service.ActivateVersion(strat.StrategyId, version.StrategyVersionId, actorStaffLoginId: 1);

                Assert.False(result.IsSuccess);
                Assert.Equal("ILLEGAL_ACTIVATION_STATE", result.ErrorCode);
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void PauseActiveVersion_ActiveToPaused_Succeeds_ClearsActiveVersionId()
        {
            var (strat, version) = CreateIsolatedTestStrategy("APPROVED", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                // 1. Activate
                var actResult = service.ActivateVersion(strat.StrategyId, version.StrategyVersionId, actorStaffLoginId: 1);
                Assert.True(actResult.IsSuccess);

                // 2. Pause
                var pauseResult = service.PauseActiveVersion(strat.StrategyId, actorStaffLoginId: 1);
                Assert.True(pauseResult.IsSuccess);
                Assert.Equal("PAUSED", pauseResult.ToState);

                // 3. Verify in DB: ActiveVersionId is null, LifecycleState is PAUSED
                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    var updatedStrat = db.Strategies.First(s => s.StrategyId == strat.StrategyId);
                    var updatedVersion = db.StrategyVersions.First(v => v.StrategyVersionId == version.StrategyVersionId);

                    Assert.Null(updatedStrat.ActiveVersionId);
                    Assert.Equal("PAUSED", updatedVersion.LifecycleState);
                }
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void ActivateVersion_ActiveToSuperseded_WhenNewVersionActivated_Succeeds()
        {
            var (strat, v1) = CreateIsolatedTestStrategy("APPROVED", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                // 1. Activate v1
                var act1 = service.ActivateVersion(strat.StrategyId, v1.StrategyVersionId, actorStaffLoginId: 1);
                Assert.True(act1.IsSuccess);

                // 2. Create v2 in APPROVED state
                StrategyVersion v2;
                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    v2 = new StrategyVersion
                    {
                        StrategyId = strat.StrategyId,
                        VersionNumber = 2,
                        LifecycleState = "APPROVED",
                        PrimaryTimeframe = "M15",
                        DirectionBias = "LONG",
                        TargetSymbolsJson = "[\"EURUSD\"]",
                        CreatedAtUtc = DateTime.UtcNow,
                        CreatedBy = 1
                    };
                    db.StrategyVersions.Add(v2);
                    db.SaveChanges();

                    var rule = new StrategyRule
                    {
                        StrategyVersionId = v2.StrategyVersionId,
                        RuleId = $"RULE_{strat.StrategyId}_V2",
                        RuleCategory = "INDICATOR",
                        IndicatorOrConcept = "RSI",
                        Timeframe = "M15",
                        Operator = "<",
                        LeftOperand = "RSI_14",
                        RightOperand = "35",
                        ParametersJson = "{\"period\": 14}",
                        EvaluationOrder = 1
                    };
                    db.StrategyRules.Add(rule);
                    db.SaveChanges();
                }

                // 3. Activate v2
                var act2 = service.ActivateVersion(strat.StrategyId, v2.StrategyVersionId, actorStaffLoginId: 1);
                Assert.True(act2.IsSuccess);

                // 4. Verify v1 is SUPERSEDED, v2 is ACTIVE, ActiveVersionId == v2
                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    var updatedStrat = db.Strategies.First(s => s.StrategyId == strat.StrategyId);
                    var updatedV1 = db.StrategyVersions.First(v => v.StrategyVersionId == v1.StrategyVersionId);
                    var updatedV2 = db.StrategyVersions.First(v => v.StrategyVersionId == v2.StrategyVersionId);

                    Assert.Equal(v2.StrategyVersionId, updatedStrat.ActiveVersionId);
                    Assert.Equal("SUPERSEDED", updatedV1.LifecycleState);
                    Assert.NotNull(updatedV1.SupersededAtUtc);
                    Assert.Equal("ACTIVE", updatedV2.LifecycleState);
                }
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void TransitionState_SupersededState_IsImmutable()
        {
            var (strat, version) = CreateIsolatedTestStrategy("SUPERSEDED", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                var result = service.TransitionState(version.StrategyVersionId, "DRAFT", actorStaffLoginId: 1);

                Assert.False(result.IsSuccess);
                Assert.Equal("ILLEGAL_TRANSITION", result.ErrorCode);
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void TransitionState_ArchivedState_IsTerminal()
        {
            var (strat, version) = CreateIsolatedTestStrategy("ARCHIVED", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                var result = service.TransitionState(version.StrategyVersionId, "PENDING_REVIEW", actorStaffLoginId: 1);

                Assert.False(result.IsSuccess);
                Assert.Equal("ILLEGAL_TRANSITION", result.ErrorCode);
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void TransitionState_LegacyReviewRequired_IsImmutable()
        {
            var (strat, version) = CreateIsolatedTestStrategy("LEGACY_REVIEW_REQUIRED", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                var result = service.TransitionState(version.StrategyVersionId, "DRAFT", actorStaffLoginId: 1);

                Assert.False(result.IsSuccess);
                Assert.Equal("LEGACY_IMMUTABLE", result.ErrorCode);
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void LifecycleService_AuditRecordCreatedOnSuccess()
        {
            var (strat, version) = CreateIsolatedTestStrategy("DRAFT", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                var result = service.TransitionState(version.StrategyVersionId, "PENDING_REVIEW", actorStaffLoginId: 1, reasonOrNote: "Audit record verification note");

                Assert.True(result.IsSuccess);

                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    var audits = db.StrategyVersionAudits
                        .Where(a => a.StrategyVersionId == version.StrategyVersionId)
                        .OrderByDescending(a => a.AuditId)
                        .ToList();

                    Assert.True(audits.Count >= 2);
                    var latestAudit = audits.First();
                    Assert.Equal("DRAFT", latestAudit.FromState);
                    Assert.Equal("PENDING_REVIEW", latestAudit.ToState);
                    Assert.Equal(1, latestAudit.ActionBy);
                    Assert.Equal("Audit record verification note", latestAudit.ReasonOrNote);
                }
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void LifecycleService_NoAuditRecordCreatedOnFailure()
        {
            var (strat, version) = CreateIsolatedTestStrategy("DRAFT", ownerStaffLoginId: 1, addValidRules: false); // Invalid -> failure
            try
            {
                int countBefore;
                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    countBefore = db.StrategyVersionAudits.Count(a => a.StrategyVersionId == version.StrategyVersionId);
                }

                var service = CreateLifecycleService();
                var result = service.TransitionState(version.StrategyVersionId, "PENDING_REVIEW", actorStaffLoginId: 1);

                Assert.False(result.IsSuccess);

                int countAfter;
                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    countAfter = db.StrategyVersionAudits.Count(a => a.StrategyVersionId == version.StrategyVersionId);
                }

                // Audit row count must NOT increase on failed validation / failed transition
                Assert.Equal(countBefore, countAfter);
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void ActivateVersion_AtomicSupersession_OfPreviousActiveVersion()
        {
            var (strat, v1) = CreateIsolatedTestStrategy("APPROVED", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                var act1 = service.ActivateVersion(strat.StrategyId, v1.StrategyVersionId, actorStaffLoginId: 1);
                Assert.True(act1.IsSuccess);

                // Add v2
                StrategyVersion v2;
                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    v2 = new StrategyVersion
                    {
                        StrategyId = strat.StrategyId,
                        VersionNumber = 2,
                        LifecycleState = "APPROVED",
                        PrimaryTimeframe = "M15",
                        DirectionBias = "SHORT",
                        TargetSymbolsJson = "[\"GBPUSD\"]",
                        CreatedAtUtc = DateTime.UtcNow,
                        CreatedBy = 1
                    };
                    db.StrategyVersions.Add(v2);
                    db.SaveChanges();

                    var rule = new StrategyRule
                    {
                        StrategyVersionId = v2.StrategyVersionId,
                        RuleId = $"RULE_{strat.StrategyId}_V2_SHORT",
                        RuleCategory = "INDICATOR",
                        IndicatorOrConcept = "EMA",
                        Timeframe = "M15",
                        Operator = "<",
                        LeftOperand = "CLOSE",
                        RightOperand = "EMA_50",
                        ParametersJson = "{\"period\": 50}",
                        EvaluationOrder = 1
                    };
                    db.StrategyRules.Add(rule);
                    db.SaveChanges();
                }

                var act2 = service.ActivateVersion(strat.StrategyId, v2.StrategyVersionId, actorStaffLoginId: 1);
                Assert.True(act2.IsSuccess);

                // Ensure exactly ONE active version exists for this strategy
                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    var activeVersions = db.StrategyVersions
                        .Where(v => v.StrategyId == strat.StrategyId && v.LifecycleState == "ACTIVE")
                        .ToList();

                    Assert.Single(activeVersions);
                    Assert.Equal(v2.StrategyVersionId, activeVersions[0].StrategyVersionId);
                }
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void LifecycleService_CrossUserOwnership_Rejected()
        {
            var (strat, version) = CreateIsolatedTestStrategy("DRAFT", ownerStaffLoginId: 10, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                // User 20 attempts to transition user 10's strategy
                var result = service.TransitionState(version.StrategyVersionId, "PENDING_REVIEW", actorStaffLoginId: 20);

                Assert.False(result.IsSuccess);
                Assert.Equal("FORBIDDEN", result.ErrorCode);
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void ActivateVersion_VersionStrategyMismatch_Rejected()
        {
            var (strat1, v1) = CreateIsolatedTestStrategy("APPROVED", ownerStaffLoginId: 1, addValidRules: true);
            var (strat2, v2) = CreateIsolatedTestStrategy("APPROVED", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                // Attempt to activate v2 under strat1 (cross-strategy mismatch)
                var result = service.ActivateVersion(strat1.StrategyId, v2.StrategyVersionId, actorStaffLoginId: 1);

                Assert.False(result.IsSuccess);
                Assert.Equal("VERSION_MISMATCH", result.ErrorCode);
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat1.StrategyId);
                CleanupIsolatedTestStrategy(strat2.StrategyId);
            }
        }

        [Fact]
        public void RuleImmutability_AttemptToModifyRulesOnNonDraft_Rejected()
        {
            var (strat, version) = CreateIsolatedTestStrategy("APPROVED", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                var newRules = new List<StrategyRule>
                {
                    new StrategyRule
                    {
                        RuleId = "ATTEMPTED_TAMPER_01",
                        RuleCategory = "INDICATOR",
                        IndicatorOrConcept = "EMA",
                        Timeframe = "M15",
                        Operator = ">",
                        LeftOperand = "CLOSE",
                        RightOperand = "EMA_9",
                        ParametersJson = "{\"period\": 9}"
                    }
                };

                // Updating rules on APPROVED version must be rejected
                var updateResult = service.UpdateRules(version.StrategyVersionId, newRules, actorStaffLoginId: 1);

                Assert.False(updateResult.IsSuccess);
                Assert.Equal("RULE_IMMUTABILITY_VIOLATION", updateResult.ErrorCode);

                bool canModify = service.CanModifyRules(version.StrategyVersionId, out string failureReason);
                Assert.False(canModify);
                Assert.NotNull(failureReason);
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void RuleImmutability_AttemptToModifyRulesOnDraft_Succeeds()
        {
            var (strat, version) = CreateIsolatedTestStrategy("DRAFT", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                var newRules = new List<StrategyRule>
                {
                    new StrategyRule
                    {
                        RuleId = "NEW_DRAFT_RULE_01",
                        RuleCategory = "INDICATOR",
                        IndicatorOrConcept = "RSI",
                        Timeframe = "M15",
                        Operator = "<",
                        LeftOperand = "RSI_14",
                        RightOperand = "25",
                        ParametersJson = "{\"period\": 14}",
                        EvaluationOrder = 1
                    }
                };

                var updateResult = service.UpdateRules(version.StrategyVersionId, newRules, actorStaffLoginId: 1);

                Assert.True(updateResult.IsSuccess);

                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    var rules = db.StrategyRules.Where(r => r.StrategyVersionId == version.StrategyVersionId).ToList();
                    Assert.Single(rules);
                    Assert.Equal("NEW_DRAFT_RULE_01", rules[0].RuleId);
                }
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        #region Phase 1B.2 Step 2 Remediation: Security & Concurrency Verification Tests

        [Fact]
        public void Lifecycle_NullOwner_GlobalTemplate_AccessRejectedForNormalUser()
        {
            // Scenario 1: NULL owner strategy treated strictly as System Global Template.
            // Normal user (actorStaffLoginId: 2, RoleId: 2) must be rejected with FORBIDDEN.
            var (strat, version) = CreateIsolatedTestStrategy("DRAFT", ownerStaffLoginId: null, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();

                // 1. TransitionState must fail with FORBIDDEN
                var transitionResult = service.TransitionState(version.StrategyVersionId, "PENDING_REVIEW", actorStaffLoginId: 2);
                Assert.False(transitionResult.IsSuccess);
                Assert.Equal("FORBIDDEN", transitionResult.ErrorCode);
                Assert.Contains("Global template", transitionResult.Message);

                // 2. UpdateRules must fail with FORBIDDEN
                var newRules = new List<StrategyRule>
                {
                    new StrategyRule
                    {
                        RuleId = "TAMPER_RULE_01",
                        RuleCategory = "INDICATOR",
                        IndicatorOrConcept = "RSI",
                        Timeframe = "M15",
                        Operator = "<",
                        LeftOperand = "RSI_14",
                        RightOperand = "30",
                        ParametersJson = "{\"period\": 14}"
                    }
                };
                var updateResult = service.UpdateRules(version.StrategyVersionId, newRules, actorStaffLoginId: 2);
                Assert.False(updateResult.IsSuccess);
                Assert.Equal("FORBIDDEN", updateResult.ErrorCode);
                Assert.Contains("Global template", updateResult.Message);

                // 3. ActivateVersion must fail with FORBIDDEN
                var activateResult = service.ActivateVersion(strat.StrategyId, version.StrategyVersionId, actorStaffLoginId: 2);
                Assert.False(activateResult.IsSuccess);
                Assert.Equal("FORBIDDEN", activateResult.ErrorCode);

                // 4. PauseActiveVersion must fail with FORBIDDEN
                var pauseResult = service.PauseActiveVersion(strat.StrategyId, actorStaffLoginId: 2);
                Assert.False(pauseResult.IsSuccess);
                Assert.Equal("FORBIDDEN", pauseResult.ErrorCode);
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void Lifecycle_NullOwner_GlobalTemplate_AllowedForSuperAdmin()
        {
            // Scenario 2: SuperAdmin (actorStaffLoginId: 1, RoleId: 1) has administrative oversight
            // and is permitted to manage global templates.
            var (strat, version) = CreateIsolatedTestStrategy("DRAFT", ownerStaffLoginId: null, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();

                var transitionResult = service.TransitionState(version.StrategyVersionId, "PENDING_REVIEW", actorStaffLoginId: 1);
                Assert.True(transitionResult.IsSuccess);
                Assert.Equal("PENDING_REVIEW", transitionResult.ToState);
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void Lifecycle_NonAdminActor_CannotElevatePrivilege_ServerAuthorizationEnforced()
        {
            // Scenario 3: Non-admin actors cannot elevate privilege.
            // Server authoritatively verifies RoleId in dbo.StaffLoginRole for the given actor.
            var (strat, version) = CreateIsolatedTestStrategy("DRAFT", ownerStaffLoginId: 10, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();

                // Actor 2 (trader_demo, RoleId: 2) attempts to transition user 10's strategy
                var transitionResult = service.TransitionState(version.StrategyVersionId, "PENDING_REVIEW", actorStaffLoginId: 2);

                Assert.False(transitionResult.IsSuccess);
                Assert.Equal("FORBIDDEN", transitionResult.ErrorCode);
                Assert.Contains("Access Denied", transitionResult.Message);

                // Actor 2 attempts UpdateRules on user 10's strategy
                var updateResult = service.UpdateRules(version.StrategyVersionId, new List<StrategyRule>(), actorStaffLoginId: 2);
                Assert.False(updateResult.IsSuccess);
                Assert.Equal("FORBIDDEN", updateResult.ErrorCode);
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void Lifecycle_CrossUserAccess_TransitionAndRuleUpdate_Rejected()
        {
            // Scenario 4: User isolation - User B cannot modify or transition User A's strategy
            var (strat, version) = CreateIsolatedTestStrategy("DRAFT", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();

                var updateResult = service.UpdateRules(version.StrategyVersionId, new List<StrategyRule>(), actorStaffLoginId: 2);
                Assert.False(updateResult.IsSuccess);
                Assert.Equal("FORBIDDEN", updateResult.ErrorCode);
                Assert.Contains("You do not own this strategy", updateResult.Message);
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void Lifecycle_DisabledStaffLogin_CannotObtainSuperAdmin_Denied()
        {
            // Verify that disabled accounts (Status == 0) cannot exercise SuperAdmin privilege
            int testStaffLoginId = 0;
            string testUserName = $"dis_{Guid.NewGuid().ToString("N").Substring(0, 6)}";
            using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
            {
                db.Database.ExecuteSqlCommand(
                    "INSERT INTO dbo.StaffLogin (StaffId, UserName, LoginPassword, Status, CreatedDate) VALUES (1, @p0, 'pwd', 0, GETUTCDATE())",
                    testUserName
                );
                testStaffLoginId = db.Database.SqlQuery<int>("SELECT CAST(IDENT_CURRENT('dbo.StaffLogin') AS INT)").FirstOrDefault();

                db.Database.ExecuteSqlCommand(
                    "INSERT INTO dbo.StaffLoginRole (StaffLoginId, RoleId, UpdatedDate) VALUES (@p0, 1, GETUTCDATE())",
                    testStaffLoginId
                );
            }

            var (strat, version) = CreateIsolatedTestStrategy("DRAFT", ownerStaffLoginId: null, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                var result = service.TransitionState(version.StrategyVersionId, "PENDING_REVIEW", actorStaffLoginId: testStaffLoginId);

                Assert.False(result.IsSuccess);
                Assert.Equal("FORBIDDEN", result.ErrorCode);
                Assert.Contains("inactive or disabled", result.Message);
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    db.Database.ExecuteSqlCommand("DELETE FROM dbo.StaffLoginRole WHERE StaffLoginId = @p0", testStaffLoginId);
                    db.Database.ExecuteSqlCommand("DELETE FROM dbo.StaffLogin WHERE StaffLoginId = @p0", testStaffLoginId);
                }
            }
        }

        [Fact]
        public async System.Threading.Tasks.Task Lifecycle_Concurrent_RuleUpdate_Vs_DraftToPendingReview_Race()
        {
            // Scenario 6: Concurrent rule update vs DRAFT-to-PENDING_REVIEW transition race.
            // Uses a synchronization barrier (ManualResetEventSlim) to release both operations simultaneously.
            var (strat, version) = CreateIsolatedTestStrategy("DRAFT", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service1 = CreateLifecycleService();
                var service2 = CreateLifecycleService();

                var updatedRules = new List<StrategyRule>
                {
                    new StrategyRule
                    {
                        RuleId = "CONCURRENT_RULE_01",
                        RuleCategory = "INDICATOR",
                        IndicatorOrConcept = "RSI",
                        Timeframe = "M15",
                        Operator = "<",
                        LeftOperand = "RSI_14",
                        RightOperand = "28",
                        ParametersJson = "{\"period\": 14}",
                        IsRequired = true,
                        EvaluationOrder = 1
                    }
                };

                using (var releaseGate = new System.Threading.ManualResetEventSlim(false))
                {
                    var taskTransition = System.Threading.Tasks.Task.Run(() =>
                    {
                        releaseGate.Wait();
                        return service1.TransitionState(version.StrategyVersionId, "PENDING_REVIEW", actorStaffLoginId: 1);
                    });

                    var taskUpdate = System.Threading.Tasks.Task.Run(() =>
                    {
                        releaseGate.Wait();
                        return service2.UpdateRules(version.StrategyVersionId, updatedRules, actorStaffLoginId: 1);
                    });

                    // Deliberately release operations simultaneously
                    releaseGate.Set();

                    await System.Threading.Tasks.Task.WhenAll(taskTransition, taskUpdate);

                    var transResult = await taskTransition;
                    var updateResult = await taskUpdate;

                    // Exactly one of the two outcomes is valid:
                    // Outcome A: Update finished first (UpdateRules: Success), then TransitionState succeeded (State: PENDING_REVIEW).
                    // Outcome B: Transition finished first (State: PENDING_REVIEW), then UpdateRules was rejected with RULE_IMMUTABILITY_VIOLATION.
                    using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                    {
                        var finalVersion = db.StrategyVersions.Include(v => v.Rules).First(v => v.StrategyVersionId == version.StrategyVersionId);
                        if (updateResult.IsSuccess)
                        {
                            Assert.Contains(finalVersion.Rules, r => r.RuleId == "CONCURRENT_RULE_01");
                        }
                        else
                        {
                            Assert.Equal("RULE_IMMUTABILITY_VIOLATION", updateResult.ErrorCode);
                            Assert.Equal("PENDING_REVIEW", finalVersion.LifecycleState);
                        }
                    }
                }
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public async System.Threading.Tasks.Task Lifecycle_Concurrent_ConflictingTransitions_SerializedAndConsistent()
        {
            // Scenario 7: Concurrent conflicting lifecycle transitions released via synchronization barrier.
            var (strat, version) = CreateIsolatedTestStrategy("DRAFT", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                int threadCount = 4;
                var tasks = new System.Threading.Tasks.Task<LifecycleTransitionResult>[threadCount];

                using (var barrier = new System.Threading.ManualResetEventSlim(false))
                {
                    for (int i = 0; i < threadCount; i++)
                    {
                        string target = (i % 2 == 0) ? "PENDING_REVIEW" : "ARCHIVED";
                        tasks[i] = System.Threading.Tasks.Task.Run(() =>
                        {
                            barrier.Wait();
                            var svc = CreateLifecycleService();
                            return svc.TransitionState(version.StrategyVersionId, target, actorStaffLoginId: 1);
                        });
                    }

                    // Release all threads simultaneously
                    barrier.Set();

                    var results = await System.Threading.Tasks.Task.WhenAll(tasks);

                    int successCount = results.Count(r => r.IsSuccess);
                    int failCount = results.Count(r => !r.IsSuccess);

                    // At least one succeeded, and any conflicting subsequent transition from non-DRAFT state is rejected
                    Assert.True(successCount >= 1);
                    Assert.True(failCount >= 1);

                    // Verify DB final state is valid and not corrupted
                    using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                    {
                        var finalVersion = db.StrategyVersions.First(v => v.StrategyVersionId == version.StrategyVersionId);
                        Assert.True(finalVersion.LifecycleState == "PENDING_REVIEW" || finalVersion.LifecycleState == "ARCHIVED");
                    }
                }
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public async System.Threading.Tasks.Task Lifecycle_Concurrent_SimultaneousActivations_OfTwoVersions_MaintainsSingleActivePointer()
        {
            // Scenario 8: Simultaneous activation attempts for two approved versions of the same strategy.
            // Uses a synchronization barrier to release both activation requests concurrently.
            var (strat, v1) = CreateIsolatedTestStrategy("APPROVED", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                StrategyVersion v2;
                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    v2 = new StrategyVersion
                    {
                        StrategyId = strat.StrategyId,
                        VersionNumber = 2,
                        LifecycleState = "APPROVED",
                        PrimaryTimeframe = "M15",
                        DirectionBias = "SHORT",
                        TargetSymbolsJson = "[\"GBPUSD\"]",
                        CreatedAtUtc = DateTime.UtcNow,
                        CreatedBy = 1
                    };
                    db.StrategyVersions.Add(v2);
                    db.SaveChanges();

                    var rule2 = new StrategyRule
                    {
                        StrategyVersionId = v2.StrategyVersionId,
                        RuleId = $"RULE_{strat.StrategyId}_V2_CONC",
                        RuleCategory = "INDICATOR",
                        IndicatorOrConcept = "EMA",
                        Timeframe = "M15",
                        Operator = "<",
                        LeftOperand = "CLOSE",
                        RightOperand = "EMA_50",
                        ParametersJson = "{\"period\": 50}",
                        IsRequired = true,
                        EvaluationOrder = 1
                    };
                    db.StrategyRules.Add(rule2);
                    db.SaveChanges();
                }

                using (var barrier = new System.Threading.ManualResetEventSlim(false))
                {
                    var task1 = System.Threading.Tasks.Task.Run(() =>
                    {
                        barrier.Wait();
                        var svc1 = CreateLifecycleService();
                        return svc1.ActivateVersion(strat.StrategyId, v1.StrategyVersionId, actorStaffLoginId: 1);
                    });

                    var task2 = System.Threading.Tasks.Task.Run(() =>
                    {
                        barrier.Wait();
                        var svc2 = CreateLifecycleService();
                        return svc2.ActivateVersion(strat.StrategyId, v2.StrategyVersionId, actorStaffLoginId: 1);
                    });

                    // Release both tasks together
                    barrier.Set();

                    await System.Threading.Tasks.Task.WhenAll(task1, task2);

                    var res1 = await task1;
                    var res2 = await task2;
                    Assert.NotNull(res1);
                    Assert.NotNull(res2);

                    // Verify INVARIANT: Exactly ONE active version exists, and Strategy.ActiveVersionId points to it
                    using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                    {
                        var finalStrat = db.Strategies.First(s => s.StrategyId == strat.StrategyId);
                        var activeVersions = db.StrategyVersions
                            .Where(v => v.StrategyId == strat.StrategyId && v.LifecycleState == "ACTIVE")
                            .ToList();

                        Assert.Single(activeVersions);
                        Assert.NotNull(finalStrat.ActiveVersionId);
                        Assert.Equal(activeVersions[0].StrategyVersionId, finalStrat.ActiveVersionId.Value);

                        var supersededVersions = db.StrategyVersions
                            .Where(v => v.StrategyId == strat.StrategyId && v.LifecycleState == "SUPERSEDED")
                            .ToList();
                        Assert.Single(supersededVersions);
                    }
                }
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public async System.Threading.Tasks.Task Lifecycle_Concurrent_Activation_Vs_Pause_MaintainsStateConsistency()
        {
            // Scenario 9: Activation versus pause concurrency with synchronization barrier.
            var (strat, v1) = CreateIsolatedTestStrategy("APPROVED", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var initialSvc = CreateLifecycleService();
                var initAct = initialSvc.ActivateVersion(strat.StrategyId, v1.StrategyVersionId, actorStaffLoginId: 1);
                Assert.True(initAct.IsSuccess);

                using (var barrier = new System.Threading.ManualResetEventSlim(false))
                {
                    var taskPause = System.Threading.Tasks.Task.Run(() =>
                    {
                        barrier.Wait();
                        var svc = CreateLifecycleService();
                        return svc.PauseActiveVersion(strat.StrategyId, actorStaffLoginId: 1);
                    });

                    var taskActivate = System.Threading.Tasks.Task.Run(() =>
                    {
                        barrier.Wait();
                        var svc = CreateLifecycleService();
                        return svc.ActivateVersion(strat.StrategyId, v1.StrategyVersionId, actorStaffLoginId: 1);
                    });

                    barrier.Set();

                    await System.Threading.Tasks.Task.WhenAll(taskPause, taskActivate);

                    using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                    {
                        var finalStrat = db.Strategies.First(s => s.StrategyId == strat.StrategyId);
                        var finalVersion = db.StrategyVersions.First(v => v.StrategyVersionId == v1.StrategyVersionId);

                        // If final version is ACTIVE, pointer must match. If PAUSED, pointer must be null.
                        if (finalVersion.LifecycleState == "ACTIVE")
                        {
                            Assert.Equal(v1.StrategyVersionId, finalStrat.ActiveVersionId);
                        }
                        else if (finalVersion.LifecycleState == "PAUSED")
                        {
                            Assert.Null(finalStrat.ActiveVersionId);
                        }
                    }
                }
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public async System.Threading.Tasks.Task Lifecycle_ExclusiveLockContention_SerializedSafely()
        {
            // Scenario 10: Genuine SQL Server lock contention and serialization test across independent transactions.
            var (strat, version) = CreateIsolatedTestStrategy("APPROVED", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                using (var conn1 = new System.Data.SqlClient.SqlConnection(IsolatedTestConnectionString))
                {
                    conn1.Open();
                    using (var tx1 = conn1.BeginTransaction(System.Data.IsolationLevel.RepeatableRead))
                    {
                        // Acquire exclusive lock on the Strategy row in transaction 1
                        using (var cmd1 = conn1.CreateCommand())
                        {
                            cmd1.Transaction = tx1;
                            cmd1.CommandText = "SELECT StrategyId FROM dbo.Strategy WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE StrategyId = @p0";
                            cmd1.Parameters.AddWithValue("@p0", strat.StrategyId);
                            cmd1.ExecuteScalar();
                        }

                        // Launch activation on background thread in independent connection
                        var activationTask = System.Threading.Tasks.Task.Run(() =>
                        {
                            var svc = CreateLifecycleService();
                            return svc.ActivateVersion(strat.StrategyId, version.StrategyVersionId, actorStaffLoginId: 1);
                        });

                        // Assert that activation is waiting/contending on the exclusive lock
                        await System.Threading.Tasks.Task.Delay(500);
                        Assert.False(activationTask.IsCompleted);

                        // Commit transaction 1, releasing the lock to the contending activation
                        tx1.Commit();

                        var actResult = await activationTask;
                        Assert.True(actResult.IsSuccess);
                    }
                }

                // Verify final invariant
                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    var finalStrat = db.Strategies.First(s => s.StrategyId == strat.StrategyId);
                    Assert.Equal(version.StrategyVersionId, finalStrat.ActiveVersionId);
                }
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void Lifecycle_ParameterValidationAndRollback_HandledGracefully()
        {
            // Parameter validation and error handling test
            var service = CreateLifecycleService();

            // Non-existent version
            var result = service.TransitionState(999999, "PENDING_REVIEW", actorStaffLoginId: 1);
            Assert.False(result.IsSuccess);
            Assert.Equal("NOT_FOUND", result.ErrorCode);

            // Invalid actor ID
            var anonResult = service.TransitionState(1, "PENDING_REVIEW", actorStaffLoginId: 0);
            Assert.False(anonResult.IsSuccess);
            Assert.Equal("UNAUTHORIZED", anonResult.ErrorCode);
        }

        [Fact]
        public void Lifecycle_AuditHistory_ConsistencyAfterOperations()
        {
            // Scenario 11: Audit history consistency
            var (strat, version) = CreateIsolatedTestStrategy("DRAFT", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();

                service.TransitionState(version.StrategyVersionId, "PENDING_REVIEW", actorStaffLoginId: 1, reasonOrNote: "Audit test review");
                service.TransitionState(version.StrategyVersionId, "APPROVED", actorStaffLoginId: 1, reasonOrNote: "Audit test approved");

                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    var audits = db.StrategyVersionAudits
                        .Where(a => a.StrategyVersionId == version.StrategyVersionId)
                        .OrderBy(a => a.AuditId)
                        .ToList();

                    // Initial setup + 2 transitions = at least 3 audit entries
                    Assert.True(audits.Count >= 3);
                    Assert.Contains(audits, a => a.ToState == "PENDING_REVIEW");
                    Assert.Contains(audits, a => a.ToState == "APPROVED");
                    Assert.All(audits, a => Assert.True(a.ActionAtUtc > DateTime.MinValue));
                }
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        [Fact]
        public void Lifecycle_ActiveVersionPointer_AndMetadataIntegrity()
        {
            // Scenario 12: Activation pointer and approval metadata
            var (strat, version) = CreateIsolatedTestStrategy("APPROVED", ownerStaffLoginId: 1, addValidRules: true);
            try
            {
                var service = CreateLifecycleService();
                var actResult = service.ActivateVersion(strat.StrategyId, version.StrategyVersionId, actorStaffLoginId: 1);

                Assert.True(actResult.IsSuccess);

                using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
                {
                    var finalStrat = db.Strategies.First(s => s.StrategyId == strat.StrategyId);
                    var finalVersion = db.StrategyVersions.First(v => v.StrategyVersionId == version.StrategyVersionId);

                    Assert.Equal(version.StrategyVersionId, finalStrat.ActiveVersionId);
                    Assert.Equal("ACTIVE", finalVersion.LifecycleState);
                    Assert.NotNull(finalVersion.ActivatedAtUtc);
                }
            }
            finally
            {
                CleanupIsolatedTestStrategy(strat.StrategyId);
            }
        }

        #endregion

        #endregion
    }
}
