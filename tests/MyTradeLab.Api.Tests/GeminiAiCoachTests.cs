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
    public class GeminiAiCoachTests
    {
        private class MockHttpMessageHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

            public MockHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
            {
                _responder = responder;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                return Task.FromResult(_responder(request));
            }
        }

        [Fact]
        public async Task AnalyzeTradeAsync_DeterministicFallback_ProducesValidInstitutionalReview()
        {
            var service = new GeminiAiService();
            var trade = new Trade
            {
                TradeId = 101,
                Symbol = "EURUSD",
                TradeType = 1, // Buy
                Volume = 1.0m,
                OpenPrice = 1.0850m,
                ClosePrice = 1.0880m,
                StopLoss = 1.0830m,
                TakeProfit = 1.0890m,
                NetProfit = 300m,
                RMultiple = 1.50m,
                SetupStrategy = "Fair Value Gap & Liquidity Sweep"
            };

            var strategy = new Strategy
            {
                StrategyId = 1,
                Name = "Fair Value Gap & Liquidity Sweep",
                EntryRules = "Retest of 15m FVG after liquidity sweep",
                ExitRules = "Opposing liquidity or 2R target",
                TargetRMultiple = 2.00m,
                MaxRiskPerTradePercent = 1.00m
            };

            var review = await service.AnalyzeTradeAsync(trade, strategy);

            Assert.NotNull(review);
            Assert.Equal(101, review.TradeId);
            Assert.InRange(review.PlaybookAdherenceScore, 0, 100);
            Assert.False(string.IsNullOrWhiteSpace(review.ExecutionRating));
            Assert.False(string.IsNullOrWhiteSpace(review.ActionableAdvice));
            Assert.False(string.IsNullOrWhiteSpace(review.NextTradeFocus));
        }

        [Fact]
        public async Task AnalyzeTradeAsync_NoStopLoss_FlagsDisciplineViolation()
        {
            var service = new GeminiAiService();
            var trade = new Trade
            {
                TradeId = 102,
                Symbol = "XAUUSD",
                TradeType = 2, // Sell
                Volume = 0.50m,
                OpenPrice = 2735.00m,
                ClosePrice = 2720.00m,
                StopLoss = null, // NO SL!
                NetProfit = 750m,
                RMultiple = null
            };

            var strategy = new Strategy
            {
                StrategyId = 2,
                Name = "Volume Profile & POC Retest",
                RiskRules = "Hard stop loss mandatory"
            };

            var review = await service.AnalyzeTradeAsync(trade, strategy);

            Assert.NotNull(review);
            Assert.Contains("NO_STOP_LOSS", review.BehavioralMistakes);
            Assert.Contains("NO_STOP_LOSS", review.MistakeTags);
            Assert.True(review.PlaybookAdherenceScore <= 65, "Adherence score should be heavily penalized for omitting stop loss");
        }

        [Fact]
        public async Task AnalyzeTradeAsync_PrematureExit_FlagsEarlyExitMistake()
        {
            var service = new GeminiAiService();
            var trade = new Trade
            {
                TradeId = 103,
                Symbol = "BTCUSD",
                TradeType = 1,
                Volume = 0.10m,
                OpenPrice = 68000m,
                ClosePrice = 68150m,
                StopLoss = 67500m,
                NetProfit = 15m,
                RMultiple = 0.30m // Winner cut short at 0.3R
            };

            var strategy = new Strategy
            {
                StrategyId = 3,
                Name = "London Open Breakout",
                TargetRMultiple = 3.00m
            };

            var review = await service.AnalyzeTradeAsync(trade, strategy);

            Assert.NotNull(review);
            Assert.Contains("PREMATURE_EXIT", review.BehavioralMistakes);
        }

        [Fact]
        public async Task AnalyzeTradeAsync_OverleveragedLoss_FlagsOverleveragedTag()
        {
            var service = new GeminiAiService();
            var trade = new Trade
            {
                TradeId = 104,
                Symbol = "US30",
                TradeType = 1,
                Volume = 5.0m,
                OpenPrice = 42000m,
                ClosePrice = 41400m,
                StopLoss = 41800m,
                NetProfit = -3000m,
                RMultiple = -3.00m // 3R loss!
            };

            var strategy = new Strategy
            {
                StrategyId = 1,
                Name = "Index Momentum"
            };

            var review = await service.AnalyzeTradeAsync(trade, strategy);

            Assert.NotNull(review);
            Assert.Contains("OVERLEVERAGED", review.BehavioralMistakes);
        }

        [Fact]
        public async Task GenerateWeeklyDebriefAsync_CalculatesAggregatesAndActionPlan()
        {
            var service = new GeminiAiService();
            var weeklyTrades = new List<Trade>
            {
                new Trade { TradeId = 1, NetProfit = 500m, RMultiple = 2.0m, StopLoss = 100m },
                new Trade { TradeId = 2, NetProfit = -250m, RMultiple = -1.0m, StopLoss = 100m },
                new Trade { TradeId = 3, NetProfit = 400m, RMultiple = 1.6m, StopLoss = 100m }
            };

            var debrief = await service.GenerateWeeklyDebriefAsync(weeklyTrades, 2.50m);

            Assert.NotNull(debrief);
            Assert.Equal(3, debrief.TotalTrades);
            Assert.Equal(66.7m, debrief.WinRate);
            Assert.Equal(650m, debrief.NetProfit);
            Assert.Equal(2.50m, debrief.CurrentDrawdown);
            Assert.NotNull(debrief.ActionPlanForNextWeek);
            Assert.NotEmpty(debrief.ActionPlanForNextWeek);
        }

        [Fact]
        public async Task AnalyzeTradeAsync_WithMockedGeminiHttpResponse_ParsesJsonPayload()
        {
            string expectedJson = JsonConvert.SerializeObject(new
            {
                TradeId = 200,
                PlaybookAdherenceScore = 95,
                ExecutionRating = "EXCELLENT",
                BehavioralMistakes = new List<string> { "DISCIPLINED" },
                MistakeTags = "DISCIPLINED",
                StrategyAlignmentSummary = "Perfect liquidity sweep entry with 2.5R target achieved.",
                ExecutionFlaws = new List<string>(),
                ActionableAdvice = "Continue waiting for high probability HTF sweeps.",
                NextTradeFocus = "Replicate identical entry criteria."
            });

            var geminiApiResponse = new
            {
                candidates = new[]
                {
                    new
                    {
                        content = new
                        {
                            parts = new[]
                            {
                                new { text = expectedJson }
                            }
                        }
                    }
                }
            };

            string geminiRaw = JsonConvert.SerializeObject(geminiApiResponse);

            var handler = new MockHttpMessageHandler(req =>
            {
                Assert.True(req.Headers.Contains("x-goog-api-key"));
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(geminiRaw, Encoding.UTF8, "application/json")
                };
            });

            var client = new HttpClient(handler);
            var service = new GeminiAiService(client, "MOCK_KEY_AQ_TEST", "gemini-2.5-flash");

            var trade = new Trade
            {
                TradeId = 200,
                Symbol = "EURUSD",
                TradeType = 1,
                OpenPrice = 1.0800m,
                ClosePrice = 1.0850m,
                StopLoss = 1.0780m,
                NetProfit = 500m
            };

            var strategy = new Strategy { StrategyId = 1, Name = "FVG" };

            var review = await service.AnalyzeTradeAsync(trade, strategy);

            Assert.NotNull(review);
            Assert.Equal(200, review.TradeId);
            Assert.Equal(95, review.PlaybookAdherenceScore);
            Assert.Equal("EXCELLENT", review.ExecutionRating);
            Assert.Contains("DISCIPLINED", review.MistakeTags);
        }

        [Theory]
        [InlineData("hello")]
        [InlineData("Hello!")]
        [InlineData("hi")]
        [InlineData("good morning")]
        [InlineData("how are you?")]
        public async Task QueryJournalAsync_WhenGreetingProvided_ReturnsConciseGreetingWithoutBehavioralLeak(string greeting)
        {
            var service = new GeminiChatService(new HttpClient(), apiKey: "MOCK_KEY", model: "gemini-1.5-flash");

            var response = await service.QueryJournalAsync(
                greeting,
                callerId: 1,
                isSuperAdmin: true);

            Assert.NotNull(response);
            Assert.Contains("Hello", response.DirectAnswer);
            Assert.Null(response.IdentifiedBehavioralLeak);
            Assert.Null(response.QuantitativeSupportingData);
            Assert.Empty(response.CorrectiveRecommendations);
            Assert.Null(response.KeyMetrics);
        }
    }
}
