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
    [RoutePrefix("api/TradingAccount")]
    public class TradingAccountController : ApiController
    {
        [HttpPost]
        [Route("TradingAccountList")]
        [JwtAuthentication]
        public HttpResponseMessage TradingAccountList(RequestModel requestModel)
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
                TradingAccount model = JsonConvert.DeserializeObject<TradingAccount>(decryptData) ?? new TradingAccount();

                using (MyTradeLabContext dbContext = new MyTradeLabContext())
                {
                    var list = (from a in dbContext.TradingAccounts
                                where (isSuperAdmin || a.CreatedBy == callerId)
                                && (model.TradingAccountId == a.TradingAccountId || model.TradingAccountId == 0)
                                && (model.Status == 0 ? a.Status == (byte)Status.Active : model.Status == a.Status)
                                orderby a.TradingAccountId descending
                                select new
                                {
                                    a.TradingAccountId,
                                    a.AccountName,
                                    a.Broker,
                                    a.AccountNumber,
                                    a.ServerName,
                                    a.AccountType,
                                    a.InitialBalance,
                                    a.CurrentBalance,
                                    a.CurrentEquity,
                                    a.Currency,
                                    a.Status,
                                    a.CreatedBy,
                                    a.CreatedDate,
                                    a.UpdatedDate,
                                    TradeCount = a.Trades.Count()
                                }).ToList();

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        TradingAccountList = list,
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
        [Route("saveTradingAccount")]
        [JwtAuthentication]
        public HttpResponseMessage SaveTradingAccount(RequestModel requestModel)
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
                TradingAccount model = JsonConvert.DeserializeObject<TradingAccount>(decryptData);
                if (model == null)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Invalid trading account payload.", StatusCode = 400 });
                }

                using (MyTradeLabContext dbContext = new MyTradeLabContext())
                {
                    TradingAccount account = null;
                    if (model.TradingAccountId > 0)
                    {
                        account = dbContext.TradingAccounts.FirstOrDefault(x => x.TradingAccountId == model.TradingAccountId);
                        if (account == null)
                        {
                            return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Trading Account not found.", StatusCode = 404 });
                        }

                        if (!isSuperAdmin && account.CreatedBy != callerId)
                        {
                            return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: You do not own this trading account.", StatusCode = 403 });
                        }

                        account.AccountName = model.AccountName;
                        account.Broker = model.Broker;
                        account.AccountNumber = model.AccountNumber;
                        account.ServerName = model.ServerName;
                        account.AccountType = model.AccountType;
                        account.InitialBalance = model.InitialBalance;
                        account.CurrentBalance = model.CurrentBalance;
                        account.CurrentEquity = model.CurrentEquity;
                        account.Currency = string.IsNullOrEmpty(model.Currency) ? "USD" : model.Currency;
                        account.Status = model.Status;
                        account.UpdatedBy = callerId;
                        account.UpdatedDate = DateTime.Now;
                    }
                    else
                    {
                        account = model;
                        if (string.IsNullOrEmpty(account.Currency))
                            account.Currency = "USD";
                        if (account.Status == 0)
                            account.Status = (byte)Status.Active;

                        account.CreatedBy = callerId;
                        account.UpdatedBy = callerId;
                        account.CreatedDate = DateTime.Now;
                        account.UpdatedDate = DateTime.Now;

                        dbContext.TradingAccounts.Add(account);
                    }

                    dbContext.SaveChanges();

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        TradingAccountId = account.TradingAccountId,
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
        [Route("deleteTradingAccount")]
        [JwtAuthentication]
        public HttpResponseMessage DeleteTradingAccount(RequestModel requestModel)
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
                TradingAccount model = JsonConvert.DeserializeObject<TradingAccount>(decryptData);
                if (model == null || model.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Invalid trading account ID.", StatusCode = 400 });
                }

                using (MyTradeLabContext dbContext = new MyTradeLabContext())
                {
                    var account = dbContext.TradingAccounts.FirstOrDefault(x => x.TradingAccountId == model.TradingAccountId);
                    if (account != null)
                    {
                        if (!isSuperAdmin && account.CreatedBy != callerId)
                        {
                            return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: You do not own this trading account.", StatusCode = 403 });
                        }

                        // Hard delete: remove ALL related entities first, then delete the account
                        dbContext.Trades.RemoveRange(account.Trades);
                        dbContext.AccountRules.RemoveRange(account.AccountRules);
                        dbContext.Mt5Deals.RemoveRange(account.Mt5Deals);
                        dbContext.Mt5Orders.RemoveRange(account.Mt5Orders);
                        dbContext.Mt5Positions.RemoveRange(account.Mt5Positions);
                        dbContext.AccountSnapshots.RemoveRange(account.AccountSnapshots);
                        dbContext.SyncHistories.RemoveRange(account.SyncHistories);
                        dbContext.PreMarketPlans.RemoveRange(account.PreMarketPlans);
                        dbContext.Reflections.RemoveRange(account.Reflections);
                        dbContext.StudyEntries.RemoveRange(account.StudyEntries);
                        dbContext.TradingGoals.RemoveRange(account.TradingGoals);

                        // Remove MetaApi/DeltaExchange linked accounts if any
                        var metaAccounts = dbContext.MetaApiAccounts.Where(x => x.TradingAccountId == account.TradingAccountId).ToList();
                        dbContext.MetaApiAccounts.RemoveRange(metaAccounts);
                        var deltaAccounts = dbContext.DeltaExchangeAccounts.Where(x => x.TradingAccountId == account.TradingAccountId).ToList();
                        dbContext.DeltaExchangeAccounts.RemoveRange(deltaAccounts);

                        dbContext.TradingAccounts.Remove(account);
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

        public class UpdateNameRequest
        {
            public int TradingAccountId { get; set; }
            public string AccountName { get; set; }
        }

        [HttpPost]
        [Route("UpdateAccountName")]
        [JwtAuthentication]
        public HttpResponseMessage UpdateAccountName(RequestModel requestModel)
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
                var req = JsonConvert.DeserializeObject<UpdateNameRequest>(rawJson);
                if (req == null || req.TradingAccountId <= 0 || string.IsNullOrWhiteSpace(req.AccountName))
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradingAccountId and AccountName are required.", StatusCode = 400 });
                }

                using (MyTradeLabContext dbContext = new MyTradeLabContext())
                {
                    var account = dbContext.TradingAccounts.FirstOrDefault(x => x.TradingAccountId == req.TradingAccountId);
                    if (account == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Account not found", StatusCode = 404 });
                    }
                    if (!isSuperAdmin && account.CreatedBy != callerId)
                    {
                        return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: You do not own this account.", StatusCode = 403 });
                    }

                    account.AccountName = req.AccountName.Trim();
                    account.UpdatedBy = callerId;
                    account.UpdatedDate = DateTime.UtcNow;
                    dbContext.SaveChanges();

                    return Request.CreateResponse(HttpStatusCode.OK, new { AccountName = account.AccountName, Message = ConstantData.SuccessMessage, StatusCode = 200 });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }
    }
}
