using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("Mt5Position")]
    public partial class Mt5Position
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.None)]
        public long PositionTicket { get; set; }

        public int TradingAccountId { get; set; }

        [StringLength(100)]
        public string MetaApiAccountId { get; set; }

        [Required]
        [StringLength(50)]
        public string Symbol { get; set; }

        [Required]
        [StringLength(50)]
        public string PositionType { get; set; }

        public decimal Volume { get; set; }

        public decimal OpenPrice { get; set; }

        public decimal CurrentPrice { get; set; }

        public Nullable<decimal> StopLoss { get; set; }

        public Nullable<decimal> TakeProfit { get; set; }

        public decimal FloatingProfit { get; set; }

        public decimal RealizedProfit { get; set; }

        public decimal Commission { get; set; }

        public decimal Swap { get; set; }

        public DateTime OpenTimeUtc { get; set; }

        public Nullable<DateTime> UpdateTimeUtc { get; set; }

        public Nullable<long> Magic { get; set; }

        [StringLength(500)]
        public string Comment { get; set; }

        [Required]
        [StringLength(50)]
        public string Source { get; set; } = "MetaApi";

        public DateTime UpdatedDateUtc { get; set; } = DateTime.UtcNow;

        [ForeignKey("TradingAccountId")]
        public virtual TradingAccount TradingAccount { get; set; }
    }
}
