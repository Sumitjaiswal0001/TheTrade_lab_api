using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Data.SqlClient;
using System.Threading;
using Newtonsoft.Json;
using Project;

namespace ProjectAPI.Services.Reporting
{
    public class ScheduledSweepExecutionResult
    {
        public bool IsSuccess { get; set; }
        public string ExecutionId { get; set; }
        public DateTime StartedAtUtc { get; set; }
        public DateTime CompletedAtUtc { get; set; }
        public int UsersProcessed { get; set; }
        public int AccountsProcessed { get; set; }
        public int ReportsGenerated { get; set; }
        public int MissedReportsRecovered { get; set; }
        public List<string> Errors { get; set; } = new List<string>();
        public string LockStatus { get; set; }
    }

    /// <summary>
    /// Autonomous, Database-Backed Background Scheduler for Daily Performance & Strategy Compliance Reports.
    /// Features:
    /// 1. SQL Server Distributed Lock (sp_getapplock) across multiple IIS worker processes or web gardens.
    /// 2. Durable job tracking in dbo.ScheduledJobRun.
    /// 3. Idempotent per-account and per-timezone report keys: EOD-{staffId}-{accountId}-{yyyyMMdd}-{tzKey}.
    /// 4. Missed report recovery scanning previous 7 calendar days for un-reported trade closures.
    /// 5. Resilient error isolation per trading account.
    /// </summary>
    public static class DailyReportBackgroundScheduler
    {
        private static Timer _timer;
        private static bool _isInProcessRunning = false;
        private static readonly object _lock = new object();

        private static string GetSqlConnectionString()
        {
            var cs = ConfigurationManager.ConnectionStrings["MyTradeLabConnection"];
            if (cs != null && !string.IsNullOrWhiteSpace(cs.ConnectionString))
            {
                return cs.ConnectionString;
            }
            return @"data source=.\SQLEXPRESS01;initial catalog=MyTradeLab;integrated security=True;trustservercertificate=True;";
        }

        public static void Start()
        {
            lock (_lock)
            {
                if (_timer == null)
                {
                    // Check every 30 minutes, starting after 60 seconds
                    _timer = new Timer(OnTimerTick, null, TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(30));
                }
            }
        }

        public static void Stop()
        {
            lock (_lock)
            {
                if (_timer != null)
                {
                    _timer.Dispose();
                    _timer = null;
                }
            }
        }

        private static void OnTimerTick(object state)
        {
            try
            {
                ExecuteScheduledSweep();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError("DailyReportBackgroundScheduler OnTimerTick error: " + ex);
            }
        }

        public static ScheduledSweepExecutionResult ExecuteScheduledSweep()
        {
            var result = new ScheduledSweepExecutionResult
            {
                ExecutionId = Guid.NewGuid().ToString("N"),
                StartedAtUtc = DateTime.UtcNow
            };

            lock (_lock)
            {
                if (_isInProcessRunning)
                {
                    result.LockStatus = "IN_PROCESS_SKIPPED_ALREADY_RUNNING";
                    result.CompletedAtUtc = DateTime.UtcNow;
                    return result;
                }
                _isInProcessRunning = true;
            }

            try
            {
                string connStr = GetSqlConnectionString();
                using (var conn = new SqlConnection(connStr))
                {
                    conn.Open();

                    // 1. Ensure dbo.ScheduledJobRun table exists
                    EnsureScheduledJobRunTable(conn);

                    // 2. Acquire SQL Server distributed application lock (sp_getapplock)
                    // Prevents race conditions if multiple web garden workers or multiple instances are active.
                    using (var lockCmd = new SqlCommand(@"
                        DECLARE @lockResult INT;
                        EXEC @lockResult = sp_getapplock 
                            @Resource = 'MyTradeLab_DailyReport_Sweep_Lock', 
                            @LockMode = 'Exclusive', 
                            @LockOwner = 'Session', 
                            @LockTimeout = 0;
                        SELECT @lockResult;", conn))
                    {
                        int lockResult = Convert.ToInt32(lockCmd.ExecuteScalar());
                        if (lockResult < 0)
                        {
                            result.LockStatus = $"DISTRIBUTED_LOCK_ACQUIRED_BY_OTHER_INSTANCE (code {lockResult})";
                            result.IsSuccess = true;
                            result.CompletedAtUtc = DateTime.UtcNow;
                            return result;
                        }
                    }

                    result.LockStatus = "ACQUIRED_EXCLUSIVE";

                    try
                    {
                        // 3. Load active users and their connected trading accounts
                        var userAccounts = new List<(int StaffLoginId, int TradingAccountId, string Timezone)>();
                        string queryUsers = @"
                            SELECT DISTINCT u.StaffLoginId, ISNULL(a.TradingAccountId, 0) AS TradingAccountId, ISNULL(a.Currency, 'USD') AS Currency
                            FROM dbo.StaffLogin u
                            LEFT JOIN dbo.TradingAccount a ON a.CreatedBy = u.StaffLoginId AND (a.Status = 1 OR a.Status IS NULL)
                            WHERE u.IsActive = 1 OR u.IsActive IS NULL";

                        using (var cmd = new SqlCommand(queryUsers, conn))
                        using (var reader = cmd.ExecuteReader())
                        {
                            while (reader.Read())
                            {
                                int staffId = reader.GetInt32(0);
                                int accountId = reader.GetInt32(1);
                                userAccounts.Add((staffId, accountId, "UTC"));
                            }
                        }

                        var uniqueUsers = new HashSet<int>();
                        DateTime todayUtc = DateTime.UtcNow.Date;
                        DateTime yesterdayUtc = todayUtc.AddDays(-1);

                        // 4. For each user and account, generate EOD reports with idempotent keys
                        foreach (var item in userAccounts)
                        {
                            uniqueUsers.Add(item.StaffLoginId);
                            result.AccountsProcessed++;

                            int? acctParam = item.TradingAccountId > 0 ? (int?)item.TradingAccountId : null;

                            try
                            {
                                // Today and Yesterday
                                DailyPerformanceReportingService.Instance.GenerateDailyReport(item.StaffLoginId, todayUtc, acctParam, item.Timezone);
                                DailyPerformanceReportingService.Instance.GenerateDailyReport(item.StaffLoginId, yesterdayUtc, acctParam, item.Timezone);
                                result.ReportsGenerated += 2;

                                // 5. Missed Report Recovery: check previous 7 days of closed trades
                                if (acctParam.HasValue)
                                {
                                    string missedCheckSql = @"
                                        SELECT DISTINCT CAST(CloseTime AS DATE) AS TradeDate
                                        FROM dbo.Trade
                                        WHERE TradingAccountId = @AccountId
                                          AND CloseTime >= DATEADD(day, -7, SYSUTCDATETIME())
                                          AND ClosePrice IS NOT NULL";

                                    var tradeDates = new List<DateTime>();
                                    using (var missedCmd = new SqlCommand(missedCheckSql, conn))
                                    {
                                        missedCmd.Parameters.AddWithValue("@AccountId", acctParam.Value);
                                        using (var r = missedCmd.ExecuteReader())
                                        {
                                            while (r.Read())
                                            {
                                                tradeDates.Add(Convert.ToDateTime(r["TradeDate"]).Date);
                                            }
                                        }
                                    }

                                    foreach (var tDate in tradeDates)
                                    {
                                        if (tDate != todayUtc && tDate != yesterdayUtc)
                                        {
                                            DailyPerformanceReportingService.Instance.GenerateDailyReport(item.StaffLoginId, tDate, acctParam, item.Timezone);
                                            result.MissedReportsRecovered++;
                                        }
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                result.Errors.Add($"User {item.StaffLoginId} Account {item.TradingAccountId} error: {ex.Message}");
                            }
                        }

                        result.UsersProcessed = uniqueUsers.Count;
                        result.IsSuccess = result.Errors.Count == 0;
                        result.CompletedAtUtc = DateTime.UtcNow;

                        // 6. Record run in dbo.ScheduledJobRun
                        RecordJobRun(conn, result);
                    }
                    finally
                    {
                        // Release SQL distributed application lock
                        try
                        {
                            using (var releaseCmd = new SqlCommand(@"
                                EXEC sp_releaseapplock 
                                    @Resource = 'MyTradeLab_DailyReport_Sweep_Lock', 
                                    @LockOwner = 'Session';", conn))
                            {
                                releaseCmd.ExecuteNonQuery();
                            }
                        }
                        catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                result.IsSuccess = false;
                result.Errors.Add("Sweep fatal error: " + ex.Message);
                result.CompletedAtUtc = DateTime.UtcNow;
            }
            finally
            {
                lock (_lock)
                {
                    _isInProcessRunning = false;
                }
            }

            return result;
        }

        private static void EnsureScheduledJobRunTable(SqlConnection conn)
        {
            string ddl = @"
                IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'ScheduledJobRun')
                BEGIN
                    CREATE TABLE dbo.ScheduledJobRun (
                        JobName NVARCHAR(100) NOT NULL PRIMARY KEY,
                        LastRunUtc DATETIME2 NOT NULL,
                        LastStatus NVARCHAR(50) NOT NULL,
                        DetailsJson NVARCHAR(MAX) NULL
                    );
                END";

            using (var cmd = new SqlCommand(ddl, conn))
            {
                cmd.ExecuteNonQuery();
            }
        }

        private static void RecordJobRun(SqlConnection conn, ScheduledSweepExecutionResult result)
        {
            string sql = @"
                IF EXISTS (SELECT 1 FROM dbo.ScheduledJobRun WHERE JobName = 'DailyPerformanceReportSweep')
                BEGIN
                    UPDATE dbo.ScheduledJobRun
                    SET LastRunUtc = @Now,
                        LastStatus = @Status,
                        DetailsJson = @Details
                    WHERE JobName = 'DailyPerformanceReportSweep';
                END
                ELSE
                BEGIN
                    INSERT INTO dbo.ScheduledJobRun (JobName, LastRunUtc, LastStatus, DetailsJson)
                    VALUES ('DailyPerformanceReportSweep', @Now, @Status, @Details);
                END";

            using (var cmd = new SqlCommand(sql, conn))
            {
                cmd.Parameters.AddWithValue("@Now", result.CompletedAtUtc);
                cmd.Parameters.AddWithValue("@Status", result.IsSuccess ? "SUCCESS" : "WARNING");
                cmd.Parameters.AddWithValue("@Details", JsonConvert.SerializeObject(result));
                cmd.ExecuteNonQuery();
            }
        }
    }
}
