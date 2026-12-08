using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using Newtonsoft.Json;
using Project;
using ProjectAPI.Models;
using ProjectAPI.Security;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/Study")]
    public class StudyController : ApiController
    {
        public class StudyFilterRequest
        {
            public int TradingAccountId { get; set; }
            public string SessionType { get; set; } // All, Asia, London, NYAM, NY Lunch, NYPM, Daily, Weekly, Monthly
            public string SearchQuery { get; set; }
            public DateTime? StartDate { get; set; }
            public DateTime? EndDate { get; set; }
        }

        public class SaveStudyRequest
        {
            public int StudyEntryId { get; set; }
            public int TradingAccountId { get; set; }
            public DateTime EntryDate { get; set; }
            public string SessionType { get; set; }
            public string Title { get; set; }
            public string Description { get; set; }
            public string ChartScreenshotUrl { get; set; }
        }

        [HttpPost]
        [Route("StudyList")]
        [JwtAuthentication]
        public HttpResponseMessage StudyList(RequestModel requestModel)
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
                var filter = JsonConvert.DeserializeObject<StudyFilterRequest>(rawJson) ?? new StudyFilterRequest();

                using (var dbContext = new MyTradeLabContext())
                {
                    var query = from s in dbContext.StudyEntries
                                join a in dbContext.TradingAccounts on s.TradingAccountId equals a.TradingAccountId
                                where (isSuperAdmin || a.CreatedBy == callerId)
                                && (filter.TradingAccountId == 0 || s.TradingAccountId == filter.TradingAccountId)
                                && (string.IsNullOrEmpty(filter.SessionType) || filter.SessionType == "All" || s.SessionType == filter.SessionType || (filter.SessionType == "New York" && (s.SessionType == "NYAM" || s.SessionType == "NY Lunch" || s.SessionType == "NYPM")))
                                && (!filter.StartDate.HasValue || s.EntryDate >= filter.StartDate.Value)
                                && (!filter.EndDate.HasValue || s.EntryDate <= filter.EndDate.Value)
                                && (string.IsNullOrEmpty(filter.SearchQuery) || s.Title.Contains(filter.SearchQuery) || s.Description.Contains(filter.SearchQuery))
                                && s.Status == 1
                                orderby s.EntryDate descending
                                select new
                                {
                                    s.StudyEntryId,
                                    s.TradingAccountId,
                                    a.AccountName,
                                    s.EntryDate,
                                    s.SessionType,
                                    s.Title,
                                    s.Description,
                                    s.ChartScreenshotUrl,
                                    s.CreatedDate
                                };

                    var list = query.ToList();
                    return Request.CreateResponse(HttpStatusCode.OK, new { Data = list, Message = ConstantData.SuccessMessage, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("saveStudyEntry")]
        [JwtAuthentication]
        public HttpResponseMessage SaveStudyEntry(RequestModel requestModel)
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
                var model = JsonConvert.DeserializeObject<SaveStudyRequest>(rawJson);
                if (model == null)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Invalid study request payload", StatusCode = 400 });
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

                    string chartUrl = model.ChartScreenshotUrl;
                    if (!string.IsNullOrEmpty(chartUrl) && chartUrl.StartsWith("data:image"))
                    {
                        chartUrl = Utils.SaveFile(chartUrl, "StudyCharts", ".png");
                    }

                    StudyEntry item = null;
                    if (model.StudyEntryId > 0)
                    {
                        item = dbContext.StudyEntries.FirstOrDefault(s => s.StudyEntryId == model.StudyEntryId);
                        if (item == null)
                        {
                            return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Study entry not found", StatusCode = 404 });
                        }
                        item.TradingAccountId = model.TradingAccountId;
                        item.EntryDate = model.EntryDate;
                        item.SessionType = model.SessionType ?? "Daily";
                        item.Title = model.Title;
                        item.Description = model.Description;
                        if (!string.IsNullOrEmpty(chartUrl)) item.ChartScreenshotUrl = chartUrl;
                        item.UpdatedBy = callerId;
                        item.UpdatedDate = DateTime.UtcNow;
                    }
                    else
                    {
                        item = new StudyEntry
                        {
                            TradingAccountId = model.TradingAccountId,
                            EntryDate = model.EntryDate,
                            SessionType = model.SessionType ?? "Daily",
                            Title = model.Title,
                            Description = model.Description,
                            ChartScreenshotUrl = chartUrl,
                            Status = 1,
                            CreatedBy = callerId,
                            CreatedDate = DateTime.UtcNow
                        };
                        dbContext.StudyEntries.Add(item);
                    }

                    dbContext.SaveChanges();
                    return Request.CreateResponse(HttpStatusCode.OK, new { StudyEntryId = item.StudyEntryId, Message = ConstantData.SuccessMessage, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("deleteStudyEntry")]
        [JwtAuthentication]
        public HttpResponseMessage DeleteStudyEntry(RequestModel requestModel)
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
                var model = JsonConvert.DeserializeObject<SaveStudyRequest>(rawJson);
                if (model == null || model.StudyEntryId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "StudyEntryId is required.", StatusCode = 400 });
                }

                using (var dbContext = new MyTradeLabContext())
                {
                    var item = dbContext.StudyEntries.FirstOrDefault(s => s.StudyEntryId == model.StudyEntryId);
                    if (item == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Study entry not found", StatusCode = 404 });
                    }
                    if (!isSuperAdmin && item.TradingAccount != null && item.TradingAccount.CreatedBy != callerId)
                    {
                        return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: You do not own this study entry.", StatusCode = 403 });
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
