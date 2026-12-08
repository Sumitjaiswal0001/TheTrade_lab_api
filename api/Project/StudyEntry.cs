using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("StudyEntry")]
    public partial class StudyEntry
    {
        [Key]
        public int StudyEntryId { get; set; }

        public int TradingAccountId { get; set; }

        public DateTime EntryDate { get; set; }

        [Required]
        [StringLength(50)]
        public string SessionType { get; set; } // Asia, London, NYAM, NY Lunch, NYPM, Daily, Weekly, Monthly, Other

        [Required]
        [StringLength(200)]
        public string Title { get; set; }

        public string Description { get; set; }

        public string ChartScreenshotUrl { get; set; }

        public byte Status { get; set; } = 1;

        public Nullable<int> CreatedBy { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.UtcNow;

        public Nullable<int> UpdatedBy { get; set; }

        public Nullable<DateTime> UpdatedDate { get; set; }

        [ForeignKey("TradingAccountId")]
        public virtual TradingAccount TradingAccount { get; set; }
    }
}
