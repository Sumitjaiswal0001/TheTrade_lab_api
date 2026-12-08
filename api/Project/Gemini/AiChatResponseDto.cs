using System;
using System.Collections.Generic;

namespace Project
{
    public class SessionPerformanceDto
    {
        public string SessionName { get; set; }
        public int TotalTrades { get; set; }
        public int Wins { get; set; }
        public int Losses { get; set; }
        public decimal WinRate { get; set; }
        public decimal NetProfit { get; set; }
        public decimal ProfitFactor { get; set; }
        public decimal AverageRMultiple { get; set; }
    }

    public class SymbolPerformanceDto
    {
        public string Symbol { get; set; }
        public int TotalTrades { get; set; }
        public decimal WinRate { get; set; }
        public decimal NetProfit { get; set; }
    }

    public class QuantitativeMetricsDto
    {
        public int TotalTradesAnalyzed { get; set; }
        public decimal OverallWinRate { get; set; }
        public decimal TotalNetProfit { get; set; }
        public decimal ProfitFactor { get; set; }
        public decimal AverageRMultiple { get; set; }
        public string PrimaryMistakePattern { get; set; }
        public List<SessionPerformanceDto> SessionBreakdown { get; set; } = new List<SessionPerformanceDto>();
        public List<SymbolPerformanceDto> SymbolBreakdown { get; set; } = new List<SymbolPerformanceDto>();
    }

    public class AiChatResponseDto
    {
        public string Query { get; set; }
        public string DirectAnswer { get; set; }
        public string QuantitativeSupportingData { get; set; }
        public string IdentifiedBehavioralLeak { get; set; }
        public List<string> CorrectiveRecommendations { get; set; } = new List<string>();
        public QuantitativeMetricsDto KeyMetrics { get; set; } = new QuantitativeMetricsDto();
        public string RawMarkdown { get; set; }
        public string EngineProvider { get; set; } = "gemini-2.5-flash";
        public string SelectedSymbol { get; set; }
        public string SelectedTimeframe { get; set; }
        public string PersonalBrainSummary { get; set; }
        public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class ChatMessageContextDto
    {
        public string Role { get; set; } // "user" or "assistant"
        public string Content { get; set; }
    }

    public class AiChatRequestDto
    {
        public string Query { get; set; }
        public int? AccountId { get; set; }
        public string Symbol { get; set; }
        public string Timeframe { get; set; }
        public int? StrategyId { get; set; }
        public string ProviderPreference { get; set; } // "auto", "gemini", "deterministic"
        public List<ChatMessageContextDto> ConversationHistory { get; set; } = new List<ChatMessageContextDto>();
    }
}
