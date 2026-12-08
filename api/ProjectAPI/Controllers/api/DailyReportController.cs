using System;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using Newtonsoft.Json;
using Project;
using ProjectAPI.Security;
using ProjectAPI.Services.Reporting;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/reports/daily")]
    public class DailyReportController : ApiController
    {
        public class GenerateReportRequest
        {
            [JsonProperty("date")]
            public DateTime? Date { get; set; }

            [JsonProperty("tradingAccountId")]
            public int? TradingAccountId { get; set; }
        }

        [HttpPost]
        [Route("generate")]
        [JwtAuthentication]
        public HttpResponseMessage GenerateDailyReport(object payload)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                GenerateReportRequest req = null;
                if (payload != null)
                {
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
                                    raw = CryptoJs.Decrypt(reqStr, CryptoJs.key, CryptoJs.iv);
                                }
                                else raw = reqStr;
                            }
                        }
                        catch { }
                    }
                    req = JsonConvert.DeserializeObject<GenerateReportRequest>(raw);
                }

                var result = DailyPerformanceReportingService.Instance.GenerateDailyReport(
                    callerId,
                    req?.Date,
                    req?.TradingAccountId);

                return Request.CreateResponse(HttpStatusCode.OK, result);
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpGet]
        [Route("history")]
        [JwtAuthentication]
        public HttpResponseMessage GetHistory(int limit = 30)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                var list = DailyPerformanceReportingService.Instance.GetDailyReports(callerId, limit);
                return Request.CreateResponse(HttpStatusCode.OK, list);
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("sweep")]
        [JwtAuthentication]
        public HttpResponseMessage TriggerScheduledSweep()
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                var sweepResult = DailyReportBackgroundScheduler.ExecuteScheduledSweep();
                return Request.CreateResponse(HttpStatusCode.OK, sweepResult);
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.InternalServerError, new { Message = ex.Message, StatusCode = 500 });
            }
        }
    }
}
