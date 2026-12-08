using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Project;

namespace ProjectAPI.Services.Gemini
{
    public interface IGeminiAiService
    {
        Task<AiTradeReviewDto> AnalyzeTradeAsync(Trade trade, Strategy strategy);
        Task<AiWeeklyDebriefDto> GenerateWeeklyDebriefAsync(List<Trade> weeklyTrades, decimal currentDrawdown);
    }
}
