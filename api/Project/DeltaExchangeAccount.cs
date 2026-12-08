using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("DeltaExchangeAccount")]
    public partial class DeltaExchangeAccount
    {
        [Key]
        public int DeltaExchangeAccountId { get; set; }

        public int TradingAccountId { get; set; }

        public int StaffLoginId { get; set; }

        [Required]
        [StringLength(100)]
        public string AccountName { get; set; }

        [Required]
        [StringLength(256)]
        public string ApiKey { get; set; }

        [Required]
        public string EncryptedApiSecret { get; set; }

        [Required]
        [StringLength(50)]
        public string Environment { get; set; } = "IndiaProduction"; // "IndiaProduction", "GlobalProduction", "Testnet"

        [Required]
        [StringLength(200)]
        public string BaseUrl { get; set; } = "https://api.india.delta.exchange";

        [Required]
        [StringLength(200)]
        public string WebSocketUrl { get; set; } = "wss://socket.india.delta.exchange";

        [StringLength(100)]
        public string UserAgent { get; set; } = "MyTradeLab-DeltaSync/1.0";

        [StringLength(50)]
        public string DeltaUserId { get; set; }

        [Required]
        [StringLength(50)]
        public string ConnectionStatus { get; set; } = "DISCONNECTED"; // "CONNECTED", "DISCONNECTED", "ERROR"

        public Nullable<DateTime> LastSyncTimeUtc { get; set; }

        public Nullable<DateTime> LastFillSyncUtc { get; set; }

        public Nullable<DateTime> LastOrderSyncUtc { get; set; }

        [StringLength(500)]
        public string LastSyncCursor { get; set; }

        [StringLength(50)]
        public string SyncStatus { get; set; } // "IDLE", "SYNCING", "SUCCESS", "FAILED"

        public string SyncMessage { get; set; }

        public DateTime CreatedDateUtc { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedDateUtc { get; set; } = DateTime.UtcNow;

        [ForeignKey("TradingAccountId")]
        public virtual TradingAccount TradingAccount { get; set; }
    }
}
