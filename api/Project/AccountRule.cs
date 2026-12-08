using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("AccountRule")]
    public partial class AccountRule
    {
        [Key]
        public int AccountRuleId { get; set; }
        public int TradingAccountId { get; set; }
        public Nullable<decimal> MaxDailyLossPercent { get; set; }
        public Nullable<decimal> MaxOverallDrawdownPercent { get; set; }
        public Nullable<decimal> ProfitTargetPercent { get; set; }
        public Nullable<decimal> MaxDailyLossAmount { get; set; }
        public Nullable<decimal> MaxOverallDrawdownAmount { get; set; }
        public Nullable<decimal> ProfitTargetAmount { get; set; }
        public Nullable<decimal> DailyStartingEquity { get; set; }
        public byte Status { get; set; }
        public Nullable<int> CreatedBy { get; set; }
        public Nullable<System.DateTime> CreatedDate { get; set; }
        public Nullable<int> UpdatedBy { get; set; }
        public Nullable<System.DateTime> UpdatedDate { get; set; }

        [ForeignKey("TradingAccountId")]
        public virtual TradingAccount TradingAccount { get; set; }
    }
}
