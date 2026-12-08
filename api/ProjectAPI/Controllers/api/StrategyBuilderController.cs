using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using Newtonsoft.Json;
using Project;
using ProjectAPI.Models.Strategy;
using ProjectAPI.Security;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/strategy")]
    public class StrategyBuilderController : ApiController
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

        [HttpGet]
        [Route("list")]
        [JwtAuthentication]
        public HttpResponseMessage GetStrategyList()
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                var list = new List<LiquidityStrategyDto>();
                using (var conn = new SqlConnection(GetSqlConnectionString()))
                {
                    conn.Open();
                    string sql = @"
                        SELECT s.StrategyId, s.Name, s.Description, s.Timeframe, s.Status, 
                               s.CreatedBy, s.CreatedDate, s.UpdatedDate, s.ActiveVersionId,
                               s.MaxRiskPerTradePercent, s.TargetRMultiple,
                               v.VersionNumber, v.TargetSymbolsJson, v.PrimaryTimeframe, v.HigherTimeframe, v.DirectionBias,
                               v.StopLossRuleJson, v.TakeProfitRuleJson, v.SessionFilterJson, v.ConfluenceRequirementsJson,
                               (SELECT COUNT(1) FROM dbo.Trade t WHERE t.StrategyId = s.StrategyId) AS TradeCount
                        FROM dbo.Strategy s
                        LEFT JOIN dbo.StrategyVersion v ON s.ActiveVersionId = v.StrategyVersionId
                        WHERE s.Status != 3 AND (s.CreatedBy = @CallerId OR s.CreatedBy IS NULL OR s.CreatedBy = 1 OR @IsSuperAdmin = 1)
                        ORDER BY s.UpdatedDate DESC, s.CreatedDate DESC";

                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@CallerId", callerId);
                        cmd.Parameters.AddWithValue("@IsSuperAdmin", isSuperAdmin ? 1 : 0);

                        using (var reader = cmd.ExecuteReader())
                        {
                            while (reader.Read())
                            {
                                var dto = MapReaderToDto(reader);
                                list.Add(dto);
                            }
                        }
                    }
                }

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    IsSuccess = true,
                    Data = list,
                    Count = list.Count
                });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new
                {
                    IsSuccess = false,
                    Message = ex.Message
                });
            }
        }

        [HttpGet]
        [Route("{id:int}")]
        [JwtAuthentication]
        public HttpResponseMessage GetStrategyById(int id)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                using (var conn = new SqlConnection(GetSqlConnectionString()))
                {
                    conn.Open();
                    string sql = @"
                        SELECT s.StrategyId, s.Name, s.Description, s.Timeframe, s.Status, 
                               s.CreatedBy, s.CreatedDate, s.UpdatedDate, s.ActiveVersionId,
                               s.MaxRiskPerTradePercent, s.TargetRMultiple,
                               v.VersionNumber, v.TargetSymbolsJson, v.PrimaryTimeframe, v.HigherTimeframe, v.DirectionBias,
                               v.StopLossRuleJson, v.TakeProfitRuleJson, v.SessionFilterJson, v.ConfluenceRequirementsJson,
                               (SELECT COUNT(1) FROM dbo.Trade t WHERE t.StrategyId = s.StrategyId) AS TradeCount
                        FROM dbo.Strategy s
                        LEFT JOIN dbo.StrategyVersion v ON s.ActiveVersionId = v.StrategyVersionId
                        WHERE s.StrategyId = @Id AND s.Status != 3 AND (s.CreatedBy = @CallerId OR s.CreatedBy IS NULL OR s.CreatedBy = 1 OR @IsSuperAdmin = 1)";

                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@Id", id);
                        cmd.Parameters.AddWithValue("@CallerId", callerId);
                        cmd.Parameters.AddWithValue("@IsSuperAdmin", isSuperAdmin ? 1 : 0);

                        using (var reader = cmd.ExecuteReader())
                        {
                            if (reader.Read())
                            {
                                var dto = MapReaderToDto(reader);
                                return Request.CreateResponse(HttpStatusCode.OK, new { IsSuccess = true, Data = dto });
                            }
                        }
                    }
                }

                return Request.CreateResponse(HttpStatusCode.NotFound, new { IsSuccess = false, Message = "Strategy not found" });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { IsSuccess = false, Message = ex.Message });
            }
        }

        [HttpPost]
        [Route("save")]
        [JwtAuthentication]
        public HttpResponseMessage SaveStrategy([FromBody] object payload)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                string rawJson = ExtractJsonPayload(payload);
                var dto = JsonConvert.DeserializeObject<LiquidityStrategyDto>(rawJson);
                if (dto == null || string.IsNullOrWhiteSpace(dto.Name))
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { IsSuccess = false, Message = "Strategy name is required" });
                }

                using (var conn = new SqlConnection(GetSqlConnectionString()))
                {
                    conn.Open();
                    using (var tx = conn.BeginTransaction())
                    {
                        try
                        {
                            int strategyId = dto.StrategyId;
                            DateTime nowUtc = DateTime.UtcNow;

                            // 1. Insert or Update Strategy
                            if (strategyId <= 0)
                            {
                                string insertStratSql = @"
                                    INSERT INTO dbo.Strategy (Name, Description, Timeframe, Status, CreatedBy, CreatedDate, UpdatedDate, MaxRiskPerTradePercent, TargetRMultiple)
                                    VALUES (@Name, @Description, @Timeframe, @Status, @CreatedBy, @Now, @Now, @MaxRisk, @TargetRR);
                                    SELECT SCOPE_IDENTITY();";

                                using (var cmd = new SqlCommand(insertStratSql, conn, tx))
                                {
                                    cmd.Parameters.AddWithValue("@Name", dto.Name.Trim());
                                    cmd.Parameters.AddWithValue("@Description", (object)dto.Description ?? DBNull.Value);
                                    cmd.Parameters.AddWithValue("@Timeframe", dto.Timeframe ?? "M15");
                                    cmd.Parameters.AddWithValue("@Status", (byte)dto.Status);
                                    cmd.Parameters.AddWithValue("@CreatedBy", callerId);
                                    cmd.Parameters.AddWithValue("@Now", nowUtc);
                                    cmd.Parameters.AddWithValue("@MaxRisk", dto.Risk?.RiskPerTradePercent ?? 1.0m);
                                    cmd.Parameters.AddWithValue("@TargetRR", dto.Risk?.RiskRewardRatio ?? 2.0m);

                                    strategyId = Convert.ToInt32(cmd.ExecuteScalar());
                                    dto.StrategyId = strategyId;
                                }
                            }
                            else
                            {
                                string updateStratSql = @"
                                    UPDATE dbo.Strategy
                                    SET Name = @Name, Description = @Description, Timeframe = @Timeframe, Status = @Status,
                                        UpdatedBy = @UpdatedBy, UpdatedDate = @Now,
                                        MaxRiskPerTradePercent = @MaxRisk, TargetRMultiple = @TargetRR
                                    WHERE StrategyId = @StrategyId AND (CreatedBy = @UpdatedBy OR CreatedBy IS NULL);";

                                using (var cmd = new SqlCommand(updateStratSql, conn, tx))
                                {
                                    cmd.Parameters.AddWithValue("@Name", dto.Name.Trim());
                                    cmd.Parameters.AddWithValue("@Description", (object)dto.Description ?? DBNull.Value);
                                    cmd.Parameters.AddWithValue("@Timeframe", dto.Timeframe ?? "M15");
                                    cmd.Parameters.AddWithValue("@Status", (byte)dto.Status);
                                    cmd.Parameters.AddWithValue("@UpdatedBy", callerId);
                                    cmd.Parameters.AddWithValue("@Now", nowUtc);
                                    cmd.Parameters.AddWithValue("@MaxRisk", dto.Risk?.RiskPerTradePercent ?? 1.0m);
                                    cmd.Parameters.AddWithValue("@TargetRR", dto.Risk?.RiskRewardRatio ?? 2.0m);
                                    cmd.Parameters.AddWithValue("@StrategyId", strategyId);

                                    cmd.ExecuteNonQuery();
                                }
                            }

                            // 2. Insert new StrategyVersion
                            string symbolsJson = JsonConvert.SerializeObject(new[] { dto.Instrument ?? "XAUUSD" });
                            string sessionJson = JsonConvert.SerializeObject(dto.Sessions ?? new TradingSessionConfig());
                            string slRuleJson = JsonConvert.SerializeObject(dto.Risk ?? new StrategyRiskConfig());
                            string confluenceJson = JsonConvert.SerializeObject(new
                            {
                                orderBlocks = dto.OrderBlocks,
                                fairValueGaps = dto.FairValueGaps,
                                liquidity = dto.Liquidity,
                                marketStructure = dto.MarketStructure,
                                maxSpread = dto.MaxSpread,
                                minVolatilityAtr = dto.MinVolatilityAtr
                            });

                            int nextVersionNumber = 1;
                            string versionNumSql = "SELECT ISNULL(MAX(VersionNumber), 0) + 1 FROM dbo.StrategyVersion WHERE StrategyId = @StrategyId";
                            using (var cmd = new SqlCommand(versionNumSql, conn, tx))
                            {
                                cmd.Parameters.AddWithValue("@StrategyId", strategyId);
                                nextVersionNumber = Convert.ToInt32(cmd.ExecuteScalar());
                            }

                            string insertVerSql = @"
                                INSERT INTO dbo.StrategyVersion 
                                    (StrategyId, VersionNumber, LifecycleState, RuleSchemaVersion, TargetSymbolsJson, 
                                     PrimaryTimeframe, HigherTimeframe, DirectionBias, MaxRiskPerTradePercent, TargetRMultiple,
                                     StopLossRuleJson, TakeProfitRuleJson, SessionFilterJson, ConfluenceRequirementsJson,
                                     CreatedBy, CreatedAtUtc)
                                VALUES 
                                    (@StrategyId, @VersionNumber, 'ACTIVE', '2.0', @SymbolsJson,
                                     @PrimaryTimeframe, @HigherTimeframe, @DirectionBias, @MaxRisk, @TargetRR,
                                     @SlJson, @SlJson, @SessionJson, @ConfluenceJson,
                                     @CreatedBy, @Now);
                                SELECT SCOPE_IDENTITY();";

                            int versionId = 0;
                            using (var cmd = new SqlCommand(insertVerSql, conn, tx))
                            {
                                cmd.Parameters.AddWithValue("@StrategyId", strategyId);
                                cmd.Parameters.AddWithValue("@VersionNumber", nextVersionNumber);
                                cmd.Parameters.AddWithValue("@SymbolsJson", symbolsJson);
                                cmd.Parameters.AddWithValue("@PrimaryTimeframe", dto.Timeframe ?? "M15");
                                cmd.Parameters.AddWithValue("@HigherTimeframe", (object)dto.HigherTimeframe ?? DBNull.Value);
                                cmd.Parameters.AddWithValue("@DirectionBias", dto.Direction ?? "BOTH");
                                cmd.Parameters.AddWithValue("@MaxRisk", dto.Risk?.RiskPerTradePercent ?? 1.0m);
                                cmd.Parameters.AddWithValue("@TargetRR", dto.Risk?.RiskRewardRatio ?? 2.0m);
                                cmd.Parameters.AddWithValue("@SlJson", slRuleJson);
                                cmd.Parameters.AddWithValue("@SessionJson", sessionJson);
                                cmd.Parameters.AddWithValue("@ConfluenceJson", confluenceJson);
                                cmd.Parameters.AddWithValue("@CreatedBy", callerId);
                                cmd.Parameters.AddWithValue("@Now", nowUtc);

                                versionId = Convert.ToInt32(cmd.ExecuteScalar());
                            }

                            // Update active version pointer on Strategy
                            string updateActiveVerSql = "UPDATE dbo.Strategy SET ActiveVersionId = @VersionId WHERE StrategyId = @StrategyId";
                            using (var cmd = new SqlCommand(updateActiveVerSql, conn, tx))
                            {
                                cmd.Parameters.AddWithValue("@VersionId", versionId);
                                cmd.Parameters.AddWithValue("@StrategyId", strategyId);
                                cmd.ExecuteNonQuery();
                            }

                            // 3. Persist individual StrategyRule rows
                            InsertStrategyRules(conn, tx, versionId, dto);

                            tx.Commit();

                            dto.ActiveVersionId = versionId;
                            dto.VersionNumber = nextVersionNumber;
                            dto.UpdatedAtUtc = nowUtc;

                            return Request.CreateResponse(HttpStatusCode.OK, new
                            {
                                IsSuccess = true,
                                Message = "Strategy saved successfully",
                                Data = dto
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

        [HttpPost]
        [Route("{id:int}/duplicate")]
        [JwtAuthentication]
        public HttpResponseMessage DuplicateStrategy(int id)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                // 1. Fetch original strategy
                LiquidityStrategyDto original = null;
                using (var conn = new SqlConnection(GetSqlConnectionString()))
                {
                    conn.Open();
                    string sql = @"
                        SELECT s.StrategyId, s.Name, s.Description, s.Timeframe, s.Status, 
                               s.CreatedBy, s.CreatedDate, s.UpdatedDate, s.ActiveVersionId,
                               s.MaxRiskPerTradePercent, s.TargetRMultiple,
                               v.VersionNumber, v.TargetSymbolsJson, v.PrimaryTimeframe, v.HigherTimeframe, v.DirectionBias,
                               v.StopLossRuleJson, v.TakeProfitRuleJson, v.SessionFilterJson, v.ConfluenceRequirementsJson,
                               0 AS TradeCount
                        FROM dbo.Strategy s
                        LEFT JOIN dbo.StrategyVersion v ON s.ActiveVersionId = v.StrategyVersionId
                        WHERE s.StrategyId = @Id AND s.Status != 3";

                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@Id", id);
                        using (var reader = cmd.ExecuteReader())
                        {
                            if (reader.Read())
                            {
                                original = MapReaderToDto(reader);
                            }
                        }
                    }
                }

                if (original == null)
                {
                    return Request.CreateResponse(HttpStatusCode.NotFound, new { IsSuccess = false, Message = "Strategy not found" });
                }

                // 2. Clone as new strategy with "(Copy)" suffix
                original.StrategyId = 0;
                original.ActiveVersionId = null;
                original.Name = $"{original.Name} (Copy)";
                original.CreatedAtUtc = DateTime.UtcNow;
                original.UpdatedAtUtc = null;

                return SaveStrategy(original);
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { IsSuccess = false, Message = ex.Message });
            }
        }

        [HttpPost]
        [Route("{id:int}/toggle-active")]
        [JwtAuthentication]
        public HttpResponseMessage ToggleStrategyActive(int id)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                using (var conn = new SqlConnection(GetSqlConnectionString()))
                {
                    conn.Open();
                    string sql = @"
                        UPDATE dbo.Strategy
                        SET Status = CASE WHEN Status = 1 THEN 2 ELSE 1 END,
                            UpdatedBy = @CallerId, UpdatedDate = SYSUTCDATETIME()
                        WHERE StrategyId = @Id AND (CreatedBy = @CallerId OR CreatedBy IS NULL);
                        SELECT Status FROM dbo.Strategy WHERE StrategyId = @Id;";

                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@Id", id);
                        cmd.Parameters.AddWithValue("@CallerId", callerId);
                        var newStatusObj = cmd.ExecuteScalar();
                        if (newStatusObj != null)
                        {
                            int newStatus = Convert.ToInt32(newStatusObj);
                            return Request.CreateResponse(HttpStatusCode.OK, new
                            {
                                IsSuccess = true,
                                Status = newStatus,
                                Message = newStatus == 1 ? "Strategy activated" : "Strategy deactivated"
                            });
                        }
                    }
                }

                return Request.CreateResponse(HttpStatusCode.NotFound, new { IsSuccess = false, Message = "Strategy not found" });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { IsSuccess = false, Message = ex.Message });
            }
        }

        [HttpDelete]
        [Route("{id:int}")]
        [JwtAuthentication]
        public HttpResponseMessage DeleteStrategy(int id)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                using (var conn = new SqlConnection(GetSqlConnectionString()))
                {
                    conn.Open();
                    // Mark as Archived (Status = 3) to preserve historical trade linkages
                    string sql = @"
                        UPDATE dbo.Strategy
                        SET Status = 3, UpdatedBy = @CallerId, UpdatedDate = SYSUTCDATETIME()
                        WHERE StrategyId = @Id AND (CreatedBy = @CallerId OR CreatedBy IS NULL);";

                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@Id", id);
                        cmd.Parameters.AddWithValue("@CallerId", callerId);
                        int affected = cmd.ExecuteNonQuery();
                        if (affected > 0)
                        {
                            return Request.CreateResponse(HttpStatusCode.OK, new { IsSuccess = true, Message = "Strategy archived successfully" });
                        }
                    }
                }

                return Request.CreateResponse(HttpStatusCode.NotFound, new { IsSuccess = false, Message = "Strategy not found" });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { IsSuccess = false, Message = ex.Message });
            }
        }

        [HttpPost]
        [Route("validate-live")]
        [JwtAuthentication]
        public HttpResponseMessage ValidateLiveStrategy([FromBody] ValidateLiveStrategyRequestDto request)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                if (request == null)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { IsSuccess = false, Message = "Request payload is required" });
                }

                LiquidityStrategyDto strategy = request.Strategy;
                if (strategy == null && request.StrategyId > 0)
                {
                    // Fetch strategy from database
                    var getRes = GetStrategyById(request.StrategyId);
                    if (getRes.StatusCode == HttpStatusCode.OK)
                    {
                        var content = getRes.Content.ReadAsStringAsync().Result;
                        dynamic dynObj = JsonConvert.DeserializeObject(content);
                        if (dynObj != null && dynObj.Data != null)
                        {
                            strategy = JsonConvert.DeserializeObject<LiquidityStrategyDto>(dynObj.Data.ToString());
                        }
                    }
                }

                if (strategy == null)
                {
                    strategy = new LiquidityStrategyDto
                    {
                        Instrument = request.Symbol ?? "XAUUSD",
                        Timeframe = request.Timeframe ?? "M15"
                    };
                }

                string symbol = (request.Symbol ?? strategy.Instrument ?? "XAUUSD").Trim().ToUpperInvariant();
                string timeframe = (request.Timeframe ?? strategy.Timeframe ?? "M15").Trim().ToUpperInvariant();

                var candles = request.Candles;
                if (candles == null || candles.Count == 0)
                {
                    candles = LoadCandlesFromDatabase(symbol, timeframe, 300);
                }

                decimal equity = request.AccountEquity.HasValue && request.AccountEquity.Value > 0 ? request.AccountEquity.Value : 10000m;

                // Run deterministic StrategyValidationService
                var verdict = ProjectAPI.Services.MarketStructure.StrategyValidationService.Instance.ValidateStrategy(
                    candles,
                    strategy,
                    null,
                    equity,
                    request.LiveBid,
                    request.LiveAsk
                );

                // Record setup in database if detected / validated / confirmed
                RecordSetupInDatabase(callerId, strategy.StrategyId, symbol, timeframe, verdict, candles);

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    IsSuccess = true,
                    Data = verdict
                });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { IsSuccess = false, Message = ex.Message });
            }
        }

        // =========================================================================
        // HELPER METHODS
        // =========================================================================

        private static LiquidityStrategyDto MapReaderToDto(SqlDataReader reader)
        {
            var dto = new LiquidityStrategyDto
            {
                StrategyId = reader.GetInt32(reader.GetOrdinal("StrategyId")),
                Name = reader.GetString(reader.GetOrdinal("Name")),
                Description = reader.IsDBNull(reader.GetOrdinal("Description")) ? null : reader.GetString(reader.GetOrdinal("Description")),
                Timeframe = reader.IsDBNull(reader.GetOrdinal("Timeframe")) ? "M15" : reader.GetString(reader.GetOrdinal("Timeframe")),
                Status = reader.GetByte(reader.GetOrdinal("Status")),
                ActiveVersionId = reader.IsDBNull(reader.GetOrdinal("ActiveVersionId")) ? (int?)null : reader.GetInt32(reader.GetOrdinal("ActiveVersionId")),
                CreatedAtUtc = reader.GetDateTime(reader.GetOrdinal("CreatedDate")),
                UpdatedAtUtc = reader.IsDBNull(reader.GetOrdinal("UpdatedDate")) ? (DateTime?)null : reader.GetDateTime(reader.GetOrdinal("UpdatedDate")),
                TradeCount = reader.GetInt32(reader.GetOrdinal("TradeCount"))
            };

            if (!reader.IsDBNull(reader.GetOrdinal("VersionNumber")))
            {
                dto.VersionNumber = reader.GetInt32(reader.GetOrdinal("VersionNumber"));
            }

            if (!reader.IsDBNull(reader.GetOrdinal("TargetSymbolsJson")))
            {
                var syms = JsonConvert.DeserializeObject<List<string>>(reader.GetString(reader.GetOrdinal("TargetSymbolsJson")));
                if (syms != null && syms.Count > 0) dto.Instrument = syms[0];
            }

            if (!reader.IsDBNull(reader.GetOrdinal("HigherTimeframe")))
            {
                dto.HigherTimeframe = reader.GetString(reader.GetOrdinal("HigherTimeframe"));
            }

            if (!reader.IsDBNull(reader.GetOrdinal("DirectionBias")))
            {
                dto.Direction = reader.GetString(reader.GetOrdinal("DirectionBias"));
            }

            if (!reader.IsDBNull(reader.GetOrdinal("SessionFilterJson")))
            {
                try
                {
                    dto.Sessions = JsonConvert.DeserializeObject<TradingSessionConfig>(reader.GetString(reader.GetOrdinal("SessionFilterJson"))) ?? new TradingSessionConfig();
                }
                catch { }
            }

            if (!reader.IsDBNull(reader.GetOrdinal("StopLossRuleJson")))
            {
                try
                {
                    dto.Risk = JsonConvert.DeserializeObject<StrategyRiskConfig>(reader.GetString(reader.GetOrdinal("StopLossRuleJson"))) ?? new StrategyRiskConfig();
                }
                catch { }
            }

            if (!reader.IsDBNull(reader.GetOrdinal("ConfluenceRequirementsJson")))
            {
                try
                {
                    var confluences = JsonConvert.DeserializeObject<dynamic>(reader.GetString(reader.GetOrdinal("ConfluenceRequirementsJson")));
                    if (confluences != null)
                    {
                        if (confluences.orderBlocks != null)
                            dto.OrderBlocks = JsonConvert.DeserializeObject<OrderBlockRuleConfig>(confluences.orderBlocks.ToString());
                        if (confluences.fairValueGaps != null)
                            dto.FairValueGaps = JsonConvert.DeserializeObject<FvgRuleConfig>(confluences.fairValueGaps.ToString());
                        if (confluences.liquidity != null)
                            dto.Liquidity = JsonConvert.DeserializeObject<LiquidityRuleConfig>(confluences.liquidity.ToString());
                        if (confluences.marketStructure != null)
                            dto.MarketStructure = JsonConvert.DeserializeObject<MarketStructureRuleConfig>(confluences.marketStructure.ToString());
                        if (confluences.maxSpread != null)
                            dto.MaxSpread = (decimal?)confluences.maxSpread;
                        if (confluences.minVolatilityAtr != null)
                            dto.MinVolatilityAtr = (decimal?)confluences.minVolatilityAtr;
                    }
                }
                catch { }
            }

            return dto;
        }

        private static void InsertStrategyRules(SqlConnection conn, SqlTransaction tx, int versionId, LiquidityStrategyDto dto)
        {
            string insertRuleSql = @"
                INSERT INTO dbo.StrategyRule 
                    (StrategyVersionId, RuleCategory, RuleId, IndicatorOrConcept, Timeframe, Operator, LeftOperand, RightOperand, ParametersJson, IsRequired, EvaluationOrder)
                VALUES 
                    (@VersionId, @Category, @RuleId, @Concept, @Timeframe, @Operator, @LeftOp, @RightOp, @ParamsJson, @IsRequired, @EvalOrder);";

            int order = 1;

            void AddRule(string category, string ruleId, string concept, string requirement, object parameters)
            {
                if (string.Equals(requirement, "DISABLED", StringComparison.OrdinalIgnoreCase)) return;
                bool isRequired = string.Equals(requirement, "MANDATORY", StringComparison.OrdinalIgnoreCase);

                using (var cmd = new SqlCommand(insertRuleSql, conn, tx))
                {
                    cmd.Parameters.AddWithValue("@VersionId", versionId);
                    cmd.Parameters.AddWithValue("@Category", category);
                    cmd.Parameters.AddWithValue("@RuleId", ruleId);
                    cmd.Parameters.AddWithValue("@Concept", concept);
                    cmd.Parameters.AddWithValue("@Timeframe", dto.Timeframe ?? "M15");
                    cmd.Parameters.AddWithValue("@Operator", "CONFIRMED_ON_CLOSE");
                    cmd.Parameters.AddWithValue("@LeftOp", concept);
                    cmd.Parameters.AddWithValue("@RightOp", "TRIGGER");
                    cmd.Parameters.AddWithValue("@ParamsJson", JsonConvert.SerializeObject(parameters ?? new { requirement }));
                    cmd.Parameters.AddWithValue("@IsRequired", isRequired);
                    cmd.Parameters.AddWithValue("@EvalOrder", order++);

                    cmd.ExecuteNonQuery();
                }
            }

            // Order Block Rules
            if (dto.OrderBlocks != null)
            {
                if (!string.Equals(dto.OrderBlocks.BullishOb, "DISABLED", StringComparison.OrdinalIgnoreCase))
                    AddRule("ORDER_BLOCK", "OB_BULLISH", "BullishOrderBlock", dto.OrderBlocks.BullishOb, dto.OrderBlocks);
                if (!string.Equals(dto.OrderBlocks.BearishOb, "DISABLED", StringComparison.OrdinalIgnoreCase))
                    AddRule("ORDER_BLOCK", "OB_BEARISH", "BearishOrderBlock", dto.OrderBlocks.BearishOb, dto.OrderBlocks);
            }

            // FVG Rules
            if (dto.FairValueGaps != null)
            {
                if (!string.Equals(dto.FairValueGaps.BullishFvg, "DISABLED", StringComparison.OrdinalIgnoreCase))
                    AddRule("FVG", "FVG_BULLISH", "BullishFairValueGap", dto.FairValueGaps.BullishFvg, dto.FairValueGaps);
                if (!string.Equals(dto.FairValueGaps.BearishFvg, "DISABLED", StringComparison.OrdinalIgnoreCase))
                    AddRule("FVG", "FVG_BEARISH", "BearishFairValueGap", dto.FairValueGaps.BearishFvg, dto.FairValueGaps);
            }

            // Liquidity Rules
            if (dto.Liquidity != null)
            {
                if (!string.Equals(dto.Liquidity.LiquiditySweep, "DISABLED", StringComparison.OrdinalIgnoreCase))
                    AddRule("LIQUIDITY", "LIQUIDITY_SWEEP", "LiquiditySweep", dto.Liquidity.LiquiditySweep, dto.Liquidity);
                if (!string.Equals(dto.Liquidity.BuySideLiquidity, "DISABLED", StringComparison.OrdinalIgnoreCase))
                    AddRule("LIQUIDITY", "BSL_POOL", "BuySideLiquidity", dto.Liquidity.BuySideLiquidity, dto.Liquidity);
                if (!string.Equals(dto.Liquidity.SellSideLiquidity, "DISABLED", StringComparison.OrdinalIgnoreCase))
                    AddRule("LIQUIDITY", "SSL_POOL", "SellSideLiquidity", dto.Liquidity.SellSideLiquidity, dto.Liquidity);
            }

            // Market Structure Rules
            if (dto.MarketStructure != null)
            {
                if (!string.Equals(dto.MarketStructure.Choch, "DISABLED", StringComparison.OrdinalIgnoreCase))
                    AddRule("MARKET_STRUCTURE", "CHOCH_CONFIRM", "ChangeOfCharacter", dto.MarketStructure.Choch, dto.MarketStructure);
                if (!string.Equals(dto.MarketStructure.Bos, "DISABLED", StringComparison.OrdinalIgnoreCase))
                    AddRule("MARKET_STRUCTURE", "BOS_CONFIRM", "BreakOfStructure", dto.MarketStructure.Bos, dto.MarketStructure);
                if (!string.Equals(dto.MarketStructure.PremiumDiscountZone, "DISABLED", StringComparison.OrdinalIgnoreCase))
                    AddRule("MARKET_STRUCTURE", "PREMIUM_DISCOUNT", "DealingRangeZone", dto.MarketStructure.PremiumDiscountZone, dto.MarketStructure);
            }
        }

        private static string ExtractJsonPayload(object payload)
        {
            if (payload == null) return "{}";
            if (payload is string s) return s;

            // Handle RequestModel payload
            string raw = payload.ToString();
            if (raw.Contains("\"request\""))
            {
                try
                {
                    dynamic reqObj = JsonConvert.DeserializeObject(raw);
                    if (reqObj != null && reqObj.request != null)
                    {
                        string reqStr = reqObj.request.ToString();
                        if (!string.IsNullOrWhiteSpace(reqStr) && !reqStr.TrimStart().StartsWith("{"))
                        {
                            return CryptoJs.Decrypt(reqStr, CryptoJs.key, CryptoJs.iv);
                        }
                        return reqStr;
                    }
                }
                catch { }
            }

            return raw;
        }

        private static List<ProjectAPI.Models.MarketData.CanonicalCandle> LoadCandlesFromDatabase(string symbol, string timeframe, int limit = 300)
        {
            var list = new List<ProjectAPI.Models.MarketData.CanonicalCandle>();
            using (var conn = new SqlConnection(GetSqlConnectionString()))
            {
                conn.Open();
                string sql = @"
                    SELECT TOP (@Limit) TimestampUtc, Open, High, Low, Close, Volume
                    FROM dbo.HistoricalCandles
                    WHERE Symbol = @Symbol AND Timeframe = @Timeframe
                    ORDER BY TimestampUtc DESC";

                using (var cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@Symbol", symbol);
                    cmd.Parameters.AddWithValue("@Timeframe", timeframe);
                    cmd.Parameters.AddWithValue("@Limit", limit);

                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            list.Add(new ProjectAPI.Models.MarketData.CanonicalCandle
                            {
                                Symbol = symbol,
                                Timeframe = timeframe,
                                TimestampUtc = reader.GetInt64(0),
                                Open = reader.GetDecimal(1),
                                High = reader.GetDecimal(2),
                                Low = reader.GetDecimal(3),
                                Close = reader.GetDecimal(4),
                                Volume = reader.GetDecimal(5),
                                IsCompleted = true
                            });
                        }
                    }
                }
            }
            return list.OrderBy(c => c.TimestampUtc).ToList();
        }

        private static void RecordSetupInDatabase(int callerId, int strategyId, string symbol, string timeframe, ProjectAPI.Services.MarketStructure.StrategyValidationVerdict verdict, List<ProjectAPI.Models.MarketData.CanonicalCandle> candles)
        {
            if (verdict == null) return;
            try
            {
                long candleTs = candles != null && candles.Count > 0 ? candles[candles.Count - 1].TimestampUtc : DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                string setupId = Guid.NewGuid().ToString("N").Substring(0, 16);

                using (var conn = new SqlConnection(GetSqlConnectionString()))
                {
                    conn.Open();
                    string sql = @"
                        INSERT INTO dbo.StrategySetup
                            (SetupId, StrategyId, StaffLoginId, Symbol, Timeframe, SetupType, ValidationStatus,
                             EntryPrice, StopLoss, TakeProfit, RiskRewardRatio, SmcEvidenceJson, MissingConditionsJson,
                             CandleTimestampUtc, CreatedAtUtc)
                        VALUES
                            (@SetupId, @StrategyId, @StaffLoginId, @Symbol, @Timeframe, @SetupType, @ValidationStatus,
                             @EntryPrice, @StopLoss, @TakeProfit, @RR, @EvidenceJson, @MissingJson,
                             @CandleTs, SYSUTCDATETIME());";

                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@SetupId", setupId);
                        cmd.Parameters.AddWithValue("@StrategyId", strategyId);
                        cmd.Parameters.AddWithValue("@StaffLoginId", callerId);
                        cmd.Parameters.AddWithValue("@Symbol", symbol);
                        cmd.Parameters.AddWithValue("@Timeframe", timeframe);
                        cmd.Parameters.AddWithValue("@SetupType", verdict.Decision ?? "WAIT");
                        cmd.Parameters.AddWithValue("@ValidationStatus", verdict.SetupStage ?? "Detected");
                        cmd.Parameters.AddWithValue("@EntryPrice", (object)verdict.EntryPrice ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("@StopLoss", (object)verdict.StopLoss ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("@TakeProfit", (object)verdict.TakeProfit ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("@RR", (object)verdict.RiskRewardRatio ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("@EvidenceJson", JsonConvert.SerializeObject(verdict.SupportingEvidence ?? new List<ProjectAPI.Models.MarketStructure.SmcEventEvidence>()));
                        cmd.Parameters.AddWithValue("@MissingJson", JsonConvert.SerializeObject(verdict.MissingRules ?? new List<string>()));
                        cmd.Parameters.AddWithValue("@CandleTs", candleTs);

                        cmd.ExecuteNonQuery();
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to record strategy setup: {ex.Message}");
            }
        }
    }
}
