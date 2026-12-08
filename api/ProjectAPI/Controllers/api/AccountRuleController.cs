using System;
using System.Dynamic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web;
using System.Web.Http;
using Newtonsoft.Json;
using Project;
using ProjectAPI.Security;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/AccountRule")]
    public class AccountRuleController : ApiController
    {
        [HttpPost]
        [Route("AccountRuleList")]
        [JwtAuthentication]
        public HttpResponseMessage AccountRuleList(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);

                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized: Invalid or missing token.", StatusCode = 401 });
                }

                var decryptData = CryptoJs.Decrypt(requestModel.request, CryptoJs.key, CryptoJs.iv);
                AccountRule model = JsonConvert.DeserializeObject<AccountRule>(decryptData) ?? new AccountRule();

                using (MyTradeLabContext dbContext = new MyTradeLabContext())
                {
                    var list = (from r in dbContext.AccountRules
                                join a in dbContext.TradingAccounts on r.TradingAccountId equals a.TradingAccountId
                                where (isSuperAdmin || a.CreatedBy == callerId)
                                && (model.AccountRuleId == r.AccountRuleId || model.AccountRuleId == 0)
                                && (model.TradingAccountId == r.TradingAccountId || model.TradingAccountId == 0)
                                && (model.Status == r.Status || model.Status == 0)
                                select new
                                {
                                    r.AccountRuleId,
                                    r.TradingAccountId,
                                    a.AccountName,
                                    a.AccountNumber,
                                    a.InitialBalance,
                                    a.CurrentBalance,
                                    a.CurrentEquity,
                                    a.Currency,
                                    r.MaxDailyLossPercent,
                                    r.MaxOverallDrawdownPercent,
                                    r.ProfitTargetPercent,
                                    r.MaxDailyLossAmount,
                                    r.MaxOverallDrawdownAmount,
                                    r.ProfitTargetAmount,
                                    r.DailyStartingEquity,
                                    r.Status,
                                    CurrentOverallDrawdown = a.InitialBalance > 0 ? Math.Round(((a.InitialBalance - a.CurrentEquity) / a.InitialBalance) * 100, 2) : 0,
                                    IsOverallDrawdownBreached = r.MaxOverallDrawdownPercent.HasValue && a.InitialBalance > 0 
                                        && (((a.InitialBalance - a.CurrentEquity) / a.InitialBalance) * 100) >= r.MaxOverallDrawdownPercent.Value,
                                    CurrentDailyDrawdown = r.DailyStartingEquity.HasValue && r.DailyStartingEquity.Value > 0
                                        ? Math.Round(((r.DailyStartingEquity.Value - a.CurrentEquity) / r.DailyStartingEquity.Value) * 100, 2) : 0,
                                    IsDailyDrawdownBreached = r.MaxDailyLossPercent.HasValue && r.DailyStartingEquity.HasValue && r.DailyStartingEquity.Value > 0
                                        && (((r.DailyStartingEquity.Value - a.CurrentEquity) / r.DailyStartingEquity.Value) * 100) >= r.MaxDailyLossPercent.Value
                                }).ToList();

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        AccountRuleList = list,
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
        [Route("saveAccountRule")]
        [JwtAuthentication]
        public HttpResponseMessage SaveAccountRule(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);

                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized: Invalid or missing token.", StatusCode = 401 });
                }

                var decryptData = CryptoJs.Decrypt(requestModel.request, CryptoJs.key, CryptoJs.iv);
                AccountRule model = JsonConvert.DeserializeObject<AccountRule>(decryptData);
                if (model == null)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Invalid account rule payload.", StatusCode = 400 });
                }

                using (MyTradeLabContext dbContext = new MyTradeLabContext())
                {
                    var account = dbContext.TradingAccounts.FirstOrDefault(x => x.TradingAccountId == model.TradingAccountId);
                    if (account == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Trading Account not found.", StatusCode = 404 });
                    }

                    if (!isSuperAdmin && account.CreatedBy != callerId)
                    {
                        return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: You do not own this trading account.", StatusCode = 403 });
                    }

                    AccountRule rule = null;
                    if (model.AccountRuleId > 0)
                    {
                        rule = dbContext.AccountRules.FirstOrDefault(x => x.AccountRuleId == model.AccountRuleId);
                        if (rule == null)
                        {
                            return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Account Rule not found.", StatusCode = 404 });
                        }

                        rule.TradingAccountId = model.TradingAccountId;
                        rule.MaxDailyLossPercent = model.MaxDailyLossPercent;
                        rule.MaxOverallDrawdownPercent = model.MaxOverallDrawdownPercent;
                        rule.ProfitTargetPercent = model.ProfitTargetPercent;
                        rule.MaxDailyLossAmount = model.MaxDailyLossAmount;
                        rule.MaxOverallDrawdownAmount = model.MaxOverallDrawdownAmount;
                        rule.ProfitTargetAmount = model.ProfitTargetAmount;
                        rule.DailyStartingEquity = model.DailyStartingEquity;
                        rule.Status = model.Status;
                        rule.UpdatedBy = callerId;
                        rule.UpdatedDate = DateTime.Now;
                    }
                    else
                    {
                        rule = model;
                        if (rule.Status == 0)
                            rule.Status = (byte)Status.Active;

                        rule.CreatedBy = callerId;
                        rule.UpdatedBy = callerId;
                        rule.CreatedDate = DateTime.Now;
                        rule.UpdatedDate = DateTime.Now;

                        dbContext.AccountRules.Add(rule);
                    }

                    dbContext.SaveChanges();

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        AccountRuleId = rule.AccountRuleId,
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
        [Route("deleteAccountRule")]
        [JwtAuthentication]
        public HttpResponseMessage DeleteAccountRule(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);

                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized: Invalid or missing token.", StatusCode = 401 });
                }

                var decryptData = CryptoJs.Decrypt(requestModel.request, CryptoJs.key, CryptoJs.iv);
                AccountRule model = JsonConvert.DeserializeObject<AccountRule>(decryptData);
                if (model == null || model.AccountRuleId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Invalid account rule ID.", StatusCode = 400 });
                }

                using (MyTradeLabContext dbContext = new MyTradeLabContext())
                {
                    var rule = dbContext.AccountRules.FirstOrDefault(x => x.AccountRuleId == model.AccountRuleId);
                    if (rule != null)
                    {
                        if (!isSuperAdmin && rule.TradingAccount != null && rule.TradingAccount.CreatedBy != callerId)
                        {
                            return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: You do not own this account rule.", StatusCode = 403 });
                        }

                        dbContext.AccountRules.Remove(rule);
                        dbContext.SaveChanges();
                    }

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
