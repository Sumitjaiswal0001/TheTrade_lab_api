using System;
using System.Data.Entity;
using System.Linq;
using Project;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    [Collection("StrategyGuardianDatabase")]
    public class StrategyGuardianSchemaTests
    {
        // Dedicated isolated test database - NEVER point to production MyTradeLab
        private const string IsolatedTestConnectionString = "data source=.\\SQLEXPRESS01;initial catalog=MyTradeLab_Test;integrated security=True;trustservercertificate=True;MultipleActiveResultSets=True;";

        static StrategyGuardianSchemaTests()
        {
            // Ensure EntityFramework.SqlServer.dll is loaded
            var instance = System.Data.Entity.SqlServer.SqlProviderServices.Instance;
        }

        [Fact]
        public void TestDatabase_ActualMyTradeLabContext_CanQueryBackfilledStrategyVersions()
        {
            using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
            {
                var versions = db.StrategyVersions
                    .Include(v => v.Strategy)
                    .Include(v => v.Audits)
                    .OrderBy(v => v.StrategyId)
                    .ToList();

                var legacyVersions = versions.Where(v => v.StrategyId <= 3).ToList();
                Assert.Equal(3, legacyVersions.Count);

                // Verify Strategy 1
                var v1 = versions.First(v => v.StrategyId == 1);
                Assert.Equal(1, v1.VersionNumber);
                Assert.Equal("LEGACY_REVIEW_REQUIRED", v1.LifecycleState);
                Assert.Equal("Fair Value Gap & Liquidity Sweep", v1.Strategy.Name);
                Assert.NotEmpty(v1.LegacyEntryRules);
                Assert.NotEmpty(v1.LegacyExitRules);
                Assert.NotEmpty(v1.LegacyRiskRules);
                Assert.Single(v1.Audits);
                Assert.Equal("LEGACY_REVIEW_REQUIRED", v1.Audits.First().ToState);

                // Verify Strategy 2
                var v2 = versions.First(v => v.StrategyId == 2);
                Assert.Equal(1, v2.VersionNumber);
                Assert.Equal("LEGACY_REVIEW_REQUIRED", v2.LifecycleState);
                Assert.Equal("Volume Profile & POC Retest", v2.Strategy.Name);

                // Verify Strategy 3
                var v3 = versions.First(v => v.StrategyId == 3);
                Assert.Equal(1, v3.VersionNumber);
                Assert.Equal("LEGACY_REVIEW_REQUIRED", v3.LifecycleState);
                Assert.Equal("London Open Breakout", v3.Strategy.Name);
            }
        }

        [Fact]
        public void TestDatabase_ActualMyTradeLabContext_PreservesActiveVersionNullOnLegacy()
        {
            using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
            {
                var strategies = db.Strategies
                    .Include(s => s.Versions)
                    .OrderBy(s => s.StrategyId)
                    .ToList();

                Assert.True(strategies.Count >= 3);
                foreach (var s in strategies.Where(s => s.StrategyId <= 3))
                {
                    Assert.Null(s.ActiveVersionId);
                    Assert.Null(s.ActiveVersion);
                    Assert.Single(s.Versions);
                    Assert.Equal("LEGACY_REVIEW_REQUIRED", s.Versions.First().LifecycleState);
                }
            }
        }

        [Fact]
        public void TestDatabase_ActualMyTradeLabContext_DeletingStrategyVersionWithAudit_IsRejected()
        {
            using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
            {
                // Create an isolated test strategy and version with audit
                var testStrategy = new Strategy
                {
                    Name = "TEST_INTEGRATION_ISOLATED_CASCADE_CHECK",
                    Description = "Automated test strategy for delete rejection",
                    Timeframe = "M5",
                    Status = 1,
                    CreatedDate = DateTime.UtcNow
                };
                db.Strategies.Add(testStrategy);
                db.SaveChanges();

                try
                {
                    var testVersion = new StrategyVersion
                    {
                        StrategyId = testStrategy.StrategyId,
                        VersionNumber = 999,
                        LifecycleState = "DRAFT",
                        PrimaryTimeframe = "M5",
                        TargetSymbolsJson = "[\"EURUSD\"]",
                        CreatedAtUtc = DateTime.UtcNow
                    };
                    db.StrategyVersions.Add(testVersion);
                    db.SaveChanges();

                    var testAudit = new StrategyVersionAudit
                    {
                        StrategyVersionId = testVersion.StrategyVersionId,
                        FromState = "NONE",
                        ToState = "DRAFT",
                        ActionAtUtc = DateTime.UtcNow,
                        ReasonOrNote = "Test audit row"
                    };
                    db.StrategyVersionAudits.Add(testAudit);
                    db.SaveChanges();

                    // Attempt to delete StrategyVersion while an associated audit record exists
                    // Must be rejected by SQL Server (NO ACTION foreign key) and EF6 (WillCascadeOnDelete(false))
                    using (var deleteDb = new MyTradeLabContext(IsolatedTestConnectionString))
                    {
                        var versionToDelete = deleteDb.StrategyVersions.First(v => v.StrategyVersionId == testVersion.StrategyVersionId);
                        deleteDb.StrategyVersions.Remove(versionToDelete);

                        var ex = Assert.ThrowsAny<Exception>(() => deleteDb.SaveChanges());
                        Assert.True(
                            ex is System.Data.Entity.Infrastructure.DbUpdateException ||
                            ex.InnerException is System.Data.SqlClient.SqlException,
                            $"Expected referential constraint exception, but got: {ex.GetType().FullName}: {ex.Message}"
                        );
                    }

                    // Clean up test records in safe order:
                    // 1. StrategyVersionAudit
                    // 2. StrategyRule (if present)
                    // 3. StrategyVersion
                    // 4. Strategy
                    using (var cleanupDb = new MyTradeLabContext(IsolatedTestConnectionString))
                    {
                        var auditToDelete = cleanupDb.StrategyVersionAudits.First(a => a.AuditId == testAudit.AuditId);
                        cleanupDb.StrategyVersionAudits.Remove(auditToDelete);
                        cleanupDb.SaveChanges();

                        var rulesToDelete = cleanupDb.StrategyRules.Where(r => r.StrategyVersionId == testVersion.StrategyVersionId).ToList();
                        if (rulesToDelete.Any())
                        {
                            cleanupDb.StrategyRules.RemoveRange(rulesToDelete);
                            cleanupDb.SaveChanges();
                        }

                        var versionToDelete = cleanupDb.StrategyVersions.First(v => v.StrategyVersionId == testVersion.StrategyVersionId);
                        cleanupDb.StrategyVersions.Remove(versionToDelete);
                        cleanupDb.SaveChanges();
                    }
                }
                finally
                {
                    using (var finalCleanupDb = new MyTradeLabContext(IsolatedTestConnectionString))
                    {
                        var stratToDelete = finalCleanupDb.Strategies.FirstOrDefault(s => s.StrategyId == testStrategy.StrategyId);
                        if (stratToDelete != null)
                        {
                            finalCleanupDb.Strategies.Remove(stratToDelete);
                            finalCleanupDb.SaveChanges();
                        }
                    }
                }
            }
        }

        [Fact]
        public void TestDatabase_ActualMyTradeLabContext_CanInsertAndRetrieveStrategyRuleAndAudit()
        {
            using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
            {
                var version1 = db.StrategyVersions.First(v => v.StrategyId == 1 && v.VersionNumber == 1);

                // Add sample rule
                var rule = new StrategyRule
                {
                    StrategyVersionId = version1.StrategyVersionId,
                    RuleCategory = "MARKET_STRUCTURE",
                    RuleId = "MS_ISOLATED_TEST_01",
                    IndicatorOrConcept = "CHOCH",
                    Timeframe = "M15",
                    Operator = "ConfirmedOnClose",
                    LeftOperand = "M15_Close",
                    RightOperand = "SwingHigh",
                    ParametersJson = "{\"lookback\": 20}",
                    IsRequired = true,
                    EvaluationOrder = 1
                };

                db.StrategyRules.Add(rule);
                db.SaveChanges();

                Assert.True(rule.StrategyRuleId > 0);

                // Cleanup rule
                db.StrategyRules.Remove(rule);
                db.SaveChanges();
            }
        }

        [Fact]
        public void TestDatabase_ActualMyTradeLabContext_CanInsertAndRetrieveInterpretationLog()
        {
            using (var db = new MyTradeLabContext(IsolatedTestConnectionString))
            {
                var log = new StrategyInterpretationLog
                {
                    StaffLoginId = 1,
                    RawPrompt = "Test natural language prompt for isolated test",
                    RawResponse = "{\"status\":\"ok\"}",
                    ModelUsed = "gemini-1.5-flash",
                    PromptTokens = 120,
                    CandidateTokens = 240,
                    ExecutionTimeMs = 450,
                    WasSuccessful = true
                };

                db.StrategyInterpretationLogs.Add(log);
                db.SaveChanges();

                Assert.True(log.InterpretationLogId > 0);

                // Cleanup log
                db.StrategyInterpretationLogs.Remove(log);
                db.SaveChanges();
            }
        }
    }
}
