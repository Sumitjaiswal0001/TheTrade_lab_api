using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("SyncHistory")]
    public partial class SyncHistory
    {
        [Key]
        public long SyncHistoryId { get; set; }

        public int TradingAccountId { get; set; }

        [StringLength(100)]
        public string MetaApiAccountId { get; set; }

        [Required]
        [StringLength(50)]
        public string SyncType { get; set; } // "Initial", "Incremental", "PositionsOnly"

        public DateTime StartTimeUtc { get; set; }

        public Nullable<DateTime> EndTimeUtc { get; set; }

        [Required]
        [StringLength(50)]
        public string Status { get; set; } // "In_Progress", "Completed", "Failed"

        public int DealsFetched { get; set; }

        public int OrdersFetched { get; set; }

        public int PositionsFetched { get; set; }

        public int TradesAggregated { get; set; }

        public string ErrorMessage { get; set; }

        [ForeignKey("TradingAccountId")]
        public virtual TradingAccount TradingAccount { get; set; }
    }
}
