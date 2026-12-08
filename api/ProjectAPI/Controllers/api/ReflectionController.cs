using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using Newtonsoft.Json;
using Project;
using ProjectAPI.Security;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/Reflection")]
    public class ReflectionController : ApiController
    {
        public class ReflectionFilterRequest
        {
            public int TradingAccountId { get; set; }
            public string Period { get; set; } // Daily, Weekly, Monthly, Quarterly, All
            public DateTime? StartDate { get; set; }
            public DateTime? EndDate { get; set; }
        }

        public class SaveReflectionRequest
        {
            public int ReflectionId { get; set; }
            public int TradingAccountId { get; set; }
            public string Period { get; set; }
            public DateTime ReflectionDate { get; set; }
            public int Rating { get; set; }
            public string Title { get; set; }
            public string ReflectionText { get; set; }
            public string WhatWentWell { get; set; }
            public string LessonsLearned { get; set; }
            public string AreasForImprovement { get; set; }
        }

        [HttpPost]
        [Route("ReflectionList")]
        [JwtAuthentication]
        public HttpResponseMessage ReflectionList(RequestModel requestModel)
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
                var filter = JsonConvert.DeserializeObject<ReflectionFilterRequest>(rawJson) ?? new ReflectionFilterRequest();

                using (var dbContext = new MyTradeLabContext())
                {
                    var query = from r in dbContext.Reflections
                                join a in dbContext.TradingAccounts on r.TradingAccountId equals a.TradingAccountId
                                where (isSuperAdmin || a.CreatedBy == callerId)
                                && (filter.TradingAccountId == 0 || r.TradingAccountId == filter.TradingAccountId)
                                && (string.IsNullOrEmpty(filter.Period) || filter.Period == "All" || r.Period == filter.Period)
                                && (!filter.StartDate.HasValue || r.ReflectionDate >= filter.StartDate.Value)
                                && (!filter.EndDate.HasValue || r.ReflectionDate <= filter.EndDate.Value)
                                && r.Status == 1
                                orderby r.ReflectionDate descending
                                select new
                                {
                                    r.ReflectionId,
                                    r.TradingAccountId,
                                    a.AccountName,
                                    r.Period,
                                    r.ReflectionDate,
                                    r.Rating,
                                    r.Title,
                                    r.ReflectionText,
                                    r.WhatWentWell,
                                    r.LessonsLearned,
                                    r.AreasForImprovement,
                                    r.CreatedDate
                                };

                    var list = query.ToList();

                    // Period statistics summary
                    var stats = new
                    {
                        DailyCount = dbContext.Reflections.Count(x => (isSuperAdmin || x.TradingAccount.CreatedBy == callerId) && (filter.TradingAccountId == 0 || x.TradingAccountId == filter.TradingAccountId) && x.Period == "Daily" && x.Status == 1),
                        WeeklyCount = dbContext.Reflections.Count(x => (isSuperAdmin || x.TradingAccount.CreatedBy == callerId) && (filter.TradingAccountId == 0 || x.TradingAccountId == filter.TradingAccountId) && x.Period == "Weekly" && x.Status == 1),
                        MonthlyCount = dbContext.Reflections.Count(x => (isSuperAdmin || x.TradingAccount.CreatedBy == callerId) && (filter.TradingAccountId == 0 || x.TradingAccountId == filter.TradingAccountId) && x.Period == "Monthly" && x.Status == 1),
                        QuarterlyCount = dbContext.Reflections.Count(x => (isSuperAdmin || x.TradingAccount.CreatedBy == callerId) && (filter.TradingAccountId == 0 || x.TradingAccountId == filter.TradingAccountId) && x.Period == "Quarterly" && x.Status == 1),
                        AverageRating = list.Count > 0 ? Math.Round(list.Average(x => x.Rating), 1) : 0
                    };

                    return Request.CreateResponse(HttpStatusCode.OK, new { Data = list, Stats = stats, Message = ConstantData.SuccessMessage, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("saveReflection")]
        [JwtAuthentication]
        public HttpResponseMessage SaveReflection(RequestModel requestModel)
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
                var model = JsonConvert.DeserializeObject<SaveReflectionRequest>(rawJson);
                if (model == null)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Invalid reflection request payload", StatusCode = 400 });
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

                    Reflection item = null;
                    if (model.ReflectionId > 0)
                    {
                        item = dbContext.Reflections.FirstOrDefault(r => r.ReflectionId == model.ReflectionId);
                        if (item == null)
                        {
                            return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Reflection not found", StatusCode = 404 });
                        }
                        item.TradingAccountId = model.TradingAccountId;
                        item.Period = model.Period ?? "Daily";
                        item.ReflectionDate = model.ReflectionDate;
                        item.Rating = model.Rating;
                        item.Title = model.Title;
                        item.ReflectionText = model.ReflectionText;
                        item.WhatWentWell = model.WhatWentWell;
                        item.LessonsLearned = model.LessonsLearned;
                        item.AreasForImprovement = model.AreasForImprovement;
                        item.UpdatedBy = callerId;
                        item.UpdatedDate = DateTime.UtcNow;
                    }
                    else
                    {
                        item = new Reflection
                        {
                            TradingAccountId = model.TradingAccountId,
                            Period = model.Period ?? "Daily",
                            ReflectionDate = model.ReflectionDate,
                            Rating = model.Rating,
                            Title = model.Title,
                            ReflectionText = model.ReflectionText,
                            WhatWentWell = model.WhatWentWell,
                            LessonsLearned = model.LessonsLearned,
                            AreasForImprovement = model.AreasForImprovement,
                            Status = 1,
                            CreatedBy = callerId,
                            CreatedDate = DateTime.UtcNow
                        };
                        dbContext.Reflections.Add(item);
                    }

                    dbContext.SaveChanges();
                    return Request.CreateResponse(HttpStatusCode.OK, new { ReflectionId = item.ReflectionId, Message = ConstantData.SuccessMessage, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("deleteReflection")]
        [JwtAuthentication]
        public HttpResponseMessage DeleteReflection(RequestModel requestModel)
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
                var model = JsonConvert.DeserializeObject<SaveReflectionRequest>(rawJson);
                if (model == null || model.ReflectionId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "ReflectionId is required.", StatusCode = 400 });
                }

                using (var dbContext = new MyTradeLabContext())
                {
                    var item = dbContext.Reflections.FirstOrDefault(r => r.ReflectionId == model.ReflectionId);
                    if (item == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Reflection not found", StatusCode = 404 });
                    }
                    if (!isSuperAdmin && item.TradingAccount != null && item.TradingAccount.CreatedBy != callerId)
                    {
                        return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: You do not own this reflection.", StatusCode = 403 });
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
