using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using Newtonsoft.Json;
using Project;

namespace ProjectAPI.Services.Reporting
{
    public class DailyReportSummaryDto
    {
        [JsonProperty("reportId")]
        public string ReportId { get; set; }

        [JsonProperty("staffLoginId")]
        public int StaffLoginId { get; set; }

        [JsonProperty("tradingAccountId")]
        public int? TradingAccountId { get; set; }

        [JsonProperty("reportDate")]
        public string ReportDate { get; set; }

        [JsonProperty("totalTrades")]
        public int TotalTrades { get; set; }

        [JsonProperty("winningTrades")]
        public int WinningTrades { get; set; }

        [JsonProperty("losingTrades")]
        public int LosingTrades { get; set; }

        [JsonProperty("dailyNetProfit")]
        public decimal DailyNetProfit { get; set; }

        [JsonProperty("dailyWinRate")]
        public decimal DailyWinRate { get; set; }

        [JsonProperty("averageRMultiple")]
        public decimal AverageRMultiple { get; set; }

        [JsonProperty("riskBreached")]
        public bool RiskBreached { get; set; }

        [JsonProperty("ruleViolationsCount")]
        public int RuleViolationsCount { get; set; }

        [JsonProperty("summary")]
        public object Summary { get; set; }

        [JsonProperty("createdAtUtc")]
        public DateTime CreatedAtUtc { get; set; }
    }

    public class DailyPerformanceReportingService
    {
        private static readonly Lazy<DailyPerformanceReportingService> _instance =
            new Lazy<DailyPerformanceReportingService>(() => new DailyPerformanceReportingService());

        public static DailyPerformanceReportingService Instance => _instance.Value;

        private static string GetSqlConnectionString()
        {
            var cs = ConfigurationManager.ConnectionStrings["MyTradeLabConnection"];
            if (cs != null && !string.IsNullOrWhiteSpace(cs.ConnectionString))
            {
                return cs.ConnectionString;
            }
            return @"data source=.\SQLEXPRESS01;initial catalog=MyTradeLab;integrated security=True;trustservercertificate=True;";
        }

        public DailyReportSummaryDto GenerateDailyReport(int staffLoginId, DateTime? date = null, int? tradingAccountId = null, string timezone = "UTC")
        {
            DateTime targetDate = date.HasValue ? date.Value.Date : DateTime.UtcNow.Date;
            string reportDateStr = targetDate.ToString("yyyy-MM-dd");

            int totalTrades = 0;
            int winningTrades = 0;
            int losingTrades = 0;
            decimal dailyNetProfit = 0m;
            decimal totalR = 0m;
            int rCount = 0;
            int ruleViolations = 0;
            var mistakeTagsFound = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            using (var conn = new SqlConnection(GetSqlConnectionString()))
            {
                conn.Open();

                // Fetch closed trades for the day
                string sql = @"
                    SELECT t.TradeId, t.Symbol, t.TradeType, t.Volume, t.OpenPrice, t.ClosePrice,
                           t.StopLoss, t.TakeProfit, t.NetProfit, t.RMultiple, t.MistakeTags
                    FROM dbo.Trade t
                    JOIN dbo.TradingAccount a ON t.TradingAccountId = a.TradingAccountId
                    WHERE a.CreatedBy = @StaffLoginId
                      AND t.Status != 0
                      AND ISNULL(t.IsIncomplete, 0) = 0
                      AND t.ClosePrice IS NOT NULL
                      AND t.CloseTime IS NOT NULL
                      AND CAST(t.CloseTime AS DATE) = @TargetDate"
                    + (tradingAccountId.HasValue && tradingAccountId.Value > 0 ? " AND t.TradingAccountId = @TradingAccountId" : "");

                using (var cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@StaffLoginId", staffLoginId);
                    cmd.Parameters.AddWithValue("@TargetDate", targetDate);
                    if (tradingAccountId.HasValue && tradingAccountId.Value > 0)
                        cmd.Parameters.AddWithValue("@TradingAccountId", tradingAccountId.Value);

                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            totalTrades++;
                            decimal netPnl = reader.IsDBNull(8) ? 0m : reader.GetDecimal(8);
                            dailyNetProfit += netPnl;

                            if (netPnl > 0) winningTrades++;
                            else if (netPnl < 0) losingTrades++;

                            if (!reader.IsDBNull(9))
                            {
                                totalR += reader.GetDecimal(9);
                                rCount++;
                            }

                            // Check violations (missing SL or recorded mistake tags)
                            bool hasSl = !reader.IsDBNull(6);
                            string mistakes = reader.IsDBNull(10) ? null : reader.GetString(10);

                            if (!hasSl || !string.IsNullOrWhiteSpace(mistakes))
                            {
                                ruleViolations++;
                                if (!string.IsNullOrWhiteSpace(mistakes))
                                {
                                    var tags = mistakes.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                                    foreach (var tag in tags) mistakeTagsFound.Add(tag.Trim());
                                }
                            }
                        }
                    }
                }

                decimal winRate = totalTrades > 0 ? Math.Round(((decimal)winningTrades / totalTrades) * 100m, 1) : 0m;
                decimal avgR = rCount > 0 ? Math.Round(totalR / rCount, 2) : 0m;
                bool riskBreached = dailyNetProfit < -500m; // Triggered if loss exceeds threshold

                var summaryObj = new
                {
                    TargetDate = reportDateStr,
                    TotalTrades = totalTrades,
                    WinningTrades = winningTrades,
                    LosingTrades = losingTrades,
                    DailyNetProfit = dailyNetProfit,
                    DailyWinRate = winRate,
                    AverageRMultiple = avgR,
                    RuleViolationsCount = ruleViolations,
                    MistakeTags = mistakeTagsFound.ToList(),
                    ExecutiveVerdict = riskBreached
                        ? "CRITICAL: Daily drawdown threshold breached. Trading was locked."
                        : (ruleViolations > 0 ? "Caution: Rule infractions detected. Review trade adherence." : "Clean execution: All discipline standards maintained.")
                };

                string tzKey = string.IsNullOrWhiteSpace(timezone) ? "UTC" : timezone.Trim().ToUpperInvariant().Replace(" ", "").Replace("/", "_");
                if (tzKey.Length > 8) tzKey = tzKey.Substring(0, 8);
                string reportId = $"EOD-{staffLoginId}-{tradingAccountId ?? 0}-{targetDate:yyyyMMdd}-{tzKey}";
                string summaryJson = JsonConvert.SerializeObject(summaryObj);

                // Upsert to dbo.DailyPerformanceReport
                string upsertSql = @"
                    IF EXISTS (SELECT 1 FROM dbo.DailyPerformanceReport WHERE ReportId = @ReportId)
                    BEGIN
                        UPDATE dbo.DailyPerformanceReport
                        SET TotalTrades = @TotalTrades,
                            WinningTrades = @WinningTrades,
                            LosingTrades = @LosingTrades,
                            DailyNetProfit = @DailyNetProfit,
                            DailyWinRate = @DailyWinRate,
                            AverageRMultiple = @AverageRMultiple,
                            RiskBreached = @RiskBreached,
                            RuleViolationsCount = @RuleViolationsCount,
                            SummaryJson = @SummaryJson
                        WHERE ReportId = @ReportId;
                    END
                    ELSE
                    BEGIN
                        INSERT INTO dbo.DailyPerformanceReport
                            (ReportId, StaffLoginId, TradingAccountId, ReportDate, TotalTrades, WinningTrades, LosingTrades,
                             DailyNetProfit, DailyWinRate, AverageRMultiple, RiskBreached, RuleViolationsCount, SummaryJson, CreatedAtUtc)
                        VALUES
                            (@ReportId, @StaffLoginId, @TradingAccountId, @TargetDate, @TotalTrades, @WinningTrades, @LosingTrades,
                             @DailyNetProfit, @DailyWinRate, @AverageRMultiple, @RiskBreached, @RuleViolationsCount, @SummaryJson, SYSUTCDATETIME());
                    END";

                using (var cmd = new SqlCommand(upsertSql, conn))
                {
                    cmd.Parameters.AddWithValue("@ReportId", reportId);
                    cmd.Parameters.AddWithValue("@StaffLoginId", staffLoginId);
                    cmd.Parameters.AddWithValue("@TradingAccountId", (object)tradingAccountId ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@TargetDate", targetDate);
                    cmd.Parameters.AddWithValue("@TotalTrades", totalTrades);
                    cmd.Parameters.AddWithValue("@WinningTrades", winningTrades);
                    cmd.Parameters.AddWithValue("@LosingTrades", losingTrades);
                    cmd.Parameters.AddWithValue("@DailyNetProfit", dailyNetProfit);
                    cmd.Parameters.AddWithValue("@DailyWinRate", winRate);
                    cmd.Parameters.AddWithValue("@AverageRMultiple", avgR);
                    cmd.Parameters.AddWithValue("@RiskBreached", riskBreached);
                    cmd.Parameters.AddWithValue("@RuleViolationsCount", ruleViolations);
                    cmd.Parameters.AddWithValue("@SummaryJson", summaryJson);

                    cmd.ExecuteNonQuery();
                }

                return new DailyReportSummaryDto
                {
                    ReportId = reportId,
                    StaffLoginId = staffLoginId,
                    TradingAccountId = tradingAccountId,
                    ReportDate = reportDateStr,
                    TotalTrades = totalTrades,
                    WinningTrades = winningTrades,
                    LosingTrades = losingTrades,
                    DailyNetProfit = dailyNetProfit,
                    DailyWinRate = winRate,
                    AverageRMultiple = avgR,
                    RiskBreached = riskBreached,
                    RuleViolationsCount = ruleViolations,
                    Summary = summaryObj,
                    CreatedAtUtc = DateTime.UtcNow
                };
            }
        }

        public List<DailyReportSummaryDto> GetDailyReports(int staffLoginId, int limit = 30)
        {
            var list = new List<DailyReportSummaryDto>();
            using (var conn = new SqlConnection(GetSqlConnectionString()))
            {
                conn.Open();
                string sql = @"
                    SELECT TOP (@Limit)
                        ReportId, StaffLoginId, TradingAccountId, ReportDate, TotalTrades, WinningTrades,
                        LosingTrades, DailyNetProfit, DailyWinRate, AverageRMultiple, RiskBreached,
                        RuleViolationsCount, SummaryJson, CreatedAtUtc
                    FROM dbo.DailyPerformanceReport
                    WHERE StaffLoginId = @StaffLoginId
                    ORDER BY ReportDate DESC";

                using (var cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@StaffLoginId", staffLoginId);
                    cmd.Parameters.AddWithValue("@Limit", limit > 0 ? limit : 30);

                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            string summaryJson = reader.IsDBNull(12) ? "{}" : reader.GetString(12);
                            list.Add(new DailyReportSummaryDto
                            {
                                ReportId = reader.GetString(0),
                                StaffLoginId = reader.GetInt32(1),
                                TradingAccountId = reader.IsDBNull(2) ? (int?)null : reader.GetInt32(2),
                                ReportDate = reader.GetDateTime(3).ToString("yyyy-MM-dd"),
                                TotalTrades = reader.GetInt32(4),
                                WinningTrades = reader.GetInt32(5),
                                LosingTrades = reader.GetInt32(6),
                                DailyNetProfit = reader.GetDecimal(7),
                                DailyWinRate = reader.GetDecimal(8),
                                AverageRMultiple = reader.GetDecimal(9),
                                RiskBreached = reader.GetBoolean(10),
                                RuleViolationsCount = reader.GetInt32(11),
                                Summary = JsonConvert.DeserializeObject(summaryJson),
                                CreatedAtUtc = reader.GetDateTime(13)
                            });
                        }
                    }
                }
            }
            return list;
        }
    }
}
