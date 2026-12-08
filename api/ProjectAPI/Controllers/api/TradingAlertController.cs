using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using Newtonsoft.Json;
using ProjectAPI.Security;
using ProjectAPI.Services.Alerts;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/alerts")]
    public class TradingAlertController : ApiController
    {
        // Thread-safe in-memory cache isolated per StaffLoginId for low-latency tick evaluation
        private static readonly ConcurrentDictionary<int, ConcurrentDictionary<string, AlertDto>> UserAlerts = 
            new ConcurrentDictionary<int, ConcurrentDictionary<string, AlertDto>>();

        private static readonly ConcurrentDictionary<int, ConcurrentBag<AlertHistoryDto>> UserHistory = 
            new ConcurrentDictionary<int, ConcurrentBag<AlertHistoryDto>>();

        private static string GetSqlConnectionString()
        {
            var cs = ConfigurationManager.ConnectionStrings["MyTradeLabConnection"];
            if (cs != null && !string.IsNullOrWhiteSpace(cs.ConnectionString))
            {
                return cs.ConnectionString;
            }
            return @"data source=.\SQLEXPRESS01;initial catalog=MyTradeLab;integrated security=True;trustservercertificate=True;";
        }

        public class AlertDto
        {
            [JsonProperty("id")]
            public string Id { get; set; }

            [JsonProperty("symbol")]
            public string Symbol { get; set; }

            [JsonProperty("timeframe")]
            public string Timeframe { get; set; }

            [JsonProperty("alertType")]
            public string AlertType { get; set; } // PRICE, INDICATOR, SMC, STRATEGY

            [JsonProperty("condition")]
            public string Condition { get; set; } // CROSSING_ABOVE, CROSSING_BELOW, etc.

            [JsonProperty("targetValue")]
            public decimal TargetValue { get; set; }

            [JsonProperty("secondaryValue")]
            public decimal? SecondaryValue { get; set; }

            [JsonProperty("indicatorParam")]
            public int? IndicatorParam { get; set; }

            [JsonProperty("note")]
            public string Note { get; set; }

            [JsonProperty("isRecurring")]
            public bool IsRecurring { get; set; }

            [JsonProperty("evaluationMode")]
            public string EvaluationMode { get; set; } // INTRABAR or ON_CLOSE

            [JsonProperty("status")]
            public string Status { get; set; } // ACTIVE, TRIGGERED, EXPIRED, DISABLED

            [JsonProperty("createdAt")]
            public string CreatedAt { get; set; }

            [JsonProperty("triggeredAt")]
            public string TriggeredAt { get; set; }

            [JsonProperty("triggerPrice")]
            public decimal? TriggerPrice { get; set; }

            [JsonProperty("triggerEvidence")]
            public string TriggerEvidence { get; set; }

            [JsonProperty("soundEnabled")]
            public bool SoundEnabled { get; set; }

            [JsonProperty("browserNotification")]
            public bool BrowserNotification { get; set; }

            [JsonProperty("dataSource")]
            public string DataSource { get; set; }
        }

        public class AlertHistoryDto
        {
            [JsonProperty("id")]
            public string Id { get; set; }

            [JsonProperty("alert")]
            public AlertDto Alert { get; set; }

            [JsonProperty("triggeredAt")]
            public long TriggeredAt { get; set; }

            [JsonProperty("triggerPrice")]
            public decimal TriggerPrice { get; set; }

            [JsonProperty("evidence")]
            public string Evidence { get; set; }
        }

        public class EvaluatePriceRequest
        {
            [JsonProperty("symbol")]
            public string Symbol { get; set; }

            [JsonProperty("currentPrice")]
            public decimal CurrentPrice { get; set; }

            [JsonProperty("previousPrice")]
            public decimal? PreviousPrice { get; set; }
        }

        [HttpGet]
        [Route("")]
        [JwtAuthentication]
        public HttpResponseMessage GetAlerts()
        {
            try
            {
                int callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized access." });
                }

                var list = new List<AlertDto>();
                string connStr = GetSqlConnectionString();

                try
                {
                    using (var conn = new SqlConnection(connStr))
                    {
                        conn.Open();
                        string query = @"
                            SELECT AlertId, StaffLoginId, Symbol, Timeframe, AlertType, Condition, 
                                   TargetValue, SecondaryValue, IndicatorParam, Note, IsRecurring, 
                                   EvaluationMode, Status, CreatedAt, TriggeredAt, TriggerPrice, 
                                   TriggerEvidence, SoundEnabled, BrowserNotification, DataSource
                            FROM [dbo].[TradingAlert]
                            WHERE StaffLoginId = @StaffLoginId
                            ORDER BY CreatedAt DESC";

                        using (var cmd = new SqlCommand(query, conn))
                        {
                            cmd.Parameters.AddWithValue("@StaffLoginId", callerId);
                            using (var r = cmd.ExecuteReader())
                            {
                                while (r.Read())
                                {
                                    list.Add(new AlertDto
                                    {
                                        Id = r["AlertId"].ToString(),
                                        Symbol = r["Symbol"].ToString(),
                                        Timeframe = r["Timeframe"].ToString(),
                                        AlertType = r["AlertType"].ToString(),
                                        Condition = r["Condition"].ToString(),
                                        TargetValue = Convert.ToDecimal(r["TargetValue"]),
                                        SecondaryValue = r["SecondaryValue"] == DBNull.Value ? (decimal?)null : Convert.ToDecimal(r["SecondaryValue"]),
                                        IndicatorParam = r["IndicatorParam"] == DBNull.Value ? (int?)null : Convert.ToInt32(r["IndicatorParam"]),
                                        Note = r["Note"] == DBNull.Value ? "" : r["Note"].ToString(),
                                        IsRecurring = Convert.ToBoolean(r["IsRecurring"]),
                                        EvaluationMode = r["EvaluationMode"].ToString(),
                                        Status = r["Status"].ToString(),
                                        CreatedAt = r["CreatedAt"] == DBNull.Value ? DateTime.UtcNow.ToString("o") : Convert.ToDateTime(r["CreatedAt"]).ToString("o"),
                                        TriggeredAt = r["TriggeredAt"] == DBNull.Value ? null : Convert.ToDateTime(r["TriggeredAt"]).ToString("o"),
                                        TriggerPrice = r["TriggerPrice"] == DBNull.Value ? (decimal?)null : Convert.ToDecimal(r["TriggerPrice"]),
                                        TriggerEvidence = r["TriggerEvidence"] == DBNull.Value ? null : r["TriggerEvidence"].ToString(),
                                        SoundEnabled = Convert.ToBoolean(r["SoundEnabled"]),
                                        BrowserNotification = Convert.ToBoolean(r["BrowserNotification"]),
                                        DataSource = r["DataSource"] == DBNull.Value ? "Live Market Stream" : r["DataSource"].ToString()
                                    });
                                }
                            }
                        }
                    }

                    // Sync in-memory store
                    var store = GetUserAlertStore(callerId);
                    store.Clear();
                    foreach (var a in list)
                    {
                        store[a.Id] = a;
                    }
                }
                catch (Exception sqlEx)
                {
                    // Fallback to in-memory store if DB query encounters transient error
                    System.Diagnostics.Trace.TraceWarning("SQL error reading alerts, falling back to cache: " + sqlEx.Message);
                    list = GetUserAlertStore(callerId).Values.OrderByDescending(a => a.CreatedAt).ToList();
                }

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Alerts = list, Count = list.Count });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Success = false, Message = ex.Message });
            }
        }

        [HttpPost]
        [Route("")]
        [JwtAuthentication]
        public HttpResponseMessage CreateAlert([FromBody] AlertDto request)
        {
            try
            {
                int callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized access." });
                }

                if (request == null || string.IsNullOrWhiteSpace(request.Symbol))
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Symbol is required." });
                }

                request.Id = string.IsNullOrWhiteSpace(request.Id) 
                    ? "alert_" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + "_" + Guid.NewGuid().ToString("N").Substring(0, 5)
                    : request.Id;

                request.CreatedAt = string.IsNullOrWhiteSpace(request.CreatedAt)
                    ? DateTime.UtcNow.ToString("o")
                    : request.CreatedAt;

                request.Status = string.IsNullOrWhiteSpace(request.Status) ? "ACTIVE" : request.Status;

                // 1. Write to SQL Server
                string connStr = GetSqlConnectionString();
                try
                {
                    using (var conn = new SqlConnection(connStr))
                    {
                        conn.Open();
                        string query = @"
                            INSERT INTO [dbo].[TradingAlert]
                            (AlertId, StaffLoginId, Symbol, Timeframe, AlertType, Condition, TargetValue, 
                             SecondaryValue, IndicatorParam, Note, IsRecurring, EvaluationMode, Status, 
                             CreatedAt, SoundEnabled, BrowserNotification, DataSource)
                            VALUES
                            (@AlertId, @StaffLoginId, @Symbol, @Timeframe, @AlertType, @Condition, @TargetValue, 
                             @SecondaryValue, @IndicatorParam, @Note, @IsRecurring, @EvaluationMode, @Status, 
                             @CreatedAt, @SoundEnabled, @BrowserNotification, @DataSource)";

                        using (var cmd = new SqlCommand(query, conn))
                        {
                            cmd.Parameters.AddWithValue("@AlertId", request.Id);
                            cmd.Parameters.AddWithValue("@StaffLoginId", callerId);
                            cmd.Parameters.AddWithValue("@Symbol", request.Symbol);
                            cmd.Parameters.AddWithValue("@Timeframe", request.Timeframe ?? "15");
                            cmd.Parameters.AddWithValue("@AlertType", request.AlertType ?? "PRICE");
                            cmd.Parameters.AddWithValue("@Condition", request.Condition ?? "CROSSING_ABOVE");
                            cmd.Parameters.AddWithValue("@TargetValue", request.TargetValue);
                            cmd.Parameters.AddWithValue("@SecondaryValue", (object)request.SecondaryValue ?? DBNull.Value);
                            cmd.Parameters.AddWithValue("@IndicatorParam", (object)request.IndicatorParam ?? DBNull.Value);
                            cmd.Parameters.AddWithValue("@Note", (object)request.Note ?? DBNull.Value);
                            cmd.Parameters.AddWithValue("@IsRecurring", request.IsRecurring);
                            cmd.Parameters.AddWithValue("@EvaluationMode", request.EvaluationMode ?? "INTRABAR");
                            cmd.Parameters.AddWithValue("@Status", request.Status ?? "ACTIVE");
                            cmd.Parameters.AddWithValue("@CreatedAt", DateTime.UtcNow);
                            cmd.Parameters.AddWithValue("@SoundEnabled", request.SoundEnabled);
                            cmd.Parameters.AddWithValue("@BrowserNotification", request.BrowserNotification);
                            cmd.Parameters.AddWithValue("@DataSource", (object)request.DataSource ?? DBNull.Value);

                            cmd.ExecuteNonQuery();
                        }
                    }
                }
                catch (Exception sqlEx)
                {
                    System.Diagnostics.Trace.TraceWarning("SQL insert alert error: " + sqlEx.Message);
                }

                // 2. Sync in-memory store
                var store = GetUserAlertStore(callerId);
                store[request.Id] = request;

                return Request.CreateResponse(HttpStatusCode.Created, new { Success = true, Alert = request });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Success = false, Message = ex.Message });
            }
        }

        [HttpPut]
        [Route("{id}")]
        [JwtAuthentication]
        public HttpResponseMessage UpdateAlert(string id, [FromBody] AlertDto request)
        {
            try
            {
                int callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized access." });
                }

                request.Id = id;

                // 1. Update in SQL Server
                string connStr = GetSqlConnectionString();
                try
                {
                    using (var conn = new SqlConnection(connStr))
                    {
                        conn.Open();
                        string query = @"
                            UPDATE [dbo].[TradingAlert]
                            SET Symbol = @Symbol,
                                Timeframe = @Timeframe,
                                AlertType = @AlertType,
                                Condition = @Condition,
                                TargetValue = @TargetValue,
                                SecondaryValue = @SecondaryValue,
                                IndicatorParam = @IndicatorParam,
                                Note = @Note,
                                IsRecurring = @IsRecurring,
                                EvaluationMode = @EvaluationMode,
                                Status = @Status,
                                SoundEnabled = @SoundEnabled,
                                BrowserNotification = @BrowserNotification,
                                DataSource = @DataSource
                            WHERE AlertId = @AlertId AND StaffLoginId = @StaffLoginId";

                        using (var cmd = new SqlCommand(query, conn))
                        {
                            cmd.Parameters.AddWithValue("@AlertId", id);
                            cmd.Parameters.AddWithValue("@StaffLoginId", callerId);
                            cmd.Parameters.AddWithValue("@Symbol", request.Symbol);
                            cmd.Parameters.AddWithValue("@Timeframe", request.Timeframe ?? "15");
                            cmd.Parameters.AddWithValue("@AlertType", request.AlertType ?? "PRICE");
                            cmd.Parameters.AddWithValue("@Condition", request.Condition ?? "CROSSING_ABOVE");
                            cmd.Parameters.AddWithValue("@TargetValue", request.TargetValue);
                            cmd.Parameters.AddWithValue("@SecondaryValue", (object)request.SecondaryValue ?? DBNull.Value);
                            cmd.Parameters.AddWithValue("@IndicatorParam", (object)request.IndicatorParam ?? DBNull.Value);
                            cmd.Parameters.AddWithValue("@Note", (object)request.Note ?? DBNull.Value);
                            cmd.Parameters.AddWithValue("@IsRecurring", request.IsRecurring);
                            cmd.Parameters.AddWithValue("@EvaluationMode", request.EvaluationMode ?? "INTRABAR");
                            cmd.Parameters.AddWithValue("@Status", request.Status ?? "ACTIVE");
                            cmd.Parameters.AddWithValue("@SoundEnabled", request.SoundEnabled);
                            cmd.Parameters.AddWithValue("@BrowserNotification", request.BrowserNotification);
                            cmd.Parameters.AddWithValue("@DataSource", (object)request.DataSource ?? DBNull.Value);

                            cmd.ExecuteNonQuery();
                        }
                    }
                }
                catch (Exception sqlEx)
                {
                    System.Diagnostics.Trace.TraceWarning("SQL update alert error: " + sqlEx.Message);
                }

                // 2. Sync in-memory store
                var store = GetUserAlertStore(callerId);
                store[id] = request;

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Alert = request });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Success = false, Message = ex.Message });
            }
        }

        [HttpDelete]
        [Route("{id}")]
        [JwtAuthentication]
        public HttpResponseMessage DeleteAlert(string id)
        {
            try
            {
                int callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized access." });
                }

                // 1. Delete in SQL Server
                string connStr = GetSqlConnectionString();
                try
                {
                    using (var conn = new SqlConnection(connStr))
                    {
                        conn.Open();
                        string query = "DELETE FROM [dbo].[TradingAlert] WHERE AlertId = @AlertId AND StaffLoginId = @StaffLoginId";
                        using (var cmd = new SqlCommand(query, conn))
                        {
                            cmd.Parameters.AddWithValue("@AlertId", id);
                            cmd.Parameters.AddWithValue("@StaffLoginId", callerId);
                            cmd.ExecuteNonQuery();
                        }
                    }
                }
                catch (Exception sqlEx)
                {
                    System.Diagnostics.Trace.TraceWarning("SQL delete alert error: " + sqlEx.Message);
                }

                // 2. Remove from in-memory store
                var store = GetUserAlertStore(callerId);
                AlertDto removed;
                store.TryRemove(id, out removed);

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Message = "Alert deleted." });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Success = false, Message = ex.Message });
            }
        }

        [HttpPost]
        [Route("{id}/toggle")]
        [JwtAuthentication]
        public HttpResponseMessage ToggleAlert(string id)
        {
            try
            {
                int callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized access." });
                }

                var store = GetUserAlertStore(callerId);
                AlertDto alert;
                if (!store.TryGetValue(id, out alert))
                {
                    // Fallback to fetch from SQL
                    GetAlerts();
                    store.TryGetValue(id, out alert);
                }

                if (alert == null)
                {
                    return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Alert not found." });
                }

                alert.Status = alert.Status == "ACTIVE" ? "DISABLED" : "ACTIVE";
                store[id] = alert;

                // Update SQL status
                string connStr = GetSqlConnectionString();
                try
                {
                    using (var conn = new SqlConnection(connStr))
                    {
                        conn.Open();
                        string query = "UPDATE [dbo].[TradingAlert] SET Status = @Status WHERE AlertId = @AlertId AND StaffLoginId = @StaffLoginId";
                        using (var cmd = new SqlCommand(query, conn))
                        {
                            cmd.Parameters.AddWithValue("@Status", alert.Status);
                            cmd.Parameters.AddWithValue("@AlertId", id);
                            cmd.Parameters.AddWithValue("@StaffLoginId", callerId);
                            cmd.ExecuteNonQuery();
                        }
                    }
                }
                catch (Exception sqlEx)
                {
                    System.Diagnostics.Trace.TraceWarning("SQL toggle status error: " + sqlEx.Message);
                }

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Alert = alert });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Success = false, Message = ex.Message });
            }
        }

        [HttpGet]
        [Route("history")]
        [JwtAuthentication]
        public HttpResponseMessage GetHistory()
        {
            try
            {
                int callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized access." });
                }

                var list = new List<AlertHistoryDto>();
                string connStr = GetSqlConnectionString();

                try
                {
                    using (var conn = new SqlConnection(connStr))
                    {
                        conn.Open();
                        string query = @"
                            SELECT TOP 100 h.HistoryId, h.AlertId, h.StaffLoginId, h.TriggeredAt, h.TriggerPrice, h.Evidence,
                                   a.Symbol, a.Condition, a.TargetValue, a.AlertType, a.Timeframe, a.Note
                            FROM [dbo].[TradingAlertHistory] h
                            LEFT JOIN [dbo].[TradingAlert] a ON h.AlertId = a.AlertId
                            WHERE h.StaffLoginId = @StaffLoginId
                            ORDER BY h.TriggeredAt DESC";

                        using (var cmd = new SqlCommand(query, conn))
                        {
                            cmd.Parameters.AddWithValue("@StaffLoginId", callerId);
                            using (var r = cmd.ExecuteReader())
                            {
                                while (r.Read())
                                {
                                    var alert = new AlertDto
                                    {
                                        Id = r["AlertId"].ToString(),
                                        Symbol = r["Symbol"] == DBNull.Value ? "UNKNOWN" : r["Symbol"].ToString(),
                                        Condition = r["Condition"] == DBNull.Value ? "TRIGGERED" : r["Condition"].ToString(),
                                        TargetValue = r["TargetValue"] == DBNull.Value ? 0 : Convert.ToDecimal(r["TargetValue"]),
                                        AlertType = r["AlertType"] == DBNull.Value ? "PRICE" : r["AlertType"].ToString(),
                                        Timeframe = r["Timeframe"] == DBNull.Value ? "15" : r["Timeframe"].ToString(),
                                        Note = r["Note"] == DBNull.Value ? "" : r["Note"].ToString()
                                    };

                                    DateTime dt = Convert.ToDateTime(r["TriggeredAt"]);
                                    long epochMs = (long)(dt.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;

                                    list.Add(new AlertHistoryDto
                                    {
                                        Id = r["HistoryId"].ToString(),
                                        Alert = alert,
                                        TriggeredAt = epochMs,
                                        TriggerPrice = Convert.ToDecimal(r["TriggerPrice"]),
                                        Evidence = r["Evidence"].ToString()
                                    });
                                }
                            }
                        }
                    }
                }
                catch (Exception sqlEx)
                {
                    System.Diagnostics.Trace.TraceWarning("SQL read alert history error: " + sqlEx.Message);
                    list = GetUserHistoryStore(callerId).OrderByDescending(h => h.TriggeredAt).Take(100).ToList();
                }

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, History = list });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Success = false, Message = ex.Message });
            }
        }

        [HttpPost]
        [Route("history/clear")]
        [JwtAuthentication]
        public HttpResponseMessage ClearHistory()
        {
            try
            {
                int callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized access." });
                }

                string connStr = GetSqlConnectionString();
                try
                {
                    using (var conn = new SqlConnection(connStr))
                    {
                        conn.Open();
                        string query = "DELETE FROM [dbo].[TradingAlertHistory] WHERE StaffLoginId = @StaffLoginId";
                        using (var cmd = new SqlCommand(query, conn))
                        {
                            cmd.Parameters.AddWithValue("@StaffLoginId", callerId);
                            cmd.ExecuteNonQuery();
                        }
                    }
                }
                catch (Exception sqlEx)
                {
                    System.Diagnostics.Trace.TraceWarning("SQL clear alert history error: " + sqlEx.Message);
                }

                ConcurrentBag<AlertHistoryDto> ignored;
                UserHistory.TryRemove(callerId, out ignored);

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Message = "History cleared." });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Success = false, Message = ex.Message });
            }
        }

        [HttpPost]
        [Route("evaluate-price")]
        [JwtAuthentication]
        public HttpResponseMessage EvaluatePrice([FromBody] EvaluatePriceRequest req)
        {
            try
            {
                int callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized access." });
                }

                if (req == null || string.IsNullOrWhiteSpace(req.Symbol))
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Symbol and price are required." });
                }

                var store = GetUserAlertStore(callerId);
                if (store.IsEmpty)
                {
                    // Pre-warm cache from SQL
                    GetAlerts();
                }

                var triggered = new List<AlertHistoryDto>();
                string cleanSym = req.Symbol.Replace("BINANCE:", "").Replace("OANDA:", "").Replace("FX:", "").Replace("CURRENCYCOM:", "").ToUpperInvariant();

                string connStr = GetSqlConnectionString();

                foreach (var a in store.Values)
                {
                    if (a.Status != "ACTIVE") continue;
                    string aSym = a.Symbol.Replace("BINANCE:", "").Replace("OANDA:", "").Replace("FX:", "").Replace("CURRENCYCOM:", "").ToUpperInvariant();
                    if (aSym != cleanSym) continue;

                    decimal prev = req.PreviousPrice ?? req.CurrentPrice;
                    bool isHit = false;
                    string ev = "";

                    if (a.Condition == "CROSSING_ABOVE" && prev <= a.TargetValue && req.CurrentPrice > a.TargetValue)
                    {
                        isHit = true;
                        ev = $"Price crossed above target {a.TargetValue} (Previous: {prev}, Current: {req.CurrentPrice})";
                    }
                    else if (a.Condition == "CROSSING_BELOW" && prev >= a.TargetValue && req.CurrentPrice < a.TargetValue)
                    {
                        isHit = true;
                        ev = $"Price crossed below target {a.TargetValue} (Previous: {prev}, Current: {req.CurrentPrice})";
                    }
                    else if (a.Condition == "GREATER_THAN" && req.CurrentPrice > a.TargetValue)
                    {
                        isHit = true;
                        ev = $"Price exceeded {a.TargetValue} (Current: {req.CurrentPrice})";
                    }
                    else if (a.Condition == "LESS_THAN" && req.CurrentPrice < a.TargetValue)
                    {
                        isHit = true;
                        ev = $"Price fell below {a.TargetValue} (Current: {req.CurrentPrice})";
                    }

                    if (isHit)
                    {
                        a.Status = a.IsRecurring ? "ACTIVE" : "TRIGGERED";
                        a.TriggeredAt = DateTime.UtcNow.ToString("o");
                        a.TriggerPrice = req.CurrentPrice;
                        a.TriggerEvidence = ev;

                        var hItem = new AlertHistoryDto
                        {
                            Alert = a,
                            TriggeredAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                            TriggerPrice = req.CurrentPrice,
                            Evidence = ev
                        };
                        GetUserHistoryStore(callerId).Add(hItem);
                        triggered.Add(hItem);

                        // Persist trigger state & history to SQL
                        try
                        {
                            using (var conn = new SqlConnection(connStr))
                            {
                                conn.Open();
                                string updateSql = @"
                                    UPDATE [dbo].[TradingAlert]
                                    SET Status = @Status,
                                        TriggeredAt = SYSUTCDATETIME(),
                                        TriggerPrice = @TriggerPrice,
                                        TriggerEvidence = @TriggerEvidence
                                    WHERE AlertId = @AlertId AND StaffLoginId = @StaffLoginId;

                                    INSERT INTO [dbo].[TradingAlertHistory]
                                    (AlertId, StaffLoginId, TriggeredAt, TriggerPrice, Evidence)
                                    VALUES
                                    (@AlertId, @StaffLoginId, SYSUTCDATETIME(), @TriggerPrice, @Evidence);";

                                using (var cmd = new SqlCommand(updateSql, conn))
                                {
                                    cmd.Parameters.AddWithValue("@Status", a.Status);
                                    cmd.Parameters.AddWithValue("@TriggerPrice", req.CurrentPrice);
                                    cmd.Parameters.AddWithValue("@TriggerEvidence", ev);
                                    cmd.Parameters.AddWithValue("@AlertId", a.Id);
                                    cmd.Parameters.AddWithValue("@StaffLoginId", callerId);
                                    cmd.Parameters.AddWithValue("@Evidence", ev);
                                    cmd.ExecuteNonQuery();
                                }
                            }
                        }
                        catch (Exception sqlEx)
                        {
                            System.Diagnostics.Trace.TraceWarning("SQL trigger alert update error: " + sqlEx.Message);
                        }
                    }
                }

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, TriggeredCount = triggered.Count, Triggered = triggered });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Success = false, Message = ex.Message });
            }
        }

        [HttpPost]
        [Route("{id}/acknowledge")]
        [JwtAuthentication]
        public HttpResponseMessage AcknowledgeAlert(string id)
        {
            try
            {
                int callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized access." });
                }

                if (string.IsNullOrWhiteSpace(id))
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Alert ID is required." });
                }

                string connStr = GetSqlConnectionString();
                using (var conn = new SqlConnection(connStr))
                {
                    conn.Open();
                    string sql = @"
                        UPDATE dbo.TradingAlert
                        SET Status = 'ACKNOWLEDGED'
                        WHERE AlertId = @AlertId AND StaffLoginId = @StaffLoginId";

                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@AlertId", id);
                        cmd.Parameters.AddWithValue("@StaffLoginId", callerId);
                        cmd.ExecuteNonQuery();
                    }
                }

                var store = GetUserAlertStore(callerId);
                if (store.TryGetValue(id, out var alert))
                {
                    alert.Status = "ACKNOWLEDGED";
                }

                return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, AlertId = id, Status = "ACKNOWLEDGED", AcknowledgedAtUtc = DateTime.UtcNow });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Success = false, Message = ex.Message });
            }
        }

        private static ConcurrentDictionary<string, AlertDto> GetUserAlertStore(int staffLoginId)
        {
            return UserAlerts.GetOrAdd(staffLoginId, _ => new ConcurrentDictionary<string, AlertDto>());
        }

        private static ConcurrentBag<AlertHistoryDto> GetUserHistoryStore(int staffLoginId)
        {
            return UserHistory.GetOrAdd(staffLoginId, _ => new ConcurrentBag<AlertHistoryDto>());
        }
    }
}
