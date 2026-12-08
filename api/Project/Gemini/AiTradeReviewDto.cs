using System;
using System.Collections.Generic;

namespace Project
{
    public class AiTradeReviewDto
    {
        public int TradeId { get; set; }
        public int PlaybookAdherenceScore { get; set; } // 0 - 100
        public string ExecutionRating { get; set; }    // "EXCELLENT", "GOOD", "SUBOPTIMAL", "DISCIPLINE_BREACH"
        public List<string> BehavioralMistakes { get; set; } = new List<string>(); // e.g. ["FOMO", "REVENGE_TRADING", "MOVED_SL", "OVERLEVERAGED", "PREMATURE_EXIT"]
        public string MistakeTags { get; set; }        // Comma-separated tags saved to Trade.MistakeTags
        public string StrategyAlignmentSummary { get; set; }
        public List<string> ExecutionFlaws { get; set; } = new List<string>();
        public string ActionableAdvice { get; set; }
        public string NextTradeFocus { get; set; }
    }
}
