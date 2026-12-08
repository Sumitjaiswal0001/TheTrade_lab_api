using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("PreMarketPlan")]
    public partial class PreMarketPlan
    {
        public PreMarketPlan()
        {
            this.Trades = new HashSet<Trade>();
        }

        [Key]
        public int PreMarketPlanId { get; set; }

        public int TradingAccountId { get; set; }

        public DateTime PlanDate { get; set; }

        [Required]
        [StringLength(20)]
        public string Bias { get; set; } // Bullish, Bearish, Neutral

        public string EconomicEvents { get; set; }

        public string Targets { get; set; }

        public string GamePlan { get; set; }

        public string Notes { get; set; }

        public string DailyChartUrl { get; set; }

        public string IntradayChartUrl { get; set; }

        public byte Status { get; set; } = 1;

        public Nullable<int> CreatedBy { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.UtcNow;

        public Nullable<int> UpdatedBy { get; set; }

        public Nullable<DateTime> UpdatedDate { get; set; }

        [ForeignKey("TradingAccountId")]
        public virtual TradingAccount TradingAccount { get; set; }

        public virtual ICollection<Trade> Trades { get; set; }
    }
}
