using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Project;
using ProjectAPI.Services.Mentor;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class AiTradeMentorServiceTests
    {
        [Fact]
        public async Task GeneratePeriodReportAsync_EmptyTradeHistory_ReturnsPreservationScore()
        {
            var service = new AiTradeMentorService();
            var report = await service.GeneratePeriodReportAsync(new List<Trade>(), DateTime.UtcNow.AddDays(-7), DateTime.UtcNow);

            Assert.Equal(100, report.DisciplineScore);
            Assert.Equal(0, report.TotalTrades);
            Assert.NotEmpty(report.Strengths);
        }

        [Fact]
        public async Task GeneratePeriodReportAsync_DetectsMissingStopLoss()
        {
            var service = new AiTradeMentorService();
            var trades = new List<Trade>
            {
                new Trade
                {
                    TradeId = 101,
                    Symbol = "XAUUSD",
                    Volume = 1.0m,
                    OpenTime = DateTime.UtcNow.AddHours(-2),
                    CloseTime = DateTime.UtcNow.AddHours(-1),
                    OpenPrice = 2700m,
                    ClosePrice = 2690m,
                    NetProfit = -1000m,
                    StopLoss = null // NO STOP LOSS
                }
            };

            var report = await service.GeneratePeriodReportAsync(trades, DateTime.UtcNow.AddDays(-1), DateTime.UtcNow);

            Assert.True(report.DisciplineScore < 85);
            Assert.Contains(report.Mistakes, m => m.Contains("UNPROTECTED_ORDERS"));
            Assert.Contains(report.BehavioralEvidence, e => e.Contains("#101"));
        }

        [Fact]
        public async Task GeneratePeriodReportAsync_DetectsRevengeTradingPattern()
        {
            var service = new AiTradeMentorService();
            var baseTime = DateTime.UtcNow.AddHours(-3);

            var trades = new List<Trade>
            {
                // First trade: Loss
                new Trade
                {
                    TradeId = 1,
                    Symbol = "XAUUSD",
                    Volume = 0.5m,
                    OpenTime = baseTime,
                    CloseTime = baseTime.AddMinutes(30),
                    NetProfit = -500m
                },
                // Second trade: Entered 5 minutes later with double volume
                new Trade
                {
                    TradeId = 2,
                    Symbol = "XAUUSD",
                    Volume = 1.0m, // Escalated sizing
                    OpenTime = baseTime.AddMinutes(35),
                    CloseTime = baseTime.AddMinutes(50),
                    NetProfit = -1200m
                }
            };

            var report = await service.GeneratePeriodReportAsync(trades, baseTime.AddHours(-1), DateTime.UtcNow);

            Assert.Contains(report.Mistakes, m => m.Contains("REVENGE_TRADING"));
        }

        [Fact]
        public async Task ComparePeriodsAsync_CorrectlyCalculatesDelta()
        {
            var service = new AiTradeMentorService();

            var current = new List<Trade>
            {
                new Trade { TradeId = 1, NetProfit = 500m },
                new Trade { TradeId = 2, NetProfit = 300m }
            };

            var prior = new List<Trade>
            {
                new Trade { TradeId = 3, NetProfit = 200m }
            };

            PeriodComparisonResult comp = await service.ComparePeriodsAsync(current, prior);

            Assert.Equal(800m, comp.CurrentNetProfit);
            Assert.Equal(200m, comp.PriorNetProfit);
            Assert.Equal(600m, comp.ProfitDelta);
            Assert.Equal("IMPROVING", comp.DisciplineTrend);
        }
    }
}
