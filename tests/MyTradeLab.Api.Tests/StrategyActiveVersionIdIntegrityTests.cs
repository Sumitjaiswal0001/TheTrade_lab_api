using System;
using System.Collections.Generic;
using System.Linq;
using Project;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class StrategyActiveVersionIdIntegrityTests
    {
        public class StrategyIntegrityAuditResult
        {
            public int StrategyId { get; set; }
            public int? ActiveVersionId { get; set; }
            public int? ResolvedVersionId { get; set; }
            public string Status { get; set; }
            public bool IsValid => Status == "VALID_INTEGRITY";
        }

        public static StrategyIntegrityAuditResult AuditStrategyIntegrity(Strategy strategy, IEnumerable<StrategyVersion> allVersions)
        {
            if (strategy == null) throw new ArgumentNullException(nameof(strategy));

            var versionsForStrategy = (allVersions ?? Enumerable.Empty<StrategyVersion>())
                .Where(v => v.StrategyId == strategy.StrategyId)
                .ToList();

            if (!strategy.ActiveVersionId.HasValue)
            {
                // Resolution: find latest version belonging to this strategy
                var resolved = versionsForStrategy
                    .OrderByDescending(v => v.LifecycleState == "ACTIVE")
                    .ThenByDescending(v => v.VersionNumber)
                    .ThenByDescending(v => v.CreatedAtUtc)
                    .FirstOrDefault();

                return new StrategyIntegrityAuditResult
                {
                    StrategyId = strategy.StrategyId,
                    ActiveVersionId = null,
                    ResolvedVersionId = resolved?.StrategyVersionId,
                    Status = resolved != null ? "RESOLVABLE_MISSING_VERSION" : "NO_VERSIONS_EXIST"
                };
            }

            var linkedVersion = (allVersions ?? Enumerable.Empty<StrategyVersion>())
                .FirstOrDefault(v => v.StrategyVersionId == strategy.ActiveVersionId.Value);

            if (linkedVersion == null)
            {
                return new StrategyIntegrityAuditResult
                {
                    StrategyId = strategy.StrategyId,
                    ActiveVersionId = strategy.ActiveVersionId,
                    ResolvedVersionId = null,
                    Status = "ORPHANED_VERSION_REFERENCE"
                };
            }

            if (linkedVersion.StrategyId != strategy.StrategyId)
            {
                return new StrategyIntegrityAuditResult
                {
                    StrategyId = strategy.StrategyId,
                    ActiveVersionId = strategy.ActiveVersionId,
                    ResolvedVersionId = null,
                    Status = "CROSS_STRATEGY_MISMATCH"
                };
            }

            return new StrategyIntegrityAuditResult
            {
                StrategyId = strategy.StrategyId,
                ActiveVersionId = strategy.ActiveVersionId,
                ResolvedVersionId = linkedVersion.StrategyVersionId,
                Status = "VALID_INTEGRITY"
            };
        }

        [Fact]
        public void AuditStrategyIntegrity_MatchingVersion_ReturnsValidIntegrity()
        {
            var strategy = new Strategy
            {
                StrategyId = 1,
                Name = "FVG Strategy",
                ActiveVersionId = 105
            };

            var versions = new List<StrategyVersion>
            {
                new StrategyVersion
                {
                    StrategyVersionId = 105,
                    StrategyId = 1,
                    VersionNumber = 1,
                    LifecycleState = "ACTIVE"
                }
            };

            var result = AuditStrategyIntegrity(strategy, versions);

            Assert.True(result.IsValid);
            Assert.Equal("VALID_INTEGRITY", result.Status);
            Assert.Equal(105, result.ResolvedVersionId);
        }

        [Fact]
        public void AuditStrategyIntegrity_DifferentIdNumbers_DoesNotAssumeStrategyIdEqualsVersionId()
        {
            // StrategyId = 42, but StrategyVersionId = 889
            var strategy = new Strategy
            {
                StrategyId = 42,
                Name = "Breakout Strategy",
                ActiveVersionId = 889
            };

            var versions = new List<StrategyVersion>
            {
                new StrategyVersion
                {
                    StrategyVersionId = 889,
                    StrategyId = 42,
                    VersionNumber = 2,
                    LifecycleState = "ACTIVE"
                }
            };

            var result = AuditStrategyIntegrity(strategy, versions);

            Assert.True(result.IsValid);
            Assert.Equal("VALID_INTEGRITY", result.Status);
            Assert.Equal(889, result.ResolvedVersionId);
            Assert.NotEqual(strategy.StrategyId, strategy.ActiveVersionId.Value);
        }

        [Fact]
        public void AuditStrategyIntegrity_CrossStrategyMismatch_FlagsError()
        {
            // Strategy 1 pointing to a version that belongs to Strategy 2!
            var strategy = new Strategy
            {
                StrategyId = 1,
                Name = "Strategy One",
                ActiveVersionId = 200
            };

            var versions = new List<StrategyVersion>
            {
                new StrategyVersion
                {
                    StrategyVersionId = 200,
                    StrategyId = 2, // Belongs to Strategy 2!
                    VersionNumber = 1,
                    LifecycleState = "ACTIVE"
                }
            };

            var result = AuditStrategyIntegrity(strategy, versions);

            Assert.False(result.IsValid);
            Assert.Equal("CROSS_STRATEGY_MISMATCH", result.Status);
        }

        [Fact]
        public void AuditStrategyIntegrity_OrphanedReference_FlagsError()
        {
            var strategy = new Strategy
            {
                StrategyId = 1,
                Name = "Strategy One",
                ActiveVersionId = 999 // Version does not exist
            };

            var versions = new List<StrategyVersion>
            {
                new StrategyVersion
                {
                    StrategyVersionId = 101,
                    StrategyId = 1,
                    VersionNumber = 1,
                    LifecycleState = "ACTIVE"
                }
            };

            var result = AuditStrategyIntegrity(strategy, versions);

            Assert.False(result.IsValid);
            Assert.Equal("ORPHANED_VERSION_REFERENCE", result.Status);
        }

        [Fact]
        public void AuditStrategyIntegrity_NullActiveVersion_ResolvesToLatestActiveVersion()
        {
            var strategy = new Strategy
            {
                StrategyId = 5,
                Name = "Multi-Version Strategy",
                ActiveVersionId = null
            };

            var versions = new List<StrategyVersion>
            {
                new StrategyVersion
                {
                    StrategyVersionId = 501,
                    StrategyId = 5,
                    VersionNumber = 1,
                    LifecycleState = "SUPERSEDED",
                    CreatedAtUtc = DateTime.UtcNow.AddDays(-10)
                },
                new StrategyVersion
                {
                    StrategyVersionId = 502,
                    StrategyId = 5,
                    VersionNumber = 2,
                    LifecycleState = "ACTIVE",
                    CreatedAtUtc = DateTime.UtcNow.AddDays(-2)
                }
            };

            var result = AuditStrategyIntegrity(strategy, versions);

            Assert.False(result.IsValid);
            Assert.Equal("RESOLVABLE_MISSING_VERSION", result.Status);
            Assert.Equal(502, result.ResolvedVersionId);
        }
    }
}
