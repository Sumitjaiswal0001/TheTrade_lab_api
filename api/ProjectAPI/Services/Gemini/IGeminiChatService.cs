using System.Collections.Generic;
using System.Threading.Tasks;
using Project;

namespace ProjectAPI.Services.Gemini
{
    public interface IGeminiChatService
    {
        Task<AiChatResponseDto> QueryJournalAsync(
            string userPrompt, 
            int callerId, 
            bool isSuperAdmin, 
            int? accountId = null, 
            List<ChatMessageContextDto> conversationHistory = null);
    }
}
