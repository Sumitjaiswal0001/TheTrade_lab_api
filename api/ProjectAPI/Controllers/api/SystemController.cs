using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using Newtonsoft.Json;
using Project;
using ProjectAPI.Security;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/System")]
    public class SystemController : ApiController
    {
        // ----------------- Trading Models (Strategies) -----------------
        public class ModelDto
        {
            public int StrategyId { get; set; }
            public string Name { get; set; }
            public string Description { get; set; }
            public string Timeframe { get; set; }
            public string EntryRules { get; set; }
            public string ExitRules { get; set; }
            public string RiskRules { get; set; }
            public decimal? MaxRiskPerTradePercent { get; set; }
            public decimal? TargetRMultiple { get; set; }
            public byte Status { get; set; }
        }

        [HttpGet]
        [Route("GetModels")]
        [JwtAuthentication]
        public HttpResponseMessage GetModels()
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                using (var dbContext = new MyTradeLabContext())
                {
                    var models = dbContext.Strategies
                        .Where(s => isSuperAdmin || s.CreatedBy == null || s.CreatedBy == callerId)
                        .OrderBy(s => s.Name)
                        .Select(s => new
                        {
                            s.StrategyId,
                            s.Name,
                            s.Description,
                            s.Timeframe,
                            s.EntryRules,
                            s.ExitRules,
                            s.RiskRules,
                            s.MaxRiskPerTradePercent,
                            s.TargetRMultiple,
                            s.Status,
                            TradeCount = dbContext.Trades.Count(t => t.StrategyId == s.StrategyId && t.Status != 0)
                        }).ToList();

                    return Request.CreateResponse(HttpStatusCode.OK, new { Data = models, Message = ConstantData.SuccessMessage, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("SaveModel")]
        [JwtAuthentication]
        public HttpResponseMessage SaveModel(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                string rawJson = requestModel.request;
                if (!string.IsNullOrWhiteSpace(rawJson) && !rawJson.TrimStart().StartsWith("{"))
                {
                    rawJson = CryptoJs.Decrypt(rawJson, CryptoJs.key, CryptoJs.iv);
                }
                var model = JsonConvert.DeserializeObject<ModelDto>(rawJson);
                if (model == null || string.IsNullOrWhiteSpace(model.Name))
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Model Name is required", StatusCode = 400 });
                }

                using (var dbContext = new MyTradeLabContext())
                {
                    Strategy strat = null;
                    if (model.StrategyId > 0)
                    {
                        strat = dbContext.Strategies.FirstOrDefault(s => s.StrategyId == model.StrategyId);
                        if (strat == null)
                        {
                            return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Model not found", StatusCode = 404 });
                        }
                        if (!isSuperAdmin)
                        {
                            if (!strat.CreatedBy.HasValue)
                            {
                                return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: Global template strategies can only be managed by administrators.", StatusCode = 403 });
                            }
                            if (strat.CreatedBy.Value != callerId)
                            {
                                return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: You do not own this model.", StatusCode = 403 });
                            }
                        }

                        strat.Name = model.Name.Trim();
                        strat.Description = model.Description;
                        strat.Timeframe = model.Timeframe;
                        strat.EntryRules = model.EntryRules;
                        strat.ExitRules = model.ExitRules;
                        strat.RiskRules = model.RiskRules;
                        strat.MaxRiskPerTradePercent = model.MaxRiskPerTradePercent;
                        strat.TargetRMultiple = model.TargetRMultiple;
                        strat.Status = model.Status > 0 ? model.Status : (byte)1;
                        strat.UpdatedBy = callerId;
                        strat.UpdatedDate = DateTime.UtcNow;
                    }
                    else
                    {
                        strat = new Strategy
                        {
                            Name = model.Name.Trim(),
                            Description = model.Description,
                            Timeframe = model.Timeframe,
                            EntryRules = model.EntryRules,
                            ExitRules = model.ExitRules,
                            RiskRules = model.RiskRules,
                            MaxRiskPerTradePercent = model.MaxRiskPerTradePercent,
                            TargetRMultiple = model.TargetRMultiple,
                            Status = 1,
                            CreatedBy = callerId,
                            CreatedDate = DateTime.UtcNow
                        };
                        dbContext.Strategies.Add(strat);
                    }

                    dbContext.SaveChanges();
                    return Request.CreateResponse(HttpStatusCode.OK, new { StrategyId = strat.StrategyId, Message = ConstantData.SuccessMessage, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("DeleteModel")]
        [JwtAuthentication]
        public HttpResponseMessage DeleteModel(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                string rawJson = requestModel.request;
                if (!string.IsNullOrWhiteSpace(rawJson) && !rawJson.TrimStart().StartsWith("{"))
                {
                    rawJson = CryptoJs.Decrypt(rawJson, CryptoJs.key, CryptoJs.iv);
                }
                var model = JsonConvert.DeserializeObject<ModelDto>(rawJson);
                if (model == null || model.StrategyId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "StrategyId is required", StatusCode = 400 });
                }

                using (var dbContext = new MyTradeLabContext())
                {
                    var strat = dbContext.Strategies.FirstOrDefault(s => s.StrategyId == model.StrategyId);
                    if (strat == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Model not found", StatusCode = 404 });
                    }
                    if (!isSuperAdmin)
                    {
                        if (!strat.CreatedBy.HasValue)
                        {
                            return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: Global template strategies can only be managed by administrators.", StatusCode = 403 });
                        }
                        if (strat.CreatedBy.Value != callerId)
                        {
                            return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: You do not own this model.", StatusCode = 403 });
                        }
                    }

                    // Check if used by trades
                    bool hasTrades = dbContext.Trades.Any(t => t.StrategyId == strat.StrategyId);
                    if (hasTrades)
                    {
                        // Preserve historical association, soft-deactivate
                        strat.Status = 0;
                        strat.UpdatedBy = callerId;
                        strat.UpdatedDate = DateTime.UtcNow;
                        dbContext.SaveChanges();
                        return Request.CreateResponse(HttpStatusCode.OK, new { SoftDeleted = true, Message = "Model deactivated to preserve historical trade associations.", StatusCode = 200 });
                    }
                    else
                    {
                        dbContext.Strategies.Remove(strat);
                        dbContext.SaveChanges();
                        return Request.CreateResponse(HttpStatusCode.OK, new { Deleted = true, Message = ConstantData.SuccessMessage, StatusCode = 200 });
                    }
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        // ----------------- System Checklists (Risk & Trade) -----------------
        public class CriterionDto
        {
            public int CriterionId { get; set; }
            public string Category { get; set; } // "RiskManagement" or "TradeChecklist"
            public string Title { get; set; }
            public string Description { get; set; }
            public int SortOrder { get; set; }
            public bool IsActive { get; set; } = true;
        }

        [HttpGet]
        [Route("GetCriteria")]
        [JwtAuthentication]
        public HttpResponseMessage GetCriteria(string category = "")
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                using (var dbContext = new MyTradeLabContext())
                {
                    // If user has no criteria yet, seed initial sensible defaults isolated to this user
                    int userCount = dbContext.SystemChecklistCriteria.Count(c => c.StaffLoginId == callerId);
                    if (userCount == 0)
                    {
                        SeedUserCriteria(dbContext, callerId);
                    }

                    var query = dbContext.SystemChecklistCriteria
                        .Where(c => c.StaffLoginId == callerId);

                    if (!string.IsNullOrEmpty(category))
                    {
                        query = query.Where(c => c.Category == category);
                    }

                    var list = query.OrderBy(c => c.Category).ThenBy(c => c.SortOrder).ToList();
                    return Request.CreateResponse(HttpStatusCode.OK, new { Data = list, Message = ConstantData.SuccessMessage, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        private void SeedUserCriteria(MyTradeLabContext dbContext, int userId)
        {
            var riskDefaults = new[]
            {
                "Stop loss defined before entry",
                "Risk within permitted percentage",
                "Position size calculated correctly",
                "Daily loss limit respected",
                "No revenge trading",
                "No overtrading",
                "Trade follows setup rules"
            };

            int order = 0;
            foreach (var t in riskDefaults)
            {
                dbContext.SystemChecklistCriteria.Add(new SystemChecklistCriterion
                {
                    StaffLoginId = userId,
                    Category = "RiskManagement",
                    Title = t,
                    SortOrder = order++,
                    IsActive = true,
                    CreatedBy = userId,
                    CreatedDate = DateTime.UtcNow
                });
            }

            var tradeDefaults = new[]
            {
                "HTF bias identified",
                "Liquidity sweep confirmed",
                "FVG identified",
                "Entry confirmation present",
                "Risk/reward acceptable",
                "Entry aligns with trading model"
            };

            order = 0;
            foreach (var t in tradeDefaults)
            {
                dbContext.SystemChecklistCriteria.Add(new SystemChecklistCriterion
                {
                    StaffLoginId = userId,
                    Category = "TradeChecklist",
                    Title = t,
                    SortOrder = order++,
                    IsActive = true,
                    CreatedBy = userId,
                    CreatedDate = DateTime.UtcNow
                });
            }

            dbContext.SaveChanges();
        }

        [HttpPost]
        [Route("SaveCriterion")]
        [JwtAuthentication]
        public HttpResponseMessage SaveCriterion(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                string rawJson = requestModel.request;
                if (!string.IsNullOrWhiteSpace(rawJson) && !rawJson.TrimStart().StartsWith("{"))
                {
                    rawJson = CryptoJs.Decrypt(rawJson, CryptoJs.key, CryptoJs.iv);
                }
                var model = JsonConvert.DeserializeObject<CriterionDto>(rawJson);
                if (model == null || string.IsNullOrWhiteSpace(model.Title))
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Title is required", StatusCode = 400 });
                }

                using (var dbContext = new MyTradeLabContext())
                {
                    SystemChecklistCriterion item = null;
                    if (model.CriterionId > 0)
                    {
                        item = dbContext.SystemChecklistCriteria.FirstOrDefault(c => c.CriterionId == model.CriterionId && c.StaffLoginId == callerId);
                        if (item == null)
                        {
                            return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Criterion not found", StatusCode = 404 });
                        }
                        item.Title = model.Title.Trim();
                        item.Description = model.Description;
                        item.Category = model.Category ?? item.Category;
                        item.SortOrder = model.SortOrder;
                        item.IsActive = model.IsActive;
                    }
                    else
                    {
                        item = new SystemChecklistCriterion
                        {
                            StaffLoginId = callerId,
                            Category = model.Category ?? "TradeChecklist",
                            Title = model.Title.Trim(),
                            Description = model.Description,
                            SortOrder = model.SortOrder,
                            IsActive = true,
                            CreatedBy = callerId,
                            CreatedDate = DateTime.UtcNow
                        };
                        dbContext.SystemChecklistCriteria.Add(item);
                    }

                    dbContext.SaveChanges();
                    return Request.CreateResponse(HttpStatusCode.OK, new { CriterionId = item.CriterionId, Message = ConstantData.SuccessMessage, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("DeleteCriterion")]
        [JwtAuthentication]
        public HttpResponseMessage DeleteCriterion(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                string rawJson = requestModel.request;
                if (!string.IsNullOrWhiteSpace(rawJson) && !rawJson.TrimStart().StartsWith("{"))
                {
                    rawJson = CryptoJs.Decrypt(rawJson, CryptoJs.key, CryptoJs.iv);
                }
                var model = JsonConvert.DeserializeObject<CriterionDto>(rawJson);
                if (model == null || model.CriterionId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "CriterionId is required", StatusCode = 400 });
                }

                using (var dbContext = new MyTradeLabContext())
                {
                    var item = dbContext.SystemChecklistCriteria.FirstOrDefault(c => c.CriterionId == model.CriterionId && c.StaffLoginId == callerId);
                    if (item == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Criterion not found", StatusCode = 404 });
                    }

                    dbContext.SystemChecklistCriteria.Remove(item);
                    dbContext.SaveChanges();

                    return Request.CreateResponse(HttpStatusCode.OK, new { Message = ConstantData.SuccessMessage, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        // ----------------- JSON Backup & Restore -----------------
        [HttpGet]
        [Route("ExportBackup")]
        [JwtAuthentication]
        public HttpResponseMessage ExportBackup(int tradingAccountId = 0)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                using (var dbContext = new MyTradeLabContext())
                {
                    var accounts = dbContext.TradingAccounts
                        .Where(a => (isSuperAdmin || a.CreatedBy == callerId) && (tradingAccountId == 0 || a.TradingAccountId == tradingAccountId) && a.Status == 1)
                        .Select(a => new
                        {
                            a.TradingAccountId,
                            a.AccountName,
                            a.Broker,
                            a.AccountNumber,
                            a.InitialBalance,
                            a.Currency,
                            a.Platform
                        }).ToList();

                    var accountIds = accounts.Select(a => a.TradingAccountId).ToList();

                    var models = dbContext.Strategies
                        .Where(s => isSuperAdmin || s.CreatedBy == null || s.CreatedBy == callerId)
                        .Select(s => new
                        {
                            s.StrategyId,
                            s.Name,
                            s.Description,
                            s.Timeframe,
                            s.EntryRules,
                            s.ExitRules,
                            s.RiskRules,
                            s.MaxRiskPerTradePercent,
                            s.TargetRMultiple
                        }).ToList();

                    var criteria = dbContext.SystemChecklistCriteria
                        .Where(c => c.StaffLoginId == callerId)
                        .Select(c => new
                        {
                            c.CriterionId,
                            c.Category,
                            c.Title,
                            c.Description,
                            c.SortOrder,
                            c.IsActive
                        }).ToList();

                    var plans = dbContext.PreMarketPlans
                        .Where(p => accountIds.Contains(p.TradingAccountId) && p.Status == 1)
                        .Select(p => new
                        {
                            p.PreMarketPlanId,
                            p.TradingAccountId,
                            p.PlanDate,
                            p.Bias,
                            p.EconomicEvents,
                            p.Targets,
                            p.GamePlan,
                            p.Notes,
                            p.DailyChartUrl,
                            p.IntradayChartUrl
                        }).ToList();

                    var reflections = dbContext.Reflections
                        .Where(r => accountIds.Contains(r.TradingAccountId) && r.Status == 1)
                        .Select(r => new
                        {
                            r.ReflectionId,
                            r.TradingAccountId,
                            r.Period,
                            r.ReflectionDate,
                            r.Rating,
                            r.Title,
                            r.ReflectionText,
                            r.WhatWentWell,
                            r.LessonsLearned,
                            r.AreasForImprovement
                        }).ToList();

                    var study = dbContext.StudyEntries
                        .Where(s => accountIds.Contains(s.TradingAccountId) && s.Status == 1)
                        .Select(s => new
                        {
                            s.StudyEntryId,
                            s.TradingAccountId,
                            s.EntryDate,
                            s.SessionType,
                            s.Title,
                            s.Description,
                            s.ChartScreenshotUrl
                        }).ToList();

                    var goals = dbContext.TradingGoals
                        .Where(g => accountIds.Contains(g.TradingAccountId) && g.Status == 1)
                        .Select(g => new
                        {
                            g.TradingGoalId,
                            g.TradingAccountId,
                            g.Title,
                            g.Period,
                            g.TargetDate,
                            g.Description,
                            g.SuccessMetrics,
                            g.Progress,
                            g.IsCompleted,
                            ChecklistItems = dbContext.TradingGoalChecklistItems.Where(c => c.TradingGoalId == g.TradingGoalId).Select(c => new
                            {
                                c.Title,
                                c.IsCompleted,
                                c.SortOrder
                            }).ToList()
                        }).ToList();

                    var trades = dbContext.Trades
                        .Where(t => accountIds.Contains(t.TradingAccountId) && t.Status != 0)
                        .Select(t => new
                        {
                            t.TradeId,
                            t.TradingAccountId,
                            t.Symbol,
                            t.TradeType,
                            t.Volume,
                            t.OpenPrice,
                            t.ClosePrice,
                            t.StopLoss,
                            t.TakeProfit,
                            t.OpenTime,
                            t.CloseTime,
                            t.Commission,
                            t.Swap,
                            t.NetProfit,
                            t.RMultiple,
                            t.SetupStrategy,
                            t.SessionName,
                            t.ScreenshotUrl,
                            t.Notes,
                            t.Protocol,
                            t.PerformanceRating,
                            t.Confluences,
                            t.TradeManagement,
                            t.TradeNotes,
                            t.RiskChecklistJson,
                            t.TradeChecklistJson,
                            t.Source
                        }).ToList();

                    var backupPayload = new
                    {
                        Version = "2.0",
                        ExportDateUtc = DateTime.UtcNow,
                        UserStaffLoginId = callerId,
                        Accounts = accounts,
                        Models = models,
                        Criteria = criteria,
                        PreMarketPlans = plans,
                        Reflections = reflections,
                        StudyEntries = study,
                        TradingGoals = goals,
                        Trades = trades
                    };

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        BackupData = backupPayload,
                        Message = ConstantData.SuccessMessage,
                        StatusCode = 200
                    });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }
    }
}
