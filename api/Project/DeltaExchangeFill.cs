using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("DeltaExchangeFill")]
    public partial class DeltaExchangeFill
    {
        [Key]
        public long DeltaFillId { get; set; }

        public int TradingAccountId { get; set; }

        [Required]
        [StringLength(100)]
        public string ExchangeFillId { get; set; }

        [StringLength(100)]
        public string OrderId { get; set; }

        [Required]
        [StringLength(50)]
        public string ProductSymbol { get; set; }

        [Required]
        [StringLength(10)]
        public string Side { get; set; } // "buy" or "sell"

        public decimal Size { get; set; }

        public decimal Price { get; set; }

        public decimal Fee { get; set; }

        [StringLength(20)]
        public string FeeCurrency { get; set; }

        public decimal RealizedPnl { get; set; }

        public DateTime ExecutionTimeUtc { get; set; }

        [StringLength(20)]
        public string Role { get; set; } // "maker" or "taker"

        public string RawPayloadJson { get; set; }

        public DateTime CreatedDateUtc { get; set; } = DateTime.UtcNow;

        [ForeignKey("TradingAccountId")]
        public virtual TradingAccount TradingAccount { get; set; }
    }
}
