using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("StrategyRule")]
    public partial class StrategyRule
    {
        [Key]
        public int StrategyRuleId { get; set; }

        public int StrategyVersionId { get; set; }

        [Required]
        [StringLength(50)]
        public string RuleCategory { get; set; }

        [Required]
        [StringLength(50)]
        public string RuleId { get; set; }

        [Required]
        [StringLength(50)]
        public string IndicatorOrConcept { get; set; }

        [Required]
        [StringLength(50)]
        public string Timeframe { get; set; }

        [Required]
        [StringLength(50)]
        public string Operator { get; set; }

        [Required]
        [StringLength(100)]
        public string LeftOperand { get; set; }

        [Required]
        [StringLength(100)]
        public string RightOperand { get; set; }

        public string ParametersJson { get; set; }

        public bool IsRequired { get; set; } = true;

        public int EvaluationOrder { get; set; } = 1;

        [StringLength(50)]
        public string DependencyRuleId { get; set; }

        [ForeignKey("StrategyVersionId")]
        public virtual StrategyVersion StrategyVersion { get; set; }
    }
}
