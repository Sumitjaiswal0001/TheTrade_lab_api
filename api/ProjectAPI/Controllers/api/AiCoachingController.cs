using System;
using System.Collections.Generic;
using System.Configuration;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Web.Http;
using Newtonsoft.Json;
using Project;
using ProjectAPI.Security;
using ProjectAPI.Services.Gemini;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/AiCoaching")]
    public class AiCoachingController : ApiController
    {
        private static readonly HttpClient HttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };

        public class CoachingRequest
        {
            public int TradingAccountId { get; set; }
            public string Provider { get; set; } // "local" (Ollama), "gemini", or "auto"
            public string FocusArea { get; set; } // "General", "RiskManagement", "Psychology", "Execution"
        }

        [HttpPost]
        [Route("AnalyzeJournal")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> AnalyzeJournal(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                var decryptData = CryptoJs.Decrypt(requestModel.request, CryptoJs.key, CryptoJs.iv);
                var req = JsonConvert.DeserializeObject<CoachingRequest>(decryptData) ?? new CoachingRequest();

                List<dynamic> tradesList = new List<dynamic>();
                using (var dbContext = new MyTradeLabContext())
                {
                    var query = from t in dbContext.Trades
                                join a in dbContext.TradingAccounts on t.TradingAccountId equals a.TradingAccountId
                                where (isSuperAdmin || a.CreatedBy == callerId)
                                && (req.TradingAccountId == 0 || t.TradingAccountId == req.TradingAccountId)
                                && t.ClosePrice != null
                                && t.Status != 0
                                orderby t.CloseTime descending
                                select new
                                {
                                    t.TradeId,
                                    t.Symbol,
                                    t.TradeType,
                                    t.Volume,
                                    t.OpenPrice,
                                    t.ClosePrice,
                                    t.StopLoss,
                                    t.TakeProfit,
                                    t.OpenTime,
                                    t.CloseTime,
                                    t.NetProfit,
                                    t.RMultiple,
                                    t.SetupStrategy,
                                    t.SessionName,
                                    t.Notes
                                };

                    var rawTrades = query.Take(50).ToList();
                    tradesList.AddRange(rawTrades);
                }

                if (tradesList.Count == 0)
                {
                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Provider = "Deterministic Quant Engine",
                        Summary = "No closed trades recorded yet. Log or import at least 3 completed trades to generate personalized AI coaching analysis.",
                        ActionableAdvice = new[]
                        {
                            "Log your next live or demo trade with clear Entry, Stop Loss, and Take Profit levels.",
                            "Record your emotional state and reasoning in the Trade Journal Notes section."
                        },
                        MetricsSnapshot = new { TotalTrades = 0, WinRate = 0, ProfitFactor = 0 },
                        Message = ConstantData.SuccessMessage,
                        StatusCode = 200
                    });
                }

                // Compute Quant Diagnostics
                int total = tradesList.Count;
                int wins = tradesList.Count(x => (decimal)x.NetProfit > 0);
                int losses = tradesList.Count(x => (decimal)x.NetProfit < 0);
                decimal grossWin = tradesList.Where(x => (decimal)x.NetProfit > 0).Sum(x => (decimal)x.NetProfit);
                decimal grossLoss = Math.Abs(tradesList.Where(x => (decimal)x.NetProfit < 0).Sum(x => (decimal)x.NetProfit));
                decimal winRate = Math.Round(((decimal)wins / total) * 100m, 1);
                decimal profitFactor = grossLoss > 0 ? Math.Round(grossWin / grossLoss, 2) : 999m;

                int tradesWithoutSl = tradesList.Count(x => x.StopLoss == null || (decimal)x.StopLoss <= 0);
                int bigLosses = tradesList.Count(x => x.RMultiple != null && (decimal)x.RMultiple <= -2.0m);

                // Identify revenge trading patterns (trades opened within 10 minutes of a losing trade)
                int revengeClusterCount = 0;
                var orderedByOpen = tradesList.OrderBy(x => (DateTime)x.OpenTime).ToList();
                for (int i = 1; i < orderedByOpen.Count; i++)
                {
                    var prev = orderedByOpen[i - 1];
                    var curr = orderedByOpen[i];
                    if ((decimal)prev.NetProfit < 0 && prev.CloseTime != null)
                    {
                        TimeSpan gap = ((DateTime)curr.OpenTime) - ((DateTime)prev.CloseTime);
                        if (gap.TotalMinutes >= 0 && gap.TotalMinutes <= 10)
                        {
                            revengeClusterCount++;
                        }
                    }
                }

                // Prepare anonymized prompt
                var promptBuilder = new StringBuilder();
                promptBuilder.AppendLine("You are an elite quantitative trading psychologist and risk management coach.");
                promptBuilder.AppendLine("Analyze the following anonymized trader performance metrics and provide concise, rigorous feedback.");
                promptBuilder.AppendLine($"Total Sample Trades: {total}");
                promptBuilder.AppendLine($"Win Rate: {winRate}% ({wins} wins, {losses} losses)");
                promptBuilder.AppendLine($"Profit Factor: {profitFactor}");
                promptBuilder.AppendLine($"Trades executed without Stop Loss: {tradesWithoutSl}");
                promptBuilder.AppendLine($"Discipline Violations (Losses > 2R): {bigLosses}");
                promptBuilder.AppendLine($"Potential Revenge Trades (within 10m of a loss): {revengeClusterCount}");
                promptBuilder.AppendLine($"Focus Area Requested: {req.FocusArea ?? "General"}");
                promptBuilder.AppendLine("\nRespond in JSON with three keys: 'strengths' (array of strings), 'criticalMistakes' (array of strings), and 'actionPlan' (array of 3 prioritized concrete actions).");

                string promptText = promptBuilder.ToString();
                string providerUsed = "Deterministic Quant Engine";
                string aiResponseText = null;

                string requestedProvider = (req.Provider ?? "auto").ToLower();

                // 1. Try Gemini via Unified AI Gateway if requested or auto
                if (requestedProvider == "gemini" || requestedProvider == "auto")
                {
                    try
                    {
                        var execReq = new GatewayExecutionRequest
                        {
                            SystemInstruction = "You are an institutional trading performance coach. Respond strictly in valid JSON with three keys: 'strengths', 'criticalMistakes', and 'actionPlan'.",
                            UserPrompt = promptText,
                            Model = "gemini-1.5-flash",
                            FallbackModel = "gemini-flash-lite-latest",
                            CallerId = callerId > 0 ? callerId : 1,
                            AccountScopeId = req.TradingAccountId > 0 ? req.TradingAccountId : (int?)null,
                            Temperature = 0.2,
                            TimeoutSeconds = 30
                        };

                        var execRes = await GeminiAiGateway.Instance.ExecuteAsync(execReq).ConfigureAwait(false);
                        if (execRes.IsSuccess && !string.IsNullOrWhiteSpace(execRes.ResponseText))
                        {
                            aiResponseText = execRes.ResponseText;
                            providerUsed = $"Google Gemini ({execRes.ModelUsed}) via Unified AI Gateway";
                        }
                    }
                    catch {}
                }

                // 2. Try Local Ollama if Gemini was not used
                if (aiResponseText == null && (requestedProvider == "local" || requestedProvider == "auto"))
                {
                    try
                    {
                        var ollamaPayload = new
                        {
                            model = "llama3",
                            prompt = promptText,
                            stream = false
                        };
                        var ollamaContent = new StringContent(JsonConvert.SerializeObject(ollamaPayload), Encoding.UTF8, "application/json");
                        var ollamaResp = await HttpClient.PostAsync("http://localhost:11434/api/generate", ollamaContent);
                        if (ollamaResp.IsSuccessStatusCode)
                        {
                            var respJson = await ollamaResp.Content.ReadAsStringAsync();
                            dynamic ollamaParsed = JsonConvert.DeserializeObject(respJson);
                            string rawText = ollamaParsed?.response;
                            if (!string.IsNullOrWhiteSpace(rawText))
                            {
                                aiResponseText = rawText;
                                providerUsed = "Local Ollama (Llama 3)";
                            }
                        }
                    }
                    catch {}
                }

                // Fallback to Deterministic Quant Engine if external AI calls fail or offline
                List<string> strengths = new List<string>();
                List<string> mistakes = new List<string>();
                List<string> actions = new List<string>();

                if (winRate >= 50m) strengths.Add($"Healthy win rate of {winRate}% indicates strong setup selection.");
                if (profitFactor >= 1.5m) strengths.Add($"Strong Profit Factor of {profitFactor} demonstrates favorable risk-to-reward.");
                if (tradesWithoutSl == 0) strengths.Add("100% stop-loss discipline observed across all sample trades.");

                if (tradesWithoutSl > 0) mistakes.Add($"Identified {tradesWithoutSl} trades executed without an initial Stop Loss.");
                if (bigLosses > 0) mistakes.Add($"Identified {bigLosses} trades where realized loss exceeded 2R, showing manual exit hesitation.");
                if (revengeClusterCount > 0) mistakes.Add($"Detected {revengeClusterCount} trades opened within 10 minutes of a loss (revenge trading signature).");

                if (actions.Count == 0)
                {
                    actions.Add(tradesWithoutSl > 0 ? "Mandate hard stop losses at trade entry before market submission." : "Maintain pre-trade R-Multiple checklist.");
                    actions.Add(revengeClusterCount > 0 ? "Enforce a mandatory 15-minute cooling off period following any stopped-out trade." : "Keep position sizes uniform (<= 1% account risk per idea).");
                    actions.Add("Review and categorize each trade setup in the journal to identify your highest-expectancy session.");
                }

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    Provider = providerUsed,
                    AiNarrative = aiResponseText,
                    Diagnostics = new
                    {
                        TotalTradesSampled = total,
                        WinRate = winRate,
                        ProfitFactor = profitFactor,
                        TradesWithoutStopLoss = tradesWithoutSl,
                        ExcessiveLosses = bigLosses,
                        RevengeClusters = revengeClusterCount
                    },
                    Strengths = strengths,
                    CriticalMistakes = mistakes,
                    ActionPlan = actions,
                    Message = ConstantData.SuccessMessage,
                    StatusCode = 200
                });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }
    }
}
