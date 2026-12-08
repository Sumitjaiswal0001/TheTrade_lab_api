using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class DailyReportSchedulerReliabilityTests
    {
        public static string BuildReportId(int staffLoginId, int? tradingAccountId, DateTime targetDate, string timezone)
        {
            string tzKey = string.IsNullOrWhiteSpace(timezone) ? "UTC" : timezone.Trim().ToUpperInvariant().Replace(" ", "").Replace("/", "_");
            if (tzKey.Length > 8) tzKey = tzKey.Substring(0, 8);
            return $"EOD-{staffLoginId}-{tradingAccountId ?? 0}-{targetDate:yyyyMMdd}-{tzKey}";
        }

        [Fact]
        public void BuildReportId_SameParameters_ProducesIdenticalIdempotentKey()
        {
            var date = new DateTime(2026, 11, 20);
            string id1 = BuildReportId(5, 8, date, "UTC");
            string id2 = BuildReportId(5, 8, date, "UTC");

            Assert.Equal("EOD-5-8-20261120-UTC", id1);
            Assert.Equal(id1, id2);
        }

        [Fact]
        public void BuildReportId_DifferentTradingAccountsSameUserAndDate_ProducesDistinctKeys()
        {
            var date = new DateTime(2026, 11, 20);
            // User 5 has Account 8 (MT5) and Account 9 (Delta Exchange)
            string idAccount8 = BuildReportId(5, 8, date, "UTC");
            string idAccount9 = BuildReportId(5, 9, date, "UTC");

            Assert.NotEqual(idAccount8, idAccount9);
            Assert.Equal("EOD-5-8-20261120-UTC", idAccount8);
            Assert.Equal("EOD-5-9-20261120-UTC", idAccount9);
        }

        [Fact]
        public void BuildReportId_DifferentTimezones_ProducesDistinctKeys()
        {
            var date = new DateTime(2026, 11, 20);
            string idUtc = BuildReportId(5, 8, date, "UTC");
            string idIst = BuildReportId(5, 8, date, "IST");

            Assert.NotEqual(idUtc, idIst);
            Assert.Contains("UTC", idUtc);
            Assert.Contains("IST", idIst);
        }

        [Fact]
        public void BuildReportId_LengthWithinDatabaseConstraint()
        {
            // ReportId in dbo.DailyPerformanceReport is NVARCHAR(64)
            var date = new DateTime(2026, 11, 20);
            string longTz = "America/Argentina/ComodRivadavia";
            string id = BuildReportId(123456, 789012, date, longTz);

            Assert.True(id.Length <= 64, $"ReportId length {id.Length} exceeds 64 characters");
        }

        [Fact]
        public void MissedReportRecovery_IdentifiesMissingDatesWithin7DayWindow()
        {
            var today = new DateTime(2026, 11, 22).Date;
            var yesterday = today.AddDays(-1);

            // Active trades on: 3 days ago, 5 days ago, and 10 days ago (outside 7d window)
            var tradeDates = new List<DateTime>
            {
                today.AddDays(-3),
                today.AddDays(-5),
                today.AddDays(-10) // Should be excluded by 7d filter
            };

            var existingReportDates = new HashSet<DateTime>
            {
                today,
                yesterday,
                today.AddDays(-5) // 5 days ago already has a report
            };

            // Detect missed dates in 7-day window
            var missedDates = tradeDates
                .Where(d => d >= today.AddDays(-7) && !existingReportDates.Contains(d))
                .ToList();

            Assert.Single(missedDates);
            Assert.Equal(today.AddDays(-3), missedDates[0]);
        }
    }
}
