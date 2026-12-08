using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("Reflection")]
    public partial class Reflection
    {
        [Key]
        public int ReflectionId { get; set; }

        public int TradingAccountId { get; set; }

        [Required]
        [StringLength(20)]
        public string Period { get; set; } // Daily, Weekly, Monthly, Quarterly

        public DateTime ReflectionDate { get; set; }

        public int Rating { get; set; } = 5;

        [Required]
        [StringLength(200)]
        public string Title { get; set; }

        public string ReflectionText { get; set; }

        public string WhatWentWell { get; set; }

        public string LessonsLearned { get; set; }

        public string AreasForImprovement { get; set; }

        public byte Status { get; set; } = 1;

        public Nullable<int> CreatedBy { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.UtcNow;

        public Nullable<int> UpdatedBy { get; set; }

        public Nullable<DateTime> UpdatedDate { get; set; }

        [ForeignKey("TradingAccountId")]
        public virtual TradingAccount TradingAccount { get; set; }
    }
}
