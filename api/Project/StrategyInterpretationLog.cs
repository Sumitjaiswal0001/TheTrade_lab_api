using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("StrategyInterpretationLog")]
    public partial class StrategyInterpretationLog
    {
        [Key]
        public long InterpretationLogId { get; set; }

        public Nullable<int> StaffLoginId { get; set; }

        [Required]
        public string RawPrompt { get; set; }

        public string RawResponse { get; set; }

        [Required]
        [StringLength(100)]
        public string ModelUsed { get; set; }

        public Nullable<int> PromptTokens { get; set; }

        public Nullable<int> CandidateTokens { get; set; }

        public int ExecutionTimeMs { get; set; } = 0;

        public bool WasSuccessful { get; set; }

        public string ErrorMessage { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
