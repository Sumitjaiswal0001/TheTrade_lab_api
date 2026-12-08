using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Project;
using ProjectAPI.Services.Gemini;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class GeminiAiGatewayTests
    {
        private class TestHttpMessageHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;
            public int CallCount { get; private set; }

            public TestHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
            {
                _handler = handler;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                CallCount++;
                return Task.FromResult(_handler(request));
            }
        }

        private static string CreateGeminiSuccessJson(string innerText)
        {
            var payload = new
            {
                candidates = new[]
                {
                    new
                    {
                        content = new
                        {
                            parts = new[] { new { text = innerText } }
                        }
                    }
                }
            };
            return JsonConvert.SerializeObject(payload);
        }

        [Fact]
        public async Task Test1_GatewaySuccessfulGeminiRequest_ReturnsCleanResponse()
        {
            string expectedAnswer = "{\"DirectAnswer\": \"Strategy adheres strictly to 2R targets.\"}";
            var handler = new TestHttpMessageHandler(req =>
            {
                Assert.True(req.Headers.Contains("x-goog-api-key"));
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(CreateGeminiSuccessJson(expectedAnswer), Encoding.UTF8, "application/json")
                };
            });

            var client = new HttpClient(handler);
            var gateway = new GeminiAiGateway(client, "TEST_API_KEY", "gemini-flash-lite-latest", "gemini-1.5-flash");

            var req = new GatewayExecutionRequest
            {
                UserPrompt = "Explain risk profile",
                CallerId = 1,
                SkipCache = true
            };

            var result = await gateway.ExecuteAsync(req);

            Assert.True(result.IsSuccess);
            Assert.Equal(expectedAnswer, result.ResponseText);
            Assert.Equal("gemini-flash-lite-latest", result.ModelUsed);
            Assert.False(result.IsFallbackUsed);
            Assert.Equal(1, handler.CallCount);
        }

        [Fact]
        public async Task Test2_InvalidApiKey_ReturnsAuthenticationFailed_WithoutRetry()
        {
            int callCount = 0;
            var handler = new TestHttpMessageHandler(req =>
            {
                callCount++;
                return new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = new StringContent("{\"error\": {\"code\": 401, \"message\": \"API_KEY_INVALID\"}}", Encoding.UTF8, "application/json")
                };
            });

            var client = new HttpClient(handler);
            var gateway = new GeminiAiGateway(client, "INVALID_KEY", "gemini-flash-lite-latest", "gemini-1.5-flash");

            var req = new GatewayExecutionRequest
            {
                UserPrompt = "Test query",
                CallerId = 2,
                SkipCache = true,
                MaxRetries = 3
            };

            var result = await gateway.ExecuteAsync(req);

            Assert.False(result.IsSuccess);
            Assert.Equal(GatewayErrorType.AuthenticationFailed, result.ErrorType);
            // 401 should NEVER be retried
            Assert.Equal(1, callCount);
        }

        [Fact]
        public async Task Test3_TimeoutHandling_ReturnsTransientError()
        {
            var handler = new TestHttpMessageHandler(req =>
            {
                throw new TaskCanceledException("Request timed out");
            });

            var client = new HttpClient(handler);
            var gateway = new GeminiAiGateway(client, "TEST_KEY", "gemini-flash-lite-latest", "gemini-1.5-flash");

            var req = new GatewayExecutionRequest
            {
                UserPrompt = "Test timeout",
                CallerId = 3,
                SkipCache = true,
                MaxRetries = 1,
                TimeoutSeconds = 1
            };

            var result = await gateway.ExecuteAsync(req);

            Assert.False(result.IsSuccess);
            Assert.Equal(GatewayErrorType.TransientError, result.ErrorType);
            Assert.Contains("timed out", result.ErrorMessage);
        }

        [Fact]
        public async Task Test4_TransientFailureAndBoundedRetry_SucceedsOnSecondAttempt()
        {
            int attempts = 0;
            var handler = new TestHttpMessageHandler(req =>
            {
                attempts++;
                if (attempts == 1)
                {
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                    {
                        Content = new StringContent("{\"error\": {\"code\": 503, \"message\": \"Backend overloaded\"}}", Encoding.UTF8, "application/json")
                    };
                }
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(CreateGeminiSuccessJson("{\"Result\": \"Recovered\"}"), Encoding.UTF8, "application/json")
                };
            });

            var client = new HttpClient(handler);
            var gateway = new GeminiAiGateway(client, "TEST_KEY", "gemini-flash-lite-latest", "gemini-1.5-flash");

            var req = new GatewayExecutionRequest
            {
                UserPrompt = "Retry query",
                CallerId = 4,
                SkipCache = true,
                MaxRetries = 2
            };

            var result = await gateway.ExecuteAsync(req);

            Assert.True(result.IsSuccess);
            Assert.Equal("{\"Result\": \"Recovered\"}", result.ResponseText);
            Assert.Equal(2, attempts);
        }

        [Fact]
        public async Task Test5_ModelFallback_SwitchesToSecondaryModelWhenPrimaryFails()
        {
            var handler = new TestHttpMessageHandler(req =>
            {
                if (req.RequestUri != null && req.RequestUri.ToString().Contains("gemini-flash-lite-latest"))
                {
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                    {
                        Content = new StringContent("{\"error\": {\"code\": 503, \"message\": \"Primary model quota exhausted\"}}", Encoding.UTF8, "application/json")
                    };
                }
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(CreateGeminiSuccessJson("{\"Result\": \"SuccessFromFallback\"}"), Encoding.UTF8, "application/json")
                };
            });

            var client = new HttpClient(handler);
            var gateway = new GeminiAiGateway(client, "TEST_KEY", "gemini-flash-lite-latest", "gemini-1.5-flash");

            var req = new GatewayExecutionRequest
            {
                UserPrompt = "Fallback test query",
                CallerId = 5,
                SkipCache = true,
                MaxRetries = 1 // 1 try on primary, then fallback
            };

            var result = await gateway.ExecuteAsync(req);

            Assert.True(result.IsSuccess);
            Assert.True(result.IsFallbackUsed);
            Assert.Equal("gemini-1.5-flash", result.ModelUsed);
            Assert.Equal("{\"Result\": \"SuccessFromFallback\"}", result.ResponseText);
        }

        [Fact]
        public async Task Test6_RateLimiting_RejectsBurstCallsExceedingThreshold()
        {
            var handler = new TestHttpMessageHandler(req =>
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(CreateGeminiSuccessJson("{\"Status\": \"OK\"}"), Encoding.UTF8, "application/json")
                };
            });

            var client = new HttpClient(handler);
            var gateway = new GeminiAiGateway(client, "TEST_KEY", "gemini-flash-lite-latest", "gemini-1.5-flash");

            int testCallerId = 99999;
            bool rateLimitTriggered = false;

            // Gateway allows max 30 requests per minute
            for (int i = 0; i < 35; i++)
            {
                var req = new GatewayExecutionRequest
                {
                    UserPrompt = $"Burst {i}",
                    CallerId = testCallerId,
                    SkipCache = true
                };
                var res = await gateway.ExecuteAsync(req);
                if (res.ErrorType == GatewayErrorType.RateLimitExceeded)
                {
                    rateLimitTriggered = true;
                    break;
                }
            }

            Assert.True(rateLimitTriggered, "Gateway should enforce rate limits on high-frequency bursts from the same caller.");
        }

        [Fact]
        public async Task Test7_CacheHitAndCacheMiss_ReturnsCachedResultOnEquivalentInput()
        {
            int upstreamCalls = 0;
            var handler = new TestHttpMessageHandler(req =>
            {
                upstreamCalls++;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(CreateGeminiSuccessJson("{\"Analysis\": \"Cached Playbook Data\"}"), Encoding.UTF8, "application/json")
                };
            });

            var client = new HttpClient(handler);
            var gateway = new GeminiAiGateway(client, "TEST_KEY", "gemini-flash-lite-latest", "gemini-1.5-flash");
            gateway.ClearCache();

            var req = new GatewayExecutionRequest
            {
                UserPrompt = "Deterministic static analysis for trade #100",
                CallerId = 501,
                AccountScopeId = 1,
                CacheDuration = TimeSpan.FromMinutes(5),
                SkipCache = false
            };

            // Call 1: Miss
            var res1 = await gateway.ExecuteAsync(req);
            Assert.True(res1.IsSuccess);
            Assert.False(res1.IsCached);
            Assert.Equal(1, upstreamCalls);

            // Call 2: Hit
            var res2 = await gateway.ExecuteAsync(req);
            Assert.True(res2.IsSuccess);
            Assert.True(res2.IsCached);
            Assert.Contains("Cached", res2.ModelUsed);
            Assert.Equal(1, upstreamCalls); // No second upstream call!
        }

        [Fact]
        public async Task Test8_CrossUserCacheIsolation_DifferentUsersDoNotShareCache()
        {
            int upstreamCalls = 0;
            var handler = new TestHttpMessageHandler(req =>
            {
                upstreamCalls++;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(CreateGeminiSuccessJson("{\"UserSpecific\": \"Data\"}"), Encoding.UTF8, "application/json")
                };
            });

            var client = new HttpClient(handler);
            var gateway = new GeminiAiGateway(client, "TEST_KEY", "gemini-flash-lite-latest", "gemini-1.5-flash");
            gateway.ClearCache();

            string commonPrompt = "What is my current performance?";

            // User 601 calls
            var reqUser1 = new GatewayExecutionRequest
            {
                UserPrompt = commonPrompt,
                CallerId = 601,
                AccountScopeId = 10,
                CacheDuration = TimeSpan.FromMinutes(5)
            };
            var res1 = await gateway.ExecuteAsync(reqUser1);
            Assert.True(res1.IsSuccess);
            Assert.False(res1.IsCached);
            Assert.Equal(1, upstreamCalls);

            // User 602 calls with identical prompt -> MUST NOT HIT USER 601's CACHE!
            var reqUser2 = new GatewayExecutionRequest
            {
                UserPrompt = commonPrompt,
                CallerId = 602, // Different user
                AccountScopeId = 20, // Different account
                CacheDuration = TimeSpan.FromMinutes(5)
            };
            var res2 = await gateway.ExecuteAsync(reqUser2);
            Assert.True(res2.IsSuccess);
            Assert.False(res2.IsCached); // Must be a cache miss!
            Assert.Equal(2, upstreamCalls); // Must trigger a separate upstream call!
        }

        [Fact]
        public async Task Test9_FTMateResponseCompatibility_RoutesThroughGateway()
        {
            string expectedJson = JsonConvert.SerializeObject(new AiChatResponseDto
            {
                DirectAnswer = "Your London session win rate is 65% with strict 2R discipline.",
                QuantitativeSupportingData = "• London Win Rate: 65%\n• NYAM Win Rate: 40%",
                IdentifiedBehavioralLeak = "Overtrading during Friday lunch",
                CorrectiveRecommendations = new List<string> { "Halt trading after 11:30 AM NY" }
            });

            var handler = new TestHttpMessageHandler(req =>
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(CreateGeminiSuccessJson(expectedJson), Encoding.UTF8, "application/json")
                };
            });

            var client = new HttpClient(handler);
            var gateway = new GeminiAiGateway(client, "TEST_KEY", "gemini-1.5-flash", "gemini-1.5-flash");
            var chatService = new GeminiChatService(gateway, client, "TEST_KEY", "gemini-1.5-flash");

            var explicitTrades = new List<Trade>
            {
                new Trade { TradeId = 1, Symbol = "XAUUSD", NetProfit = 250m, RMultiple = 2.0m, SessionName = "London" }
            };

            var response = await chatService.QueryJournalAsync("What is my win rate?", 1, true, 1, null, explicitTrades);

            Assert.NotNull(response);
            Assert.Contains("London session win rate is 65%", response.DirectAnswer);
            Assert.Contains("Friday lunch", response.IdentifiedBehavioralLeak);
            Assert.NotEmpty(response.CorrectiveRecommendations);
        }

        [Fact]
        public async Task Test10_TradeAiReviewCompatibility_RoutesThroughGateway()
        {
            string expectedJson = JsonConvert.SerializeObject(new
            {
                TradeId = 555,
                PlaybookAdherenceScore = 92,
                ExecutionRating = "EXCELLENT",
                BehavioralMistakes = new List<string> { "DISCIPLINED" },
                MistakeTags = "DISCIPLINED",
                StrategyAlignmentSummary = "Clean sweep of Asia lows followed by MSS.",
                ExecutionFlaws = new List<string>(),
                ActionableAdvice = "Maintain identical risk parameters.",
                NextTradeFocus = "Wait for clean liquidity sweeps."
            });

            var handler = new TestHttpMessageHandler(req =>
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(CreateGeminiSuccessJson(expectedJson), Encoding.UTF8, "application/json")
                };
            });

            var client = new HttpClient(handler);
            var gateway = new GeminiAiGateway(client, "TEST_KEY", "gemini-2.5-flash", "gemini-1.5-flash");
            var aiService = new GeminiAiService(gateway, client, "TEST_KEY", "gemini-2.5-flash");

            var trade = new Trade
            {
                TradeId = 555,
                Symbol = "XAUUSD",
                TradeType = 1,
                OpenPrice = 2700m,
                ClosePrice = 2720m,
                StopLoss = 2690m,
                NetProfit = 1000m,
                TradingAccountId = 1
            };

            var strategy = new Strategy { StrategyId = 1, Name = "Asia Sweep" };
            var review = await aiService.AnalyzeTradeAsync(trade, strategy);

            Assert.NotNull(review);
            Assert.Equal(555, review.TradeId);
            Assert.Equal(92, review.PlaybookAdherenceScore);
            Assert.Equal("EXCELLENT", review.ExecutionRating);
            Assert.Equal("DISCIPLINED", review.MistakeTags);
        }

        [Fact]
        public async Task Test11_WeeklyDebriefCompatibility_RoutesThroughGateway()
        {
            string expectedJson = JsonConvert.SerializeObject(new
            {
                TotalTrades = 5,
                WinRate = 60.0,
                NetProfit = 1250.0,
                CurrentDrawdown = 1.8,
                AverageAdherenceScore = 88.0,
                TopBehavioralMistakes = new List<string> { "PREMATURE_EXIT" },
                PsychologicalAssessment = "Solid emotional control maintained throughout high-impact CPI event.",
                RiskSentinelObservations = "Capital preservation prioritized.",
                ActionPlanForNextWeek = new List<string> { "Hold trades to full 2R target" }
            });

            var handler = new TestHttpMessageHandler(req =>
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(CreateGeminiSuccessJson(expectedJson), Encoding.UTF8, "application/json")
                };
            });

            var client = new HttpClient(handler);
            var gateway = new GeminiAiGateway(client, "TEST_KEY", "gemini-2.5-flash", "gemini-1.5-flash");
            var aiService = new GeminiAiService(gateway, client, "TEST_KEY", "gemini-2.5-flash");

            var weeklyTrades = new List<Trade>
            {
                new Trade { TradeId = 1, NetProfit = 500m, TradingAccountId = 1 },
                new Trade { TradeId = 2, NetProfit = -200m, TradingAccountId = 1 },
                new Trade { TradeId = 3, NetProfit = 450m, TradingAccountId = 1 }
            };

            var debrief = await aiService.GenerateWeeklyDebriefAsync(weeklyTrades, 1.8m);

            Assert.NotNull(debrief);
            Assert.Equal(3, debrief.TotalTrades);
            Assert.Contains("Solid emotional control", debrief.PsychologicalAssessment);
            Assert.NotEmpty(debrief.ActionPlanForNextWeek);
        }

        [Fact]
        public async Task Test12_GatewayStatusAndConfiguration_ReportsConfiguredParameters()
        {
            var handler = new TestHttpMessageHandler(req =>
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(CreateGeminiSuccessJson("Pong"), Encoding.UTF8, "application/json")
                };
            });

            var client = new HttpClient(handler);
            var gateway = new GeminiAiGateway(client, "AIzaSyDUMMY_KEY_FOR_STATUS_PROBE_12345", "gemini-flash-lite-latest", "gemini-1.5-flash");

            var status = await gateway.GetGatewayStatusAsync();

            Assert.NotNull(status);
            Assert.Equal("Google Gemini", status.Provider);
            Assert.Equal("gemini-flash-lite-latest", status.PrimaryModel);
            Assert.Equal("gemini-1.5-flash", status.FallbackModel);
            Assert.True(status.ApiKeyConfigured);
            Assert.True(status.FallbackEnabled);
        }
    }
}
