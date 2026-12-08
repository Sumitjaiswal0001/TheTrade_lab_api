using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("Mt5Deal")]
    public partial class Mt5Deal
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.None)]
        public long DealTicket { get; set; }

        public int TradingAccountId { get; set; }

        [StringLength(100)]
        public string MetaApiAccountId { get; set; }

        public long PositionTicket { get; set; }

        public Nullable<long> OrderTicket { get; set; }

        [Required]
        [StringLength(50)]
        public string Symbol { get; set; }

        [Required]
        [StringLength(50)]
        public string DealType { get; set; }

        [Required]
        [StringLength(50)]
        public string EntryType { get; set; }

        public decimal Volume { get; set; }

        public decimal Price { get; set; }

        public decimal Profit { get; set; }

        public decimal Commission { get; set; }

        public decimal Swap { get; set; }

        public decimal Fee { get; set; }

        public DateTime ExecutionTimeUtc { get; set; }

        public Nullable<long> Magic { get; set; }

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
