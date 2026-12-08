using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Data.SqlClient;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using Newtonsoft.Json;
using ProjectAPI.Security;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/drawings")]
    public class ChartDrawingController : ApiController
    {
        private static string GetSqlConnectionString()
        {
            var cs = ConfigurationManager.ConnectionStrings["MyTradeLabConnection"];
            if (cs != null && !string.IsNullOrWhiteSpace(cs.ConnectionString))
            {
                return cs.ConnectionString;
            }
            return @"data source=.\SQLEXPRESS01;initial catalog=MyTradeLab;integrated security=True;trustservercertificate=True;";
        }

        public class ChartDrawingDto
        {
            [JsonProperty("id")]
            public string Id { get; set; }

            [JsonProperty("symbol")]
            public string Symbol { get; set; }

            [JsonProperty("timeframe")]
            public string Timeframe { get; set; }

            [JsonProperty("type")]
            public string Type { get; set; }

            [JsonProperty("anchors")]
            public object Anchors { get; set; }

            [JsonProperty("style")]
            public object Style { get; set; }

            [JsonProperty("text")]
            public string Text { get; set; }

            [JsonProperty("isLocked")]
            public bool IsLocked { get; set; }
        }

        public class SaveDrawingsBatchDto
        {
            [JsonProperty("symbol")]
            public string Symbol { get; set; }

            [JsonProperty("timeframe")]
            public string Timeframe { get; set; }

            [JsonProperty("drawings")]
            public List<ChartDrawingDto> Drawings { get; set; }
        }

        [HttpGet]
        [Route("")]
        [JwtAuthentication]
        public HttpResponseMessage GetDrawings(string symbol = "XAUUSD", string timeframe = "M15")
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                string cleanSymbol = (symbol ?? "XAUUSD").Replace("/", "").Replace(":", "").Trim().ToUpperInvariant();
                var list = new List<ChartDrawingDto>();

                using (var conn = new SqlConnection(GetSqlConnectionString()))
                {
                    conn.Open();
                    string sql = @"
                        SELECT DrawingId, Symbol, Timeframe, DrawingType, PointsJson, StyleJson
                        FROM dbo.ChartDrawing
                        WHERE StaffLoginId = @CallerId AND Symbol = @Symbol
                        ORDER BY CreatedAtUtc ASC";

                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@CallerId", callerId);
                        cmd.Parameters.AddWithValue("@Symbol", cleanSymbol);

                        using (var reader = cmd.ExecuteReader())
                        {
                            while (reader.Read())
                            {
                                string dId = reader.GetString(0);
                                string sym = reader.GetString(1);
                                string tf = reader.IsDBNull(2) ? "M15" : reader.GetString(2);
                                string dType = reader.GetString(3);
                                string ptsJson = reader.GetString(4);
                                string stlJson = reader.GetString(5);

                                var anchors = JsonConvert.DeserializeObject(ptsJson);
                                var style = JsonConvert.DeserializeObject(stlJson);

                                list.Add(new ChartDrawingDto
                                {
                                    Id = dId,
                                    Symbol = sym,
                                    Timeframe = tf,
                                    Type = dType,
                                    Anchors = anchors,
                                    Style = style
                                });
                            }
                        }
                    }
                }

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    IsSuccess = true,
                    Symbol = cleanSymbol,
                    Count = list.Count,
                    Data = list
                });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { IsSuccess = false, Message = ex.Message });
            }
        }

        [HttpPost]
        [Route("save-batch")]
        [JwtAuthentication]
        public HttpResponseMessage SaveBatch([FromBody] SaveDrawingsBatchDto batch)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                if (batch == null || string.IsNullOrWhiteSpace(batch.Symbol))
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { IsSuccess = false, Message = "Symbol is required" });
                }

                string cleanSymbol = batch.Symbol.Replace("/", "").Replace(":", "").Trim().ToUpperInvariant();
                var drawings = batch.Drawings ?? new List<ChartDrawingDto>();

                using (var conn = new SqlConnection(GetSqlConnectionString()))
                {
                    conn.Open();
                    using (var tx = conn.BeginTransaction())
                    {
                        try
                        {
                            // 1. Delete previous drawings for this user and symbol
                            string delSql = "DELETE FROM dbo.ChartDrawing WHERE StaffLoginId = @CallerId AND Symbol = @Symbol";
                            using (var cmd = new SqlCommand(delSql, conn, tx))
                            {
                                cmd.Parameters.AddWithValue("@CallerId", callerId);
                                cmd.Parameters.AddWithValue("@Symbol", cleanSymbol);
                                cmd.ExecuteNonQuery();
                            }

                            // 2. Insert updated drawings
                            string insertSql = @"
                                INSERT INTO dbo.ChartDrawing
                                    (DrawingId, StaffLoginId, Symbol, Timeframe, DrawingType, PointsJson, StyleJson, CreatedAtUtc, UpdatedAtUtc)
                                VALUES
                                    (@DrawingId, @CallerId, @Symbol, @Timeframe, @DrawingType, @PointsJson, @StyleJson, SYSUTCDATETIME(), SYSUTCDATETIME());";

                            foreach (var d in drawings)
                            {
                                if (d == null || string.IsNullOrWhiteSpace(d.Id) || string.IsNullOrWhiteSpace(d.Type)) continue;

                                using (var cmd = new SqlCommand(insertSql, conn, tx))
                                {
                                    cmd.Parameters.AddWithValue("@DrawingId", d.Id);
                                    cmd.Parameters.AddWithValue("@CallerId", callerId);
                                    cmd.Parameters.AddWithValue("@Symbol", cleanSymbol);
                                    cmd.Parameters.AddWithValue("@Timeframe", d.Timeframe ?? batch.Timeframe ?? "M15");
                                    cmd.Parameters.AddWithValue("@DrawingType", d.Type);
                                    cmd.Parameters.AddWithValue("@PointsJson", JsonConvert.SerializeObject(d.Anchors ?? new object[0]));
                                    cmd.Parameters.AddWithValue("@StyleJson", JsonConvert.SerializeObject(d.Style ?? new { }));

                                    cmd.ExecuteNonQuery();
                                }
                            }

                            tx.Commit();

                            return Request.CreateResponse(HttpStatusCode.OK, new
                            {
                                IsSuccess = true,
                                Message = $"Saved {drawings.Count} drawings successfully for {cleanSymbol}",
                                SavedCount = drawings.Count
                            });
                        }
                        catch
                        {
                            tx.Rollback();
                            throw;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { IsSuccess = false, Message = ex.Message });
            }
        }

        [HttpDelete]
        [Route("clear")]
        [JwtAuthentication]
        public HttpResponseMessage ClearDrawings(string symbol)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                string cleanSymbol = (symbol ?? "XAUUSD").Replace("/", "").Replace(":", "").Trim().ToUpperInvariant();

                using (var conn = new SqlConnection(GetSqlConnectionString()))
                {
                    conn.Open();
                    string delSql = "DELETE FROM dbo.ChartDrawing WHERE StaffLoginId = @CallerId AND Symbol = @Symbol";
                    using (var cmd = new SqlCommand(delSql, conn))
                    {
                        cmd.Parameters.AddWithValue("@CallerId", callerId);
                        cmd.Parameters.AddWithValue("@Symbol", cleanSymbol);
                        int rows = cmd.ExecuteNonQuery();

                        return Request.CreateResponse(HttpStatusCode.OK, new
                        {
                            IsSuccess = true,
                            Message = $"Cleared {rows} drawings for {cleanSymbol}"
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { IsSuccess = false, Message = ex.Message });
            }
        }
    }
}
