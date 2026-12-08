using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Project;

namespace ProjectAPI.Services.Gemini
{
    public enum GatewayErrorType
    {
        None = 0,
        ConfigurationMissing = 1,
        RateLimitExceeded = 2,
        AuthenticationFailed = 3,
        InvalidRequest = 4,
        TransientError = 5,
        ModelUnavailable = 6,
        SerializationFailed = 7
    }

    public class GatewayExecutionRequest
    {
        public string SystemInstruction { get; set; }
        public string UserPrompt { get; set; }
        public object ContentsPayload { get; set; }
        public string Model { get; set; }
        public string FallbackModel { get; set; }
        public int CallerId { get; set; } = 0;
        public int? AccountScopeId { get; set; }
        public double? Temperature { get; set; }
        public int? TimeoutSeconds { get; set; }
        public string ResponseMimeType { get; set; } = "application/json";
        public TimeSpan? CacheDuration { get; set; }
        public bool SkipCache { get; set; } = false;
        public int? MaxRetries { get; set; }
    }

    public class GatewayExecutionResult
    {
        public bool IsSuccess { get; set; }
        public string ResponseText { get; set; }
        public string ModelUsed { get; set; }
        public bool IsFallbackUsed { get; set; }
        public bool IsCached { get; set; }
        public long ExecutionTimeMs { get; set; }
        public string ErrorMessage { get; set; }
        public int? StatusCode { get; set; }
        public GatewayErrorType ErrorType { get; set; } = GatewayErrorType.None;
    }

    public interface IAiGateway
    {
        // Core Resilient Gateway Execution
        Task<GatewayExecutionResult> ExecuteAsync(GatewayExecutionRequest request);

        // High-level Domain Services
        Task<AiChartAnalysisResponseDto> AnalyzeChartAsync(AiChartAnalysisRequestDto request, int callerId);
        Task<AiChartQuestionResponseDto> AskChartQuestionAsync(AiChartQuestionRequestDto request, int callerId);
        Task<AiStrategyResearchResponseDto> ResearchStrategyAsync(AiStrategyResearchRequestDto request, int callerId);
        Task<AiBacktestExplanationResponseDto> ExplainBacktestAsync(AiBacktestExplanationRequestDto request, int callerId);
        Task<AiChatResponseDto> QueryJournalAsync(string userPrompt, int callerId, bool isSuperAdmin, int? accountId = null, List<ChatMessageContextDto> conversationHistory = null);
        Task<AiTradeReviewDto> AnalyzeTradeAsync(Trade trade, Strategy strategy, int callerId = 0);
        Task<AiWeeklyDebriefDto> GenerateWeeklyDebriefAsync(List<Trade> weeklyTrades, decimal currentDrawdown, int callerId = 0);
        Task<AiGatewayStatusDto> GetGatewayStatusAsync();

        // Diagnostics and Cache Management
        void ClearCache();
        int CacheCount { get; }
    }
}
