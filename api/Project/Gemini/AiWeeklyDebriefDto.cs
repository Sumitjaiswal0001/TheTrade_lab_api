using System;
using System.Collections.Generic;

namespace Project
{
    public class AiWeeklyDebriefDto
    {
        public DateTime WeekStartDate { get; set; }
        public DateTime WeekEndDate { get; set; }
        public int TotalTrades { get; set; }
        public decimal WinRate { get; set; }
        public decimal NetProfit { get; set; }
        public decimal CurrentDrawdown { get; set; }
        public decimal AverageAdherenceScore { get; set; }
        public List<string> TopBehavioralMistakes { get; set; } = new List<string>();
        public string PsychologicalAssessment { get; set; }
        public string RiskSentinelObservations { get; set; }
        public List<string> ActionPlanForNextWeek { get; set; } = new List<string>();
    }
}
