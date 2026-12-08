using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web;
using System.Web.Http;
using Newtonsoft.Json;
using Project;
using ProjectAPI.Models;
using ProjectAPI.Security;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/PreMarketPlan")]
    public class PreMarketPlanController : ApiController
    {
        public class PlanFilterRequest
        {
            public int TradingAccountId { get; set; }
            public DateTime? StartDate { get; set; }
            public DateTime? EndDate { get; set; }
        }

        public class SavePlanRequest
        {
            public int PreMarketPlanId { get; set; }
            public int TradingAccountId { get; set; }
            public DateTime PlanDate { get; set; }
            public string Bias { get; set; }
            public string EconomicEvents { get; set; }
            public string Targets { get; set; }
            public string GamePlan { get; set; }
            public string Notes { get; set; }
            public string DailyChartUrl { get; set; }
            public string IntradayChartUrl { get; set; }
        }

        [HttpPost]
        [Route("PlanList")]
        [JwtAuthentication]
        public HttpResponseMessage PlanList(RequestModel requestModel)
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
                var filter = JsonConvert.DeserializeObject<PlanFilterRequest>(rawJson) ?? new PlanFilterRequest();

                using (var dbContext = new MyTradeLabContext())
                {
                    var query = from p in dbContext.PreMarketPlans
                                join a in dbContext.TradingAccounts on p.TradingAccountId equals a.TradingAccountId
                                where (isSuperAdmin || a.CreatedBy == callerId)
                                && (filter.TradingAccountId == 0 || p.TradingAccountId == filter.TradingAccountId)
                                && (!filter.StartDate.HasValue || p.PlanDate >= filter.StartDate.Value)
                                && (!filter.EndDate.HasValue || p.PlanDate <= filter.EndDate.Value)
                                && p.Status == 1
                                orderby p.PlanDate descending
                                select new
                                {
                                    p.PreMarketPlanId,
                                    p.TradingAccountId,
                                    a.AccountName,
                                    p.PlanDate,
                                    p.Bias,
                                    p.EconomicEvents,
                                    p.Targets,
                                    p.GamePlan,
                                    p.Notes,
                                    p.DailyChartUrl,
                                    p.IntradayChartUrl,
                                    p.CreatedDate,
                                    LinkedTrades = (from t in dbContext.Trades
                                                    where t.PreMarketPlanId == p.PreMarketPlanId && t.Status != 0
                                                    select new
                                                    {
                                                        t.TradeId,
                                                        t.Symbol,
                                                        TradeType = t.TradeType == 1 ? "BUY" : "SELL",
                                                        t.Volume,
                                                        t.OpenPrice,
                                                        t.ClosePrice,
                                                        t.NetProfit,
                                                        t.RMultiple
                                                    }).ToList()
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
        [Route("savePlan")]
        [JwtAuthentication]
        public HttpResponseMessage SavePlan(RequestModel requestModel)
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
                var model = JsonConvert.DeserializeObject<SavePlanRequest>(rawJson);
                if (model == null)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Invalid plan request payload", StatusCode = 400 });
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

                    // Handle Base64 screenshots if uploaded directly
                    string dailyChart = model.DailyChartUrl;
                    if (!string.IsNullOrEmpty(dailyChart) && dailyChart.StartsWith("data:image"))
                    {
                        dailyChart = Utils.SaveFile(dailyChart, "PreMarketCharts", ".png");
                    }

                    string intradayChart = model.IntradayChartUrl;
                    if (!string.IsNullOrEmpty(intradayChart) && intradayChart.StartsWith("data:image"))
                    {
                        intradayChart = Utils.SaveFile(intradayChart, "PreMarketCharts", ".png");
                    }

                    PreMarketPlan plan = null;
                    if (model.PreMarketPlanId > 0)
                    {
                        plan = dbContext.PreMarketPlans.FirstOrDefault(p => p.PreMarketPlanId == model.PreMarketPlanId);
                        if (plan == null)
                        {
                            return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Plan not found", StatusCode = 404 });
                        }
                        plan.TradingAccountId = model.TradingAccountId;
                        plan.PlanDate = model.PlanDate;
                        plan.Bias = model.Bias ?? "Neutral";
                        plan.EconomicEvents = model.EconomicEvents;
                        plan.Targets = model.Targets;
                        plan.GamePlan = model.GamePlan;
                        plan.Notes = model.Notes;
                        if (!string.IsNullOrEmpty(dailyChart)) plan.DailyChartUrl = dailyChart;
                        if (!string.IsNullOrEmpty(intradayChart)) plan.IntradayChartUrl = intradayChart;
                        plan.UpdatedBy = callerId;
                        plan.UpdatedDate = DateTime.UtcNow;
                    }
                    else
                    {
                        plan = new PreMarketPlan
                        {
                            TradingAccountId = model.TradingAccountId,
                            PlanDate = model.PlanDate,
                            Bias = model.Bias ?? "Neutral",
                            EconomicEvents = model.EconomicEvents,
                            Targets = model.Targets,
                            GamePlan = model.GamePlan,
                            Notes = model.Notes,
                            DailyChartUrl = dailyChart,
                            IntradayChartUrl = intradayChart,
                            Status = 1,
                            CreatedBy = callerId,
                            CreatedDate = DateTime.UtcNow
                        };
                        dbContext.PreMarketPlans.Add(plan);
                    }

                    dbContext.SaveChanges();
                    return Request.CreateResponse(HttpStatusCode.OK, new { PreMarketPlanId = plan.PreMarketPlanId, Message = ConstantData.SuccessMessage, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("deletePlan")]
        [JwtAuthentication]
        public HttpResponseMessage DeletePlan(RequestModel requestModel)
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
                var model = JsonConvert.DeserializeObject<SavePlanRequest>(rawJson);
                if (model == null || model.PreMarketPlanId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "PreMarketPlanId is required.", StatusCode = 400 });
                }

                using (var dbContext = new MyTradeLabContext())
                {
                    var plan = dbContext.PreMarketPlans.FirstOrDefault(p => p.PreMarketPlanId == model.PreMarketPlanId);
                    if (plan == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Plan not found", StatusCode = 404 });
                    }
                    if (!isSuperAdmin && plan.TradingAccount != null && plan.TradingAccount.CreatedBy != callerId)
                    {
                        return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: You do not own this plan.", StatusCode = 403 });
                    }

                    // Unlink any trades linked to this plan
                    var linkedTrades = dbContext.Trades.Where(t => t.PreMarketPlanId == plan.PreMarketPlanId).ToList();
                    foreach (var tr in linkedTrades)
                    {
                        tr.PreMarketPlanId = null;
                    }

                    plan.Status = 0; // Soft delete
                    plan.UpdatedBy = callerId;
                    plan.UpdatedDate = DateTime.UtcNow;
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
