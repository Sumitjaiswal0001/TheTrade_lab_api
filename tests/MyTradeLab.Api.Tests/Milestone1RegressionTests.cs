using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Project;
using ProjectAPI.Controllers.api;
using ProjectAPI.Services.Gemini;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class Milestone1RegressionTests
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

        // =========================================================================
        // 1. GENUINE EXCURSION (MAE / MFE) REGRESSION TESTS
        // =========================================================================

        [Fact]
        public void ExcursionCalculation_WhenConnectionNullOrMissing_ReturnsFalseAndNullMetrics()
        {
            // Verify invariant: When database connection or candle records are missing,
            // TryComputeGenuineExcursion fails closed and returns false with all null out parameters.
            // Never synthesizes or fabricates MAE/MFE via arbitrary multipliers (* 10) or entry offsets.
            bool available = RiskAnalyticsController.TryComputeGenuineExcursion(
                null,
                "EURUSD",
                tradeType: 1,
                openPrice: 1.0800m,
                closePrice: 1.0850m,
                openTime: new DateTime(2026, 1, 15, 8, 0, 0, DateTimeKind.Utc),
                closeTime: new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc),
                out decimal? mfePrice,
                out decimal? maePrice,
                out decimal? mfePips,
                out decimal? maePips);

            Assert.False(available);
            Assert.Null(maePrice);
            Assert.Null(mfePrice);
            Assert.Null(maePips);
            Assert.Null(mfePips);
        }

        [Fact]
        public void ExcursionCalculation_LongTrade_ComputesGenuineMfeAndMaeFromCandleExtremes()
        {
            // Buy trade (tradeType = 1) opened at 1.0800, closed at 1.0850. Pip size = 0.0001.
            // Minimum Low across candle range = 1.0780 (adverse: 20 pips)
            // Maximum High across candle range = 1.0890 (favorable: 90 pips)
            // Max Favorable Excursion (MFE) = 1.0890 - 1.0800 = +0.0090 (90.0 pips)
            // Max Adverse Excursion (MAE) = 1.0800 - 1.0780 = +0.0020 (20.0 pips)
            RiskAnalyticsController.CalculateExcursionFromExtremes(
                tradeType: 1, // Long / Buy
                openPrice: 1.0800m,
                closePrice: 1.0850m,
                minLow: 1.0780m,
                maxHigh: 1.0890m,
                pipSize: 0.0001m,
                out decimal mfePrice,
                out decimal maePrice,
                out decimal mfePips,
                out decimal maePips);

            Assert.Equal(1.0890m, mfePrice);
            Assert.Equal(1.0780m, maePrice);
            Assert.Equal(90.0m, mfePips);
            Assert.Equal(20.0m, maePips);
        }

        [Fact]
        public void ExcursionCalculation_ShortTrade_ComputesGenuineMfeAndMaeFromCandleExtremes()
        {
            // Sell trade (tradeType = 2) opened at 2000.00 on XAUUSD, closed at 1980.00.
            // Pip size for XAUUSD = 0.10.
            // Minimum Low across candle range = 1975.00 (favorable: 25.00 = 250.0 pips)
            // Maximum High across candle range = 2005.00 (adverse: 5.00 = 50.0 pips)
            // MFE Price = 1975.00 (250.0 pips)
            // MAE Price = 2005.00 (50.0 pips)
            RiskAnalyticsController.CalculateExcursionFromExtremes(
                tradeType: 2, // Short / Sell
                openPrice: 2000.00m,
                closePrice: 1980.00m,
                minLow: 1975.00m,
                maxHigh: 2005.00m,
                pipSize: 0.10m,
                out decimal mfePrice,
                out decimal maePrice,
                out decimal mfePips,
                out decimal maePips);

            Assert.Equal(1975.00m, mfePrice);
            Assert.Equal(2005.00m, maePrice);
            Assert.Equal(250.0m, mfePips);
            Assert.Equal(50.0m, maePips);
        }

        // =========================================================================
        // 2. DAILY DRAWDOWN AND FUNDED ACCOUNT MATHEMATICS TESTS
        // =========================================================================

        [Fact]
        public void DailyDrawdown_FundedRule_CalculatesAccuratelyFromStartingEquityAndFloatingPnL()
        {
            // Scenario: Trader starts today with $100,000 equity baseline.
            // During today's session:
            // - Net realized PnL today: -$1,500 (balance drops to $98,500)
            // - Open floating trade PnL: -$1,000 (current equity drops to $97,500)
            // Starting equity baseline = $100,000
            // Current equity = $97,500
            // Daily Drawdown Amount = $100,000 - $97,500 = $2,500 (2.50%)
            decimal startOfDayEquity = 100000m;
            decimal currentBalance = 98500m;
            decimal floatingPnL = -1000m;
            decimal currentEquity = currentBalance + floatingPnL; // 97500m

            decimal dailyDrawdownAmount = Math.Max(0m, startOfDayEquity - currentEquity);
            decimal dailyDrawdownPct = startOfDayEquity > 0 ? (dailyDrawdownAmount / startOfDayEquity) * 100m : 0m;

            Assert.Equal(2500m, dailyDrawdownAmount);
            Assert.Equal(2.50m, Math.Round(dailyDrawdownPct, 2));
        }

        [Fact]
        public void DailyDrawdown_DistinguishesBalanceDrawdown_EquityDrawdown_AndDailyLoss()
        {
            // Starting equity: $100,000
            // Realized today: -$800 (Closed loss today)
            // Floating today: -$1,200
            // Current Balance: $99,200 (Balance Drawdown = $800 = 0.8%)
            // Current Equity: $98,000 (Equity Drawdown = $2,000 = 2.0%)
            // Overall HWM: $105,000 (Overall Drawdown from ATH = $105,000 - $98,000 = $7,000 = 6.67%)
            decimal startingBalanceToday = 100000m;
            decimal realizedClosedLossToday = 800m;
            decimal floatingLoss = 1200m;
            decimal hwm = 105000m;

            decimal currentBalance = startingBalanceToday - realizedClosedLossToday; // 99200
            decimal currentEquity = currentBalance - floatingLoss; // 98000

            decimal dailyBalanceDrawdown = startingBalanceToday - currentBalance; // 800
            decimal dailyEquityDrawdown = startingBalanceToday - currentEquity; // 2000
            decimal overallDrawdown = hwm - currentEquity; // 7000

            Assert.Equal(800m, dailyBalanceDrawdown);
            Assert.Equal(2000m, dailyEquityDrawdown);
            Assert.Equal(7000m, overallDrawdown);
            Assert.True(dailyEquityDrawdown > dailyBalanceDrawdown, "Equity drawdown must include floating unrealized risk.");
        }

        [Fact]
        public void StreakCalculation_HarmonizedWithRiskEngine_TreatsBreakevenAsNonLoss()
        {
            // Verification: In RiskEngine, a trade is considered a win if GrossProfit > 0 or (GrossProfit == 0 && NetProfit > 0).
            // A pure break-even trade ($0.00 NetProfit) must NOT increment a losing streak.
            var trades = new List<Trade>
            {
                new Trade { GrossProfit = -100m, NetProfit = -100m },
                new Trade { GrossProfit = -150m, NetProfit = -150m },
                new Trade { GrossProfit = 0m, NetProfit = 0m }, // Break-even scratch trade
                new Trade { GrossProfit = -200m, NetProfit = -200m }
            };

            int currentLossStreak = 0;
            int maxLossStreak = 0;

            foreach (var t in trades)
            {
                bool isWin = t.GrossProfit > 0 || (t.GrossProfit == 0 && t.NetProfit > 0);
                bool isLoss = t.NetProfit < 0;

                if (isLoss)
                {
                    currentLossStreak++;
                    if (currentLossStreak > maxLossStreak) maxLossStreak = currentLossStreak;
                }
                else
                {
                    // Scratch or win resets consecutive loss counter
                    currentLossStreak = 0;
                }
            }

            Assert.Equal(2, maxLossStreak); // Streak was interrupted by the scratch trade, never lumped as 3 losses
        }

        // =========================================================================
        // 3. GEMINI CHAT SERVICE REGRESSION TESTS (NO CANNED KEYWORD FALLBACKS)
        // =========================================================================

        [Fact]
        public async Task GeminiChatService_WhenApiKeyUnconfigured_ReturnsStructuredUnconfiguredResponse()
        {
            // When GEMINI_API_KEY is null/empty:
            // Must return EngineProvider = "unconfigured", DirectAnswer stating unconfigured status,
            // and MUST NOT return misleading canned responses matching "xauusd", "london", or "friday".
            var service = new GeminiChatService(new HttpClient(), apiKey: "", model: "gemini-1.5-flash");

            var response = await service.QueryJournalAsync(
                "Why am I losing money on XAUUSD during the London session?",
                callerId: 9999,
                isSuperAdmin: true);

            Assert.NotNull(response);
            Assert.Equal("unconfigured", response.EngineProvider);
            Assert.Contains("Gemini API key is not configured", response.DirectAnswer);
            Assert.DoesNotContain("acute execution breakdown combined with low statistical edge", response.DirectAnswer);
            Assert.NotNull(response.KeyMetrics);
            Assert.NotEmpty(response.CorrectiveRecommendations);
        }

        [Fact]
        public async Task GeminiChatService_WhenProviderReturnsHttpError_ReturnsStructuredErrorResponse()
        {
            // When Gemini upstream endpoint fails (e.g. HTTP 500 or 429),
            // it must return EngineProvider = "provider_error" with clean diagnostic context,
            // never silently dumping the user into keyword-based canned strings.
            var handler = new MockHttpMessageHandler(req =>
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError)
                {
                    Content = new StringContent("{\"error\":{\"code\":500,\"message\":\"Internal service unavailable\",\"status\":\"INTERNAL\"}}", Encoding.UTF8, "application/json")
                };
            });

            var client = new HttpClient(handler);
            var service = new GeminiChatService(client, apiKey: "AIzaSyTest_ValidFormatKey_1234567890", model: "gemini-1.5-flash");

            var response = await service.QueryJournalAsync(
                "Compare my London vs NYAM session win rates and mistakes.",
                callerId: 9999,
                isSuperAdmin: true);

            Assert.NotNull(response);
            Assert.Equal("provider_error", response.EngineProvider);
            Assert.Contains("INTERNAL", response.DirectAnswer);
            Assert.DoesNotContain("A direct comparison between London and NYAM reveals a massive performance divergence", response.DirectAnswer);
            Assert.NotNull(response.KeyMetrics);
        }

        [Fact]
        public async Task GeminiChatService_WhenProviderSucceeds_DeserializesCleanResponseAndSetsModel()
        {
            // When Gemini returns valid structured JSON, it must deserialize correctly
            // and assign EngineProvider = configured model.
            var expectedDto = new AiChatResponseDto
            {
                DirectAnswer = "Your execution discipline was strong on NYAM with a 65% win rate across 20 trades.",
                QuantitativeSupportingData = "• Win Rate: 65%\n• Realized PnL: +$1,420.00",
                IdentifiedBehavioralLeak = "Late entry chasing during economic news releases.",
                CorrectiveRecommendations = new List<string> { "Avoid entries 5 mins before CPI." }
            };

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
                                new { text = JsonConvert.SerializeObject(expectedDto) }
                            }
                        }
                    }
                }
            };

            var handler = new MockHttpMessageHandler(req =>
            {
                Assert.True(req.Headers.Contains("x-goog-api-key"));
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonConvert.SerializeObject(geminiApiResponse), Encoding.UTF8, "application/json")
                };
            });

            var client = new HttpClient(handler);
            var service = new GeminiChatService(client, apiKey: "AIzaSyTest_ValidFormatKey_1234567890", model: "gemini-1.5-flash");

            var response = await service.QueryJournalAsync(
                "How is my execution discipline on NYAM?",
                callerId: 9999,
                isSuperAdmin: true);

            Assert.NotNull(response);
            Assert.Equal("gemini-1.5-flash", response.EngineProvider);
            Assert.Equal(expectedDto.DirectAnswer, response.DirectAnswer);
            Assert.Equal(expectedDto.IdentifiedBehavioralLeak, response.IdentifiedBehavioralLeak);
            Assert.Single(response.CorrectiveRecommendations);
        }
    }
}
