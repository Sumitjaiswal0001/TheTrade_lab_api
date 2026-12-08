using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("AccountSnapshot")]
    public partial class AccountSnapshot
    {
        [Key]
        public long SnapshotId { get; set; }

        public int TradingAccountId { get; set; }

        public DateTime SnapshotTimeUtc { get; set; }

        public decimal Balance { get; set; }

        public decimal Equity { get; set; }

        public decimal Margin { get; set; }

        public decimal FreeMargin { get; set; }

        public Nullable<decimal> MarginLevel { get; set; }

        public decimal FloatingProfit { get; set; }

        [Required]
        [StringLength(50)]
        public string Source { get; set; } = "MetaApi";

        [ForeignKey("TradingAccountId")]
        public virtual TradingAccount TradingAccount { get; set; }
    }
}
