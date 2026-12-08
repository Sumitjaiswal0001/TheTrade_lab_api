using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("Mt5Order")]
    public partial class Mt5Order
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.None)]
        public long OrderTicket { get; set; }

        public int TradingAccountId { get; set; }

        [StringLength(100)]
        public string MetaApiAccountId { get; set; }

        public Nullable<long> PositionTicket { get; set; }

        [Required]
        [StringLength(50)]
        public string Symbol { get; set; }

        [Required]
        [StringLength(50)]
        public string OrderType { get; set; }

        [Required]
        [StringLength(50)]
        public string OrderState { get; set; }

        public decimal VolumeInitial { get; set; }

        public decimal VolumeCurrent { get; set; }

        public decimal OpenPrice { get; set; }

        public Nullable<decimal> CurrentPrice { get; set; }

        public Nullable<decimal> StopLoss { get; set; }

        public Nullable<decimal> TakeProfit { get; set; }

        public DateTime SetupTimeUtc { get; set; }

        public Nullable<DateTime> DoneTimeUtc { get; set; }

        public Nullable<DateTime> ExpirationTimeUtc { get; set; }

        [StringLength(50)]
        public string Reason { get; set; }

        [StringLength(500)]
        public string Comment { get; set; }

        [Required]
        [StringLength(50)]
        public string Source { get; set; } = "MetaApi";

        public DateTime CreatedDateUtc { get; set; } = DateTime.UtcNow;

        [ForeignKey("TradingAccountId")]
        public virtual TradingAccount TradingAccount { get; set; }
    }
}
