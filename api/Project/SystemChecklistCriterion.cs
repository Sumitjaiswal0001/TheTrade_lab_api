using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("SystemChecklistCriterion")]
    public partial class SystemChecklistCriterion
    {
        [Key]
        public int CriterionId { get; set; }

        public int StaffLoginId { get; set; }

        [Required]
        [StringLength(50)]
        public string Category { get; set; } // "RiskManagement" or "TradeChecklist"

        [Required]
        [StringLength(300)]
        public string Title { get; set; }

        [StringLength(500)]
        public string Description { get; set; }

        public int SortOrder { get; set; } = 0;

        public bool IsActive { get; set; } = true;

        public Nullable<int> CreatedBy { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    }
}
