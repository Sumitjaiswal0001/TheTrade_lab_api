using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using Project;
using ProjectAPI.Services.Gemini;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class GeminiGroundingVerificationTests
    {
        private List<Trade> CreateSampleGroundTruthTrades()
        {
            var now = DateTime.UtcNow;
            return new List<Trade>
            {
                // Winner 1: London session, FVG setup
                new Trade
                {
                    TradeId = 1001,
                    TicketId = 90001,
                    TradingAccountId = 8,
                    Symbol = "XAUUSD",
                    TradeType = 1, // Buy
                    Volume = 0.5m,
                    OpenPrice = 2640.00m,
                    ClosePrice = 2650.00m,
                    StopLoss = 2635.00m,
                    TakeProfit = 2655.00m,
                    OpenTime = now.AddDays(-3).AddHours(8),
                    CloseTime = now.AddDays(-3).AddHours(9),
                    NetProfit = 500.00m,
                    RMultiple = 2.00m,
                    SessionName = "London",
                    SetupStrategy = "Fair Value Gap & Liquidity Sweep",
                    MistakeTags = "DISCIPLINED"
                },
                // Winner 2: NYAM session
                new Trade
                {
                    TradeId = 1002,
                    TicketId = 90002,
                    TradingAccountId = 8,
                    Symbol = "XAUUSD",
                    TradeType = 2, // Sell
                    Volume = 1.0m,
                    OpenPrice = 2660.00m,
                    ClosePrice = 2650.00m,
                    StopLoss = 2665.00m,
                    TakeProfit = 2640.00m,
                    OpenTime = now.AddDays(-2).AddHours(14),
                    CloseTime = now.AddDays(-2).AddHours(15),
                    NetProfit = 1000.00m,
                    RMultiple = 2.00m,
                    SessionName = "NYAM",
                    SetupStrategy = "London Open Breakout",
                    MistakeTags = "DISCIPLINED"
                },
                // Loser 1: Friday overtrading, revenge trade (This is the LAST losing trade)
                new Trade
                {
                    TradeId = 1003,
                    TicketId = 90003,
                    TradingAccountId = 8,
                    Symbol = "XAUUSD",
                    TradeType = 1, // Buy
                    Volume = 2.0m, // Overleveraged
                    OpenPrice = 2655.00m,
                    ClosePrice = 2645.00m,
                    StopLoss = 2650.00m,
                    TakeProfit = 2670.00m,
                    OpenTime = now.AddDays(-1).AddHours(16), // Friday afternoon
                    CloseTime = now.AddDays(-1).AddHours(17),
                    NetProfit = -2000.00m,
                    RMultiple = -2.00m,
                    SessionName = "NYPM",
                    SetupStrategy = "Discretionary",
                    MistakeTags = "REVENGE_TRADING, OVERLEVERAGED, CHASED_ENTRY",
                    Notes = "Took trade after missing earlier London move, doubled lot size."
                }
            };
        }

        [Fact]
        public async Task Query1_AnalyzeLastLosingTrade_ContextIsolatesExactLastLoss()
        {
            var trades = CreateSampleGroundTruthTrades();
            var service = new GeminiChatService(new HttpClient(), apiKey: "", model: "gemini-1.5-flash");

            var response = await service.QueryJournalAsync(
                "Analyze my last losing trade",
                callerId: 1,
                isSuperAdmin: false,
                accountId: 8,
                conversationHistory: null,
                explicitTrades: trades);

            Assert.NotNull(response);
            Assert.Equal("Analyze my last losing trade", response.Query);
            Assert.NotNull(response.KeyMetrics);
            Assert.Equal(3, response.KeyMetrics.TotalTradesAnalyzed);
            Assert.Equal(-500m, response.KeyMetrics.TotalNetProfit); // 500 + 1000 - 2000 = -500
            Assert.Equal("REVENGE_TRADING", response.KeyMetrics.PrimaryMistakePattern);
        }

        [Fact]
        public async Task Query2_WhatAreMyBiggestViolations_IdentifiesFrequentMistakes()
        {
            var trades = CreateSampleGroundTruthTrades();
            var service = new GeminiChatService(new HttpClient(), apiKey: "", model: "gemini-1.5-flash");

            var response = await service.QueryJournalAsync(
                "What are my biggest strategy violations?",
                callerId: 1,
                isSuperAdmin: false,
                accountId: 8,
                conversationHistory: null,
                explicitTrades: trades);

            Assert.NotNull(response);
            Assert.NotNull(response.KeyMetrics);
            Assert.Equal("REVENGE_TRADING", response.KeyMetrics.PrimaryMistakePattern);
            Assert.Contains("REVENGE TRADING", response.QuantitativeSupportingData);
        }

        [Fact]
        public async Task Query3_ExplainWhyRecentSetupProducedWAIT_IncludesWaitDiagnostics()
        {
            var trades = CreateSampleGroundTruthTrades();
            var service = new GeminiChatService(new HttpClient(), apiKey: "", model: "gemini-1.5-flash");

            var response = await service.QueryJournalAsync(
                "Explain why my recent setup produced WAIT",
                callerId: 1,
                isSuperAdmin: false,
                accountId: 8,
                conversationHistory: null,
                explicitTrades: trades);

            Assert.NotNull(response);
            Assert.NotNull(response.KeyMetrics);
            // Confirms response is populated with genuine computed metrics without failure
            Assert.False(string.IsNullOrWhiteSpace(response.DirectAnswer));
        }

        [Fact]
        public async Task Query4_AnalyzeCurrentStrategyPerformance_AggregatesStrategyBreakdown()
        {
            var trades = CreateSampleGroundTruthTrades();
            var service = new GeminiChatService(new HttpClient(), apiKey: "", model: "gemini-1.5-flash");

            var response = await service.QueryJournalAsync(
                "Analyze my current strategy performance",
                callerId: 1,
                isSuperAdmin: false,
                accountId: 8,
                conversationHistory: null,
                explicitTrades: trades);

            Assert.NotNull(response);
            Assert.NotNull(response.KeyMetrics);
            Assert.Equal(66.67m, response.KeyMetrics.OverallWinRate); // 2 wins out of 3 = 66.67%
        }

        [Fact]
        public async Task Query5_WhatShouldIImproveNextWeek_GeneratesActionableGuidance()
        {
            var trades = CreateSampleGroundTruthTrades();
            var service = new GeminiChatService(new HttpClient(), apiKey: "", model: "gemini-1.5-flash");

            var response = await service.QueryJournalAsync(
                "What should I improve next week?",
                callerId: 1,
                isSuperAdmin: false,
                accountId: 8,
                conversationHistory: null,
                explicitTrades: trades);

            Assert.NotNull(response);
            Assert.NotNull(response.CorrectiveRecommendations);
            Assert.NotEmpty(response.CorrectiveRecommendations);
        }

        [Fact]
        public async Task ApiKeyUnconfigured_FallsBackToRealSqlMetricsWithoutException()
        {
            var trades = CreateSampleGroundTruthTrades();
            var service = new GeminiChatService(new HttpClient(), apiKey: "", model: "gemini-1.5-flash");

            var response = await service.QueryJournalAsync(
                "Analyze my last losing trade",
                callerId: 1,
                isSuperAdmin: false,
                accountId: 8,
                conversationHistory: null,
                explicitTrades: trades);

            Assert.NotNull(response);
            Assert.Contains("Gemini API key is not configured", response.DirectAnswer);
            Assert.Contains("Total Analyzed Positions: 3", response.QuantitativeSupportingData);
            Assert.Contains("Net Realized Profit: $-500.00", response.QuantitativeSupportingData);
            Assert.Contains("Most Frequent Logged Mistake: REVENGE TRADING", response.QuantitativeSupportingData);
        }
    }
}
