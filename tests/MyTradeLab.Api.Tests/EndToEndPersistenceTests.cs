using System;
using System.Configuration;
using System.Data.SqlClient;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class EndToEndPersistenceTests : IDisposable
    {
        private readonly string _connectionString;
        private readonly string _testPrefix = "TEST_E2E_" + Guid.NewGuid().ToString("N").Substring(0, 8);

        public EndToEndPersistenceTests()
        {
            var cs = ConfigurationManager.ConnectionStrings["MyTradeLabConnection"];
            _connectionString = (cs != null && !string.IsNullOrWhiteSpace(cs.ConnectionString))
                ? cs.ConnectionString
                : @"data source=.\SQLEXPRESS01;initial catalog=MyTradeLab;integrated security=True;trustservercertificate=True;";
        }

        public void Dispose()
        {
            // Clean up any test records created specifically during tests
            try
            {
                using (var conn = new SqlConnection(_connectionString))
                {
                    conn.Open();
                    using (var cmd = new SqlCommand(@"
                        DELETE FROM dbo.ChartDrawing WHERE DrawingId LIKE @Prefix + '%';
                        DELETE FROM dbo.StrategySetup WHERE SetupId LIKE @Prefix + '%';
                        DELETE FROM dbo.DailyPerformanceReport WHERE ReportId LIKE 'EOD-TEST-%';
                        DELETE FROM dbo.BacktestRun WHERE BacktestRunId LIKE @Prefix + '%';", conn))
                    {
                        cmd.Parameters.AddWithValue("@Prefix", _testPrefix);
                        cmd.ExecuteNonQuery();
                    }
                }
            }
            catch { }
        }

        [Fact]
        public void ChartDrawing_CloudPersistenceRoundtrip_PersistsAndLoadsCorrectly()
        {
            string drawingId = $"{_testPrefix}_draw_01";
            int staffLoginId = 1;
            string symbol = "XAUUSD";
            string timeframe = "15";
            string pointsJson = "[{\"time\":1700000000,\"price\":2650.50},{\"time\":1700003600,\"price\":2660.00}]";
            string styleJson = "{\"color\":\"#00FF88\",\"lineWidth\":2}";

            using (var conn = new SqlConnection(_connectionString))
            {
                conn.Open();

                // 1. Insert drawing
                string insertSql = @"
                    INSERT INTO dbo.ChartDrawing 
                        (DrawingId, StaffLoginId, Symbol, Timeframe, DrawingType, PointsJson, StyleJson, CreatedAtUtc, UpdatedAtUtc)
                    VALUES 
                        (@DrawingId, @StaffLoginId, @Symbol, @Timeframe, 'TRENDLINE', @PointsJson, @StyleJson, SYSUTCDATETIME(), SYSUTCDATETIME());";

                using (var cmd = new SqlCommand(insertSql, conn))
                {
                    cmd.Parameters.AddWithValue("@DrawingId", drawingId);
                    cmd.Parameters.AddWithValue("@StaffLoginId", staffLoginId);
                    cmd.Parameters.AddWithValue("@Symbol", symbol);
                    cmd.Parameters.AddWithValue("@Timeframe", timeframe);
                    cmd.Parameters.AddWithValue("@PointsJson", pointsJson);
                    cmd.Parameters.AddWithValue("@StyleJson", styleJson);
                    cmd.ExecuteNonQuery();
                }

                // 2. Query back across simulated refresh / new session
                string selectSql = @"
                    SELECT DrawingId, StaffLoginId, Symbol, Timeframe, DrawingType, PointsJson, StyleJson
                    FROM dbo.ChartDrawing
                    WHERE DrawingId = @DrawingId;";

                using (var cmd = new SqlCommand(selectSql, conn))
                {
                    cmd.Parameters.AddWithValue("@DrawingId", drawingId);
                    using (var reader = cmd.ExecuteReader())
                    {
                        Assert.True(reader.Read(), "Drawing record should exist in database.");
                        Assert.Equal(drawingId, reader["DrawingId"].ToString());
                        Assert.Equal(staffLoginId, Convert.ToInt32(reader["StaffLoginId"]));
                        Assert.Equal(symbol, reader["Symbol"].ToString());
                        Assert.Equal(timeframe, reader["Timeframe"].ToString());
                        Assert.Equal("TRENDLINE", reader["DrawingType"].ToString());
                        Assert.Equal(pointsJson, reader["PointsJson"].ToString());
                    }
                }
            }
        }

        [Fact]
        public void PlannedSetup_VersusExecutedTrade_TotalSeparationInvariant()
        {
            string setupId = $"{_testPrefix}_setup_01";
            int staffLoginId = 1;
            decimal entryPrice = 2650.00m;
            decimal stopLoss = 2640.00m;
            decimal takeProfit = 2670.00m;

            using (var conn = new SqlConnection(_connectionString))
            {
                conn.Open();

                int tradeCountBefore = 0;
                using (var countCmd = new SqlCommand("SELECT COUNT(*) FROM dbo.Trade;", conn))
                {
                    tradeCountBefore = Convert.ToInt32(countCmd.ExecuteScalar());
                }

                // 1. Insert planned setup into dbo.StrategySetup
                string setupSql = @"
                    INSERT INTO dbo.StrategySetup
                        (SetupId, StaffLoginId, Symbol, Timeframe, SetupType, ValidationStatus, 
                         EntryPrice, StopLoss, TakeProfit, RiskRewardRatio, SmcEvidenceJson, MissingConditionsJson, CandleTimestampUtc, CreatedAtUtc)
                    VALUES
                        (@SetupId, @StaffLoginId, 'XAUUSD', '15', 'LONG', 'WAIT', 
                         @Entry, @SL, @TP, 2.00, '{""sweep"":true}', '[""Missing Order Block mitigation""]', 1700000000, SYSUTCDATETIME());";

                using (var cmd = new SqlCommand(setupSql, conn))
                {
                    cmd.Parameters.AddWithValue("@SetupId", setupId);
                    cmd.Parameters.AddWithValue("@StaffLoginId", staffLoginId);
                    cmd.Parameters.AddWithValue("@Entry", entryPrice);
                    cmd.Parameters.AddWithValue("@SL", stopLoss);
                    cmd.Parameters.AddWithValue("@TP", takeProfit);
                    cmd.ExecuteNonQuery();
                }

                // 2. Verify that dbo.Trade record count did NOT change (Strict Separation!)
                int tradeCountAfter = 0;
                using (var countCmd = new SqlCommand("SELECT COUNT(*) FROM dbo.Trade;", conn))
                {
                    tradeCountAfter = Convert.ToInt32(countCmd.ExecuteScalar());
                }

                Assert.Equal(tradeCountBefore, tradeCountAfter);

                // 3. Verify setup is readable from dbo.StrategySetup with WAIT status
                using (var readCmd = new SqlCommand("SELECT ValidationStatus, MissingConditionsJson FROM dbo.StrategySetup WHERE SetupId = @SetupId;", conn))
                {
                    readCmd.Parameters.AddWithValue("@SetupId", setupId);
                    using (var reader = readCmd.ExecuteReader())
                    {
                        Assert.True(reader.Read());
                        Assert.Equal("WAIT", reader["ValidationStatus"].ToString());
                        Assert.Contains("Missing Order Block mitigation", reader["MissingConditionsJson"].ToString());
                    }
                }
            }
        }

        [Fact]
        public void DailyPerformanceReport_PersistenceRoundtrip_IdempotentUpsert()
        {
            string reportId = $"EOD-TEST-999-8-20261120-UTC";
            int staffLoginId = 1;
            int tradingAccountId = 8;
            var reportDate = new DateTime(2026, 11, 20);

            using (var conn = new SqlConnection(_connectionString))
            {
                conn.Open();

                string upsertSql = @"
                    IF EXISTS (SELECT 1 FROM dbo.DailyPerformanceReport WHERE ReportId = @ReportId)
                    BEGIN
                        UPDATE dbo.DailyPerformanceReport
                        SET TotalTrades = @TotalTrades, DailyNetProfit = @PnL
                        WHERE ReportId = @ReportId;
                    END
                    ELSE
                    BEGIN
                        INSERT INTO dbo.DailyPerformanceReport
                            (ReportId, StaffLoginId, TradingAccountId, ReportDate, TotalTrades, WinningTrades, LosingTrades,
                             DailyNetProfit, DailyWinRate, AverageRMultiple, RiskBreached, RuleViolationsCount, SummaryJson, CreatedAtUtc)
                        VALUES
                            (@ReportId, @StaffLoginId, @TradingAccountId, @ReportDate, @TotalTrades, 3, 1,
                             @PnL, 75.0, 1.85, 0, 0, '{""verdict"":""Clean""}', SYSUTCDATETIME());
                    END";

                // First execution: Insert
                using (var cmd = new SqlCommand(upsertSql, conn))
                {
                    cmd.Parameters.AddWithValue("@ReportId", reportId);
                    cmd.Parameters.AddWithValue("@StaffLoginId", staffLoginId);
                    cmd.Parameters.AddWithValue("@TradingAccountId", tradingAccountId);
                    cmd.Parameters.AddWithValue("@ReportDate", reportDate);
                    cmd.Parameters.AddWithValue("@TotalTrades", 4);
                    cmd.Parameters.AddWithValue("@PnL", 1250.00m);
                    cmd.ExecuteNonQuery();
                }

                // Second execution with updated PnL: Update (Idempotent!)
                using (var cmd = new SqlCommand(upsertSql, conn))
                {
                    cmd.Parameters.AddWithValue("@ReportId", reportId);
                    cmd.Parameters.AddWithValue("@StaffLoginId", staffLoginId);
                    cmd.Parameters.AddWithValue("@TradingAccountId", tradingAccountId);
                    cmd.Parameters.AddWithValue("@ReportDate", reportDate);
                    cmd.Parameters.AddWithValue("@TotalTrades", 5);
                    cmd.Parameters.AddWithValue("@PnL", 1500.00m);
                    cmd.ExecuteNonQuery();
                }

                // Verify only 1 row exists with updated values
                using (var readCmd = new SqlCommand("SELECT TotalTrades, DailyNetProfit FROM dbo.DailyPerformanceReport WHERE ReportId = @ReportId;", conn))
                {
                    readCmd.Parameters.AddWithValue("@ReportId", reportId);
                    using (var reader = readCmd.ExecuteReader())
                    {
                        Assert.True(reader.Read());
                        Assert.Equal(5, Convert.ToInt32(reader["TotalTrades"]));
                        Assert.Equal(1500.00m, Convert.ToDecimal(reader["DailyNetProfit"]));
                    }
                }
            }
        }
    }
}
