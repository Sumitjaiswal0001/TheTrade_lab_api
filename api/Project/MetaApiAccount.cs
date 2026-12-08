using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("MetaApiAccount")]
    public partial class MetaApiAccount
    {
        [Key]
        [StringLength(100)]
        public string MetaApiAccountId { get; set; }

        public int TradingAccountId { get; set; }

        public int StaffLoginId { get; set; }

        [Required]
        [StringLength(100)]
        public string AccountName { get; set; }

        [Required]
        [StringLength(50)]
        public string Login { get; set; }

        [Required]
        [StringLength(100)]
        public string Server { get; set; }

        [Required]
        [StringLength(10)]
        public string Platform { get; set; } = "mt5";

        [Required]
        [StringLength(50)]
        public string Region { get; set; } = "new-york";

        public string EncryptedPassword { get; set; }

        [Required]
        [StringLength(50)]
        public string State { get; set; } = "DRAFT";

        [Required]
        [StringLength(50)]
        public string ConnectionStatus { get; set; } = "DISCONNECTED";

        [StringLength(50)]
        public string Reliability { get; set; } = "regular";

        public Nullable<DateTime> LastSyncTimeUtc { get; set; }

        public Nullable<DateTime> LastDealSyncUtc { get; set; }

        public Nullable<DateTime> LastOrderSyncUtc { get; set; }

        [StringLength(50)]
        public string SyncStatus { get; set; }

        public string SyncMessage { get; set; }

        public DateTime CreatedDateUtc { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedDateUtc { get; set; } = DateTime.UtcNow;

        [ForeignKey("TradingAccountId")]
        public virtual TradingAccount TradingAccount { get; set; }
    }
}
