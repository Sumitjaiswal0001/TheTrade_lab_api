using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("Strategy")]
    public partial class Strategy
    {
        [Key]
        public int StrategyId { get; set; }

        [Required]
        [StringLength(100)]
        public string Name { get; set; }

        public string Description { get; set; }

        [StringLength(50)]
        public string Timeframe { get; set; }

        public string EntryRules { get; set; }

        public string ExitRules { get; set; }

        public string RiskRules { get; set; }

        public Nullable<decimal> MaxRiskPerTradePercent { get; set; }

        public Nullable<decimal> TargetRMultiple { get; set; }

        public byte Status { get; set; } = 1;

        public Nullable<int> CreatedBy { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.UtcNow;

        public Nullable<int> UpdatedBy { get; set; }

        public Nullable<DateTime> UpdatedDate { get; set; }

        public Nullable<int> ActiveVersionId { get; set; }

        [ForeignKey("ActiveVersionId")]
        public virtual StrategyVersion ActiveVersion { get; set; }

        public virtual ICollection<Trade> Trades { get; set; } = new HashSet<Trade>();

        [InverseProperty("Strategy")]
        public virtual ICollection<StrategyVersion> Versions { get; set; } = new HashSet<StrategyVersion>();
    }
}
