using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("StrategyVersionAudit")]
    public partial class StrategyVersionAudit
    {
        [Key]
        public long AuditId { get; set; }

        public int StrategyVersionId { get; set; }

        [Required]
        [StringLength(30)]
        public string FromState { get; set; }

        [Required]
        [StringLength(30)]
        public string ToState { get; set; }

        public Nullable<int> ActionBy { get; set; }

        public DateTime ActionAtUtc { get; set; } = DateTime.UtcNow;

        [StringLength(500)]
        public string ReasonOrNote { get; set; }

        [StringLength(50)]
        public string ClientIp { get; set; }

        [ForeignKey("StrategyVersionId")]
        public virtual StrategyVersion StrategyVersion { get; set; }
    }
}
