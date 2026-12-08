using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("TradingGoal")]
    public partial class TradingGoal
    {
        public TradingGoal()
        {
            this.ChecklistItems = new HashSet<TradingGoalChecklistItem>();
        }

        [Key]
        public int TradingGoalId { get; set; }

        public int TradingAccountId { get; set; }

        [Required]
        [StringLength(200)]
        public string Title { get; set; }

        [Required]
        [StringLength(20)]
        public string Period { get; set; } // Daily, Weekly, Monthly, Quarterly, Annual

        public DateTime TargetDate { get; set; }

        public string Description { get; set; }

        public string SuccessMetrics { get; set; }

        public int Progress { get; set; } = 0; // 0-100

        public bool IsCompleted { get; set; } = false;

        public Nullable<DateTime> CompletedDate { get; set; }

        public byte Status { get; set; } = 1;

        public Nullable<int> CreatedBy { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.UtcNow;

        public Nullable<int> UpdatedBy { get; set; }

        public Nullable<DateTime> UpdatedDate { get; set; }

        [ForeignKey("TradingAccountId")]
        public virtual TradingAccount TradingAccount { get; set; }

        public virtual ICollection<TradingGoalChecklistItem> ChecklistItems { get; set; }
    }

    [Table("TradingGoalChecklistItem")]
    public partial class TradingGoalChecklistItem
    {
        [Key]
        public int TradingGoalChecklistItemId { get; set; }

        public int TradingGoalId { get; set; }

        [Required]
        [StringLength(300)]
        public string Title { get; set; }

        public bool IsCompleted { get; set; } = false;

        public int SortOrder { get; set; } = 0;

        [ForeignKey("TradingGoalId")]
        public virtual TradingGoal TradingGoal { get; set; }
    }
}
