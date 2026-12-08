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
    [RoutePrefix("api/Goal")]
    public class GoalController : ApiController
    {
        public class GoalFilterRequest
        {
            public int TradingAccountId { get; set; }
            public string Period { get; set; } // Daily, Weekly, Monthly, Quarterly, Annual, All
            public string StatusFilter { get; set; } // Active, Completed, All
        }

        public class ChecklistItemDto
        {
            public int TradingGoalChecklistItemId { get; set; }
            public string Title { get; set; }
            public bool IsCompleted { get; set; }
            public int SortOrder { get; set; }
        }

        public class SaveGoalRequest
        {
            public int TradingGoalId { get; set; }
            public int TradingAccountId { get; set; }
            public string Title { get; set; }
            public string Period { get; set; }
            public DateTime TargetDate { get; set; }
            public string Description { get; set; }
            public string SuccessMetrics { get; set; }
            public string AutoMetricType { get; set; } // MANUAL, PROFIT_TARGET, ACCOUNT_BALANCE, WIN_RATE, TRADE_COUNT, PROFIT_FACTOR, MAX_DRAWDOWN
            public decimal? AutoTargetValue { get; set; }
            public int Progress { get; set; }
            public bool IsCompleted { get; set; }
            public List<ChecklistItemDto> ChecklistItems { get; set; } = new List<ChecklistItemDto>();
        }

        public class ToggleItemRequest
        {
            public int TradingGoalChecklistItemId { get; set; }
            public bool IsCompleted { get; set; }
        }

        private class ParsedAutoMetric
        {
            public string MetricType { get; set; } = "MANUAL";
            public decimal TargetValue { get; set; } = 0;
            public string DisplayNote { get; set; } = string.Empty;
        }

        private static ParsedAutoMetric ParseSuccessMetrics(string successMetrics)
        {
            var result = new ParsedAutoMetric();
            if (string.IsNullOrWhiteSpace(successMetrics)) return result;

            if (successMetrics.StartsWith("AUTO:", StringComparison.OrdinalIgnoreCase))
            {
                // Format: AUTO:TYPE:TARGET|optional note
                var pipeSplit = successMetrics.Split(new[] { '|' }, 2);
                var parts = pipeSplit[0].Split(':');
                if (parts.Length >= 3)
                {
                    result.MetricType = parts[1].Trim().ToUpperInvariant();
                    decimal parsedTarget;
                    if (decimal.TryParse(parts[2].Trim(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out parsedTarget))
                    {
                        result.TargetValue = parsedTarget;
                    }
                }
                result.DisplayNote = pipeSplit.Length > 1 ? pipeSplit[1].Trim() : string.Empty;
                return result;
            }

            result.DisplayNote = successMetrics;
            return result;
        }

        private static string EncodeSuccessMetrics(string metricType, decimal? targetValue, string noteOrRaw)
        {
            var cleanNote = ParseSuccessMetrics(noteOrRaw).DisplayNote;
            if (string.IsNullOrWhiteSpace(metricType) || metricType.Equals("MANUAL", StringComparison.OrdinalIgnoreCase) || !targetValue.HasValue || targetValue.Value <= 0)
            {
                return cleanNote;
            }
            var typeNorm = metricType.Trim().ToUpperInvariant();
            var targetStr = targetValue.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return string.IsNullOrWhiteSpace(cleanNote)
                ? $"AUTO:{typeNorm}:{targetStr}"
                : $"AUTO:{typeNorm}:{targetStr}|{cleanNote}";
        }

        private static void GetPeriodBounds(string period, DateTime referenceUtc, out DateTime startDate, out DateTime endDate)
        {
            var today = referenceUtc.Date;
            var norm = (period ?? "Weekly").Trim().ToLowerInvariant();
            if (norm == "daily")
            {
                startDate = today;
                endDate = today.AddDays(1);
            }
            else if (norm == "monthly")
            {
                startDate = new DateTime(today.Year, today.Month, 1);
                endDate = startDate.AddMonths(1);
            }
            else if (norm == "quarterly")
            {
                int qMonth = ((today.Month - 1) / 3) * 3 + 1;
                startDate = new DateTime(today.Year, qMonth, 1);
                endDate = startDate.AddMonths(3);
            }
            else if (norm == "annual")
            {
                startDate = new DateTime(today.Year, 1, 1);
                endDate = startDate.AddYears(1);
            }
            else // Weekly
            {
                int diff = (7 + (today.DayOfWeek - DayOfWeek.Monday)) % 7;
                startDate = today.AddDays(-diff);
                endDate = startDate.AddDays(7);
            }
        }

        private static void EvaluateAutoProgress(
            TradingGoal goal,
            TradingAccount account,
            List<Trade> accountTrades,
            ParsedAutoMetric parsed,
            out decimal currentValue,
            out bool isBreached)
        {
            currentValue = 0;
            isBreached = false;

            DateTime startDate, endDate;
            GetPeriodBounds(goal.Period, DateTime.UtcNow, out startDate, out endDate);

            var periodTrades = (accountTrades ?? new List<Trade>())
                .Where(t =>
                {
                    var dt = t.CloseTime ?? t.OpenTime;
                    return dt >= startDate && dt < endDate;
                })
                .ToList();

            decimal target = parsed.TargetValue;
            switch (parsed.MetricType)
            {
                case "PROFIT_TARGET":
                {
                    currentValue = periodTrades.Sum(t => t.NetProfit);
                    if (target > 0)
                    {
                        var pct = currentValue <= 0 ? 0 : (int)Math.Min(100, Math.Round((currentValue / target) * 100m));
                        goal.Progress = Math.Max(0, pct);
                        goal.IsCompleted = currentValue >= target;
                        goal.CompletedDate = goal.IsCompleted ? (goal.CompletedDate ?? DateTime.UtcNow) : (DateTime?)null;
                    }
                    break;
                }
                case "PROFIT_PERCENT":
                {
                    decimal baseCap = account.InitialBalance > 0 ? account.InitialBalance : Math.Max(account.CurrentBalance, 100m);
                    decimal netProfit = periodTrades.Sum(t => t.NetProfit);
                    currentValue = baseCap > 0 ? Math.Round((netProfit / baseCap) * 100m, 2) : 0m;
                    if (target > 0)
                    {
                        var pct = currentValue <= 0 ? 0 : (int)Math.Min(100, Math.Round((currentValue / target) * 100m));
                        goal.Progress = Math.Max(0, pct);
                        goal.IsCompleted = currentValue >= target;
                        goal.CompletedDate = goal.IsCompleted ? (goal.CompletedDate ?? DateTime.UtcNow) : (DateTime?)null;
                    }
                    break;
                }
                case "ACCOUNT_BALANCE":
                {
                    currentValue = account.CurrentEquity > 0 ? Math.Max(account.CurrentBalance, account.CurrentEquity) : account.CurrentBalance;
                    if (target > 0)
                    {
                        var pct = currentValue <= 0 ? 0 : (int)Math.Min(100, Math.Round((currentValue / target) * 100m));
                        goal.Progress = Math.Max(0, pct);
                        goal.IsCompleted = currentValue >= target;
                        goal.CompletedDate = goal.IsCompleted ? (goal.CompletedDate ?? DateTime.UtcNow) : (DateTime?)null;
                    }
                    break;
                }
                case "WIN_RATE":
                {
                    int total = periodTrades.Count;
                    int wins = periodTrades.Count(t => t.NetProfit > 0);
                    currentValue = total > 0 ? Math.Round(((decimal)wins / total) * 100m, 1) : 0m;
                    if (target > 0)
                    {
                        var pct = total == 0 ? 0 : (int)Math.Min(100, Math.Round((currentValue / target) * 100m));
                        goal.Progress = Math.Max(0, pct);
                        goal.IsCompleted = total > 0 && currentValue >= target;
                        goal.CompletedDate = goal.IsCompleted ? (goal.CompletedDate ?? DateTime.UtcNow) : (DateTime?)null;
                    }
                    break;
                }
                case "TRADE_COUNT":
                {
                    currentValue = periodTrades.Count;
                    if (target > 0)
                    {
                        var pct = (int)Math.Min(100, Math.Round((currentValue / target) * 100m));
                        goal.Progress = Math.Max(0, pct);
                        goal.IsCompleted = currentValue >= target;
                        goal.CompletedDate = goal.IsCompleted ? (goal.CompletedDate ?? DateTime.UtcNow) : (DateTime?)null;
                    }
                    break;
                }
                case "PROFIT_FACTOR":
                {
                    decimal grossWin = periodTrades.Where(t => t.NetProfit > 0).Sum(t => t.NetProfit);
                    decimal grossLoss = Math.Abs(periodTrades.Where(t => t.NetProfit < 0).Sum(t => t.NetProfit));
                    currentValue = grossLoss > 0 ? Math.Round(grossWin / grossLoss, 2) : (grossWin > 0 ? target : 0m);
                    if (target > 0)
                    {
                        var pct = periodTrades.Count == 0 ? 0 : (int)Math.Min(100, Math.Round((currentValue / target) * 100m));
                        goal.Progress = Math.Max(0, pct);
                        goal.IsCompleted = periodTrades.Count > 0 && currentValue >= target;
                        goal.CompletedDate = goal.IsCompleted ? (goal.CompletedDate ?? DateTime.UtcNow) : (DateTime?)null;
                    }
                    break;
                }
                case "MAX_LOSS_AMOUNT":
                {
                    decimal periodLoss = Math.Abs(Math.Min(0m, periodTrades.Sum(t => t.NetProfit)));
                    currentValue = Math.Round(periodLoss, 2);
                    isBreached = target > 0 && currentValue > target;
                    if (target > 0)
                    {
                        var usedRatio = currentValue / target;
                        goal.Progress = isBreached ? 0 : Math.Max(0, (int)Math.Round((1m - usedRatio) * 100m));
                        goal.IsCompleted = !isBreached && periodTrades.Count > 0 && DateTime.UtcNow.Date >= goal.TargetDate.Date;
                        goal.CompletedDate = goal.IsCompleted ? (goal.CompletedDate ?? DateTime.UtcNow) : (DateTime?)null;
                    }
                    break;
                }
                case "MAX_DRAWDOWN":
                {
                    decimal baseCap = account.InitialBalance > 0 ? account.InitialBalance : Math.Max(account.CurrentBalance, 100m);
                    decimal periodLoss = Math.Abs(Math.Min(0m, periodTrades.Sum(t => t.NetProfit)));
                    currentValue = baseCap > 0 ? Math.Round((periodLoss / baseCap) * 100m, 2) : 0m;
                    isBreached = target > 0 && currentValue > target;
                    if (target > 0)
                    {
                        var usedRatio = currentValue / target;
                        goal.Progress = isBreached ? 0 : Math.Max(0, (int)Math.Round((1m - usedRatio) * 100m));
                        goal.IsCompleted = !isBreached && periodTrades.Count > 0 && DateTime.UtcNow.Date >= goal.TargetDate.Date;
                        goal.CompletedDate = goal.IsCompleted ? (goal.CompletedDate ?? DateTime.UtcNow) : (DateTime?)null;
                    }
                    break;
                }
                case "MAX_LOSS_TRADES":
                {
                    int lossCount = periodTrades.Count(t => t.NetProfit < 0);
                    currentValue = lossCount;
                    isBreached = target > 0 && lossCount > target;
                    if (target > 0)
                    {
                        var usedRatio = currentValue / target;
                        goal.Progress = isBreached ? 0 : Math.Max(0, (int)Math.Round((1m - usedRatio) * 100m));
                        goal.IsCompleted = !isBreached && periodTrades.Count > 0 && DateTime.UtcNow.Date >= goal.TargetDate.Date;
                        goal.CompletedDate = goal.IsCompleted ? (goal.CompletedDate ?? DateTime.UtcNow) : (DateTime?)null;
                    }
                    break;
                }
            }
        }

        [HttpPost]
        [Route("GoalList")]
        [JwtAuthentication]
        public HttpResponseMessage GoalList(RequestModel requestModel)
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
                var filter = JsonConvert.DeserializeObject<GoalFilterRequest>(rawJson) ?? new GoalFilterRequest();

                using (var dbContext = new MyTradeLabContext())
                {
                    var goalsQuery = from g in dbContext.TradingGoals
                                     join a in dbContext.TradingAccounts on g.TradingAccountId equals a.TradingAccountId
                                     where (isSuperAdmin || a.CreatedBy == callerId)
                                     && (filter.TradingAccountId == 0 || g.TradingAccountId == filter.TradingAccountId)
                                     && (string.IsNullOrEmpty(filter.Period) || filter.Period == "All" || g.Period == filter.Period)
                                     && g.Status == 1
                                     select new { Goal = g, Account = a };

                    var goalPairs = goalsQuery.ToList();
                    var accountIds = goalPairs.Select(x => x.Account.TradingAccountId).Distinct().ToList();
                    var tradesByAccount = dbContext.Trades
                        .Where(t => accountIds.Contains(t.TradingAccountId) && t.Status == 1)
                        .ToList()
                        .GroupBy(t => t.TradingAccountId)
                        .ToDictionary(grp => grp.Key, grp => grp.ToList());

                    var goalIds = goalPairs.Select(x => x.Goal.TradingGoalId).ToList();
                    var checklistsByGoal = dbContext.TradingGoalChecklistItems
                        .Where(c => goalIds.Contains(c.TradingGoalId))
                        .OrderBy(c => c.SortOrder)
                        .ToList()
                        .GroupBy(c => c.TradingGoalId)
                        .ToDictionary(grp => grp.Key, grp => grp.ToList());

                    var resultList = new List<object>();
                    bool anyAutoUpdated = false;

                    foreach (var pair in goalPairs.OrderBy(p => p.Goal.IsCompleted).ThenBy(p => p.Goal.TargetDate))
                    {
                        var g = pair.Goal;
                        var a = pair.Account;
                        var parsed = ParseSuccessMetrics(g.SuccessMetrics);
                        bool isAutoTracked = parsed.MetricType != "MANUAL" && parsed.TargetValue > 0;
                        decimal currentValue = 0;
                        bool isBreached = false;

                        if (isAutoTracked)
                        {
                            int prevProgress = g.Progress;
                            bool prevCompleted = g.IsCompleted;
                            var accTrades = tradesByAccount.ContainsKey(a.TradingAccountId)
                                ? tradesByAccount[a.TradingAccountId]
                                : new List<Trade>();

                            EvaluateAutoProgress(g, a, accTrades, parsed, out currentValue, out isBreached);
                            if (g.Progress != prevProgress || g.IsCompleted != prevCompleted)
                            {
                                g.UpdatedDate = DateTime.UtcNow;
                                anyAutoUpdated = true;
                            }
                        }

                        if (!string.IsNullOrEmpty(filter.StatusFilter) && filter.StatusFilter != "All")
                        {
                            if (filter.StatusFilter == "Active" && g.IsCompleted) continue;
                            if (filter.StatusFilter == "Completed" && !g.IsCompleted) continue;
                        }

                        var items = checklistsByGoal.ContainsKey(g.TradingGoalId)
                            ? checklistsByGoal[g.TradingGoalId].Select(c => (object)new
                            {
                                c.TradingGoalChecklistItemId,
                                c.TradingGoalId,
                                c.Title,
                                c.IsCompleted,
                                c.SortOrder
                            }).ToList()
                            : new List<object>();

                        resultList.Add(new
                        {
                            g.TradingGoalId,
                            g.TradingAccountId,
                            a.AccountName,
                            Currency = a.Currency ?? "USD",
                            g.Title,
                            g.Period,
                            g.TargetDate,
                            g.Description,
                            SuccessMetrics = parsed.DisplayNote,
                            RawSuccessMetrics = g.SuccessMetrics,
                            IsAutoTracked = isAutoTracked,
                            AutoMetricType = parsed.MetricType,
                            AutoTargetValue = parsed.TargetValue,
                            AutoCurrentValue = currentValue,
                            IsLimitBreached = isBreached,
                            g.Progress,
                            g.IsCompleted,
                            g.CompletedDate,
                            IsOverdue = !g.IsCompleted && g.TargetDate < DateTime.Today,
                            ChecklistItems = items
                        });
                    }

                    if (anyAutoUpdated)
                    {
                        dbContext.SaveChanges();
                    }

                    return Request.CreateResponse(HttpStatusCode.OK, new { Data = resultList, Message = ConstantData.SuccessMessage, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("saveGoal")]
        [JwtAuthentication]
        public HttpResponseMessage SaveGoal(RequestModel requestModel)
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
                var model = JsonConvert.DeserializeObject<SaveGoalRequest>(rawJson);
                if (model == null)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Invalid goal request payload", StatusCode = 400 });
                }

                using (var dbContext = new MyTradeLabContext())
                {
                    var account = dbContext.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == model.TradingAccountId);
                    if (account == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Trading Account not found.", StatusCode = 400 });
                    }
                    if (!isSuperAdmin && account.CreatedBy != callerId)
                    {
                        return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: You do not own this account.", StatusCode = 403 });
                    }

                    string encodedMetrics = EncodeSuccessMetrics(model.AutoMetricType, model.AutoTargetValue, model.SuccessMetrics);

                    TradingGoal goal = null;
                    if (model.TradingGoalId > 0)
                    {
                        goal = dbContext.TradingGoals.FirstOrDefault(g => g.TradingGoalId == model.TradingGoalId);
                        if (goal == null)
                        {
                            return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Goal not found", StatusCode = 404 });
                        }
                        goal.TradingAccountId = model.TradingAccountId;
                        goal.Title = model.Title;
                        goal.Period = model.Period ?? "Weekly";
                        goal.TargetDate = model.TargetDate;
                        goal.Description = model.Description;
                        goal.SuccessMetrics = encodedMetrics;
                        goal.Progress = model.Progress;
                        goal.IsCompleted = model.IsCompleted;
                        goal.CompletedDate = model.IsCompleted ? (goal.CompletedDate ?? DateTime.UtcNow) : (DateTime?)null;
                        goal.UpdatedBy = callerId;
                        goal.UpdatedDate = DateTime.UtcNow;

                        // Replace or update checklist items
                        var existingItems = dbContext.TradingGoalChecklistItems.Where(c => c.TradingGoalId == goal.TradingGoalId).ToList();
                        dbContext.TradingGoalChecklistItems.RemoveRange(existingItems);

                        if (model.ChecklistItems != null && model.ChecklistItems.Count > 0)
                        {
                            int sort = 0;
                            foreach (var item in model.ChecklistItems)
                            {
                                if (!string.IsNullOrWhiteSpace(item.Title))
                                {
                                    dbContext.TradingGoalChecklistItems.Add(new TradingGoalChecklistItem
                                    {
                                        TradingGoalId = goal.TradingGoalId,
                                        Title = item.Title.Trim(),
                                        IsCompleted = item.IsCompleted,
                                        SortOrder = sort++
                                    });
                                }
                            }
                        }
                    }
                    else
                    {
                        goal = new TradingGoal
                        {
                            TradingAccountId = model.TradingAccountId,
                            Title = model.Title,
                            Period = model.Period ?? "Weekly",
                            TargetDate = model.TargetDate,
                            Description = model.Description,
                            SuccessMetrics = encodedMetrics,
                            Progress = model.Progress,
                            IsCompleted = model.IsCompleted,
                            CompletedDate = model.IsCompleted ? (DateTime?)DateTime.UtcNow : (DateTime?)null,
                            Status = 1,
                            CreatedBy = callerId,
                            CreatedDate = DateTime.UtcNow
                        };
                        dbContext.TradingGoals.Add(goal);
                        dbContext.SaveChanges(); // to generate TradingGoalId

                        if (model.ChecklistItems != null && model.ChecklistItems.Count > 0)
                        {
                            int sort = 0;
                            foreach (var item in model.ChecklistItems)
                            {
                                if (!string.IsNullOrWhiteSpace(item.Title))
                                {
                                    dbContext.TradingGoalChecklistItems.Add(new TradingGoalChecklistItem
                                    {
                                        TradingGoalId = goal.TradingGoalId,
                                        Title = item.Title.Trim(),
                                        IsCompleted = item.IsCompleted,
                                        SortOrder = sort++
                                    });
                                }
                            }
                        }
                    }

                    // Auto recalculate progress from account & trades if auto-tracked, else checklist items
                    dbContext.SaveChanges();
                    var parsedSaveMetric = ParseSuccessMetrics(goal.SuccessMetrics);
                    if (parsedSaveMetric.MetricType != "MANUAL" && parsedSaveMetric.TargetValue > 0)
                    {
                        decimal curVal;
                        bool breached;
                        var accTrades = dbContext.Trades.Where(t => t.TradingAccountId == account.TradingAccountId && t.Status == 1).ToList();
                        EvaluateAutoProgress(goal, account, accTrades, parsedSaveMetric, out curVal, out breached);
                        dbContext.SaveChanges();
                    }
                    else
                    {
                        var items = dbContext.TradingGoalChecklistItems.Where(c => c.TradingGoalId == goal.TradingGoalId).ToList();
                        if (items.Count > 0)
                        {
                            int done = items.Count(c => c.IsCompleted);
                            goal.Progress = (int)Math.Round(((double)done / items.Count) * 100);
                            if (goal.Progress == 100)
                            {
                                goal.IsCompleted = true;
                                if (!goal.CompletedDate.HasValue) goal.CompletedDate = DateTime.UtcNow;
                            }
                            dbContext.SaveChanges();
                        }
                    }

                    return Request.CreateResponse(HttpStatusCode.OK, new { TradingGoalId = goal.TradingGoalId, Message = ConstantData.SuccessMessage, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("toggleChecklistItem")]
        [JwtAuthentication]
        public HttpResponseMessage ToggleChecklistItem(RequestModel requestModel)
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
                var req = JsonConvert.DeserializeObject<ToggleItemRequest>(rawJson);
                if (req == null || req.TradingGoalChecklistItemId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Invalid item payload", StatusCode = 400 });
                }

                using (var dbContext = new MyTradeLabContext())
                {
                    var item = dbContext.TradingGoalChecklistItems.FirstOrDefault(c => c.TradingGoalChecklistItemId == req.TradingGoalChecklistItemId);
                    if (item == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Checklist item not found", StatusCode = 404 });
                    }

                    var goal = dbContext.TradingGoals.FirstOrDefault(g => g.TradingGoalId == item.TradingGoalId);
                    if (goal == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Goal not found", StatusCode = 404 });
                    }

                    if (!isSuperAdmin && goal.TradingAccount != null && goal.TradingAccount.CreatedBy != callerId)
                    {
                        return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: You do not own this goal.", StatusCode = 403 });
                    }

                    item.IsCompleted = req.IsCompleted;
                    dbContext.SaveChanges();

                    // Re-calculate progress
                    var allItems = dbContext.TradingGoalChecklistItems.Where(c => c.TradingGoalId == goal.TradingGoalId).ToList();
                    if (allItems.Count > 0)
                    {
                        int done = allItems.Count(c => c.IsCompleted);
                        goal.Progress = (int)Math.Round(((double)done / allItems.Count) * 100);
                        if (goal.Progress == 100 && !goal.IsCompleted)
                        {
                            goal.IsCompleted = true;
                            goal.CompletedDate = DateTime.UtcNow;
                        }
                        else if (goal.Progress < 100 && goal.IsCompleted)
                        {
                            goal.IsCompleted = false;
                            goal.CompletedDate = null;
                        }
                        dbContext.SaveChanges();
                    }

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        Progress = goal.Progress,
                        IsCompleted = goal.IsCompleted,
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

        [HttpPost]
        [Route("deleteGoal")]
        [JwtAuthentication]
        public HttpResponseMessage DeleteGoal(RequestModel requestModel)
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
                var model = JsonConvert.DeserializeObject<SaveGoalRequest>(rawJson);
                if (model == null || model.TradingGoalId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradingGoalId is required.", StatusCode = 400 });
                }

                using (var dbContext = new MyTradeLabContext())
                {
                    var item = dbContext.TradingGoals.FirstOrDefault(g => g.TradingGoalId == model.TradingGoalId);
                    if (item == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Goal not found", StatusCode = 404 });
                    }
                    if (!isSuperAdmin && item.TradingAccount != null && item.TradingAccount.CreatedBy != callerId)
                    {
                        return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: You do not own this goal.", StatusCode = 403 });
                    }

                    item.Status = 0; // Soft delete
                    item.UpdatedBy = callerId;
                    item.UpdatedDate = DateTime.UtcNow;
                    dbContext.SaveChanges();

                    return Request.CreateResponse(HttpStatusCode.OK, new { Message = ConstantData.SuccessMessage, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }
    }
}
