using System;
using ProjectAPI.Services.Reporting;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class DailyPerformanceReportingTests
    {
        [Fact]
        public void DailyPerformanceReportingService_SingletonInstance_IsNotNull()
        {
            var instance = DailyPerformanceReportingService.Instance;
            Assert.NotNull(instance);
        }

        [Fact]
        public void DailyReportSummaryDto_InitializesDefaultValues()
        {
            var dto = new DailyReportSummaryDto
            {
                ReportId = "EOD-1-20240101",
                StaffLoginId = 1,
                ReportDate = "2024-01-01",
                TotalTrades = 5,
                WinningTrades = 3,
                LosingTrades = 2,
                DailyNetProfit = 350.50m,
                DailyWinRate = 60.0m,
                AverageRMultiple = 1.85m,
                RiskBreached = false,
                RuleViolationsCount = 0
            };

            Assert.Equal("EOD-1-20240101", dto.ReportId);
            Assert.Equal(5, dto.TotalTrades);
            Assert.Equal(60.0m, dto.DailyWinRate);
            Assert.False(dto.RiskBreached);
            Assert.Equal(350.50m, dto.DailyNetProfit);
        }
    }
}
