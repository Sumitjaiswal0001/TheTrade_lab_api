using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("DeltaExchangePosition")]
    public partial class DeltaExchangePosition
    {
        [Key]
        public int PositionId { get; set; }

        public int TradingAccountId { get; set; }

        [Required]
        [StringLength(50)]
        public string ProductSymbol { get; set; }

        public decimal Size { get; set; }

        public decimal EntryPrice { get; set; }

        public decimal MarkPrice { get; set; }

        public Nullable<decimal> LiquidationPrice { get; set; }

        public decimal Margin { get; set; }

        public decimal UnrealizedPnl { get; set; }

        public decimal RealizedPnl { get; set; }

        public DateTime UpdatedTimeUtc { get; set; } = DateTime.UtcNow;

        [ForeignKey("TradingAccountId")]
        public virtual TradingAccount TradingAccount { get; set; }
    }
}
