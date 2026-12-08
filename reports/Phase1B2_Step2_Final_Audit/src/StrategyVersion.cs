using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("StrategyVersion")]
    public partial class StrategyVersion
    {
        [Key]
        public int StrategyVersionId { get; set; }

        public int StrategyId { get; set; }

        public int VersionNumber { get; set; }

        [Required]
        [StringLength(30)]
        public string LifecycleState { get; set; } = "DRAFT";

        [Required]
        [StringLength(20)]
        public string RuleSchemaVersion { get; set; } = "1.0";

        [Required]
        [StringLength(500)]
        public string TargetSymbolsJson { get; set; } = "[]";

        [Required]
        [StringLength(50)]
        public string PrimaryTimeframe { get; set; }

        [StringLength(50)]
        public string HigherTimeframe { get; set; }

        [Required]
        [StringLength(30)]
        public string DirectionBias { get; set; } = "BIDIRECTIONAL";

        public Nullable<decimal> MaxRiskPerTradePercent { get; set; }

        public Nullable<decimal> TargetRMultiple { get; set; }

        public string StopLossRuleJson { get; set; }

        public string TakeProfitRuleJson { get; set; }

        [StringLength(500)]
        public string SessionFilterJson { get; set; }

        public string InvalidationRulesJson { get; set; }

        public string ConfluenceRequirementsJson { get; set; }

        public string RawPrompt { get; set; }

        public string LegacyEntryRules { get; set; }

        public string LegacyExitRules { get; set; }

        public string LegacyRiskRules { get; set; }

        [StringLength(100)]
        public string GeminiModelUsed { get; set; }

        public Nullable<decimal> InterpretationConfidence { get; set; }

        public Nullable<int> ApprovedBy { get; set; }

        public Nullable<DateTime> ApprovedAtUtc { get; set; }

        public Nullable<DateTime> ActivatedAtUtc { get; set; }

        public Nullable<DateTime> SupersededAtUtc { get; set; }

        public Nullable<int> CreatedBy { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public Nullable<int> UpdatedBy { get; set; }

        public Nullable<DateTime> UpdatedAtUtc { get; set; }

        [ForeignKey("StrategyId")]
        [InverseProperty("Versions")]
        public virtual Strategy Strategy { get; set; }

        public virtual ICollection<StrategyRule> Rules { get; set; } = new HashSet<StrategyRule>();

        public virtual ICollection<StrategyVersionAudit> Audits { get; set; } = new HashSet<StrategyVersionAudit>();
    }
}
