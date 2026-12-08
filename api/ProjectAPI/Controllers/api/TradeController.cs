using System;
using System.Collections.Generic;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Web;
using System.Web.Http;
using Newtonsoft.Json;
using Project;
using ProjectAPI.Models;
using ProjectAPI.Security;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/Trade")]
    public class TradeController : ApiController
    {
        [HttpPost]
        [Route("TradeList")]
        [JwtAuthentication]
        public HttpResponseMessage TradeList(RequestModel requestModel)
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
                Trade model = JsonConvert.DeserializeObject<Trade>(decryptData) ?? new Trade();

                using (MyTradeLabContext dbContext = new MyTradeLabContext())
                {
                    string symbolFilter = string.IsNullOrWhiteSpace(model.Symbol) ? null : model.Symbol.Trim().ToUpperInvariant();
                    var rawList = (from t in dbContext.Trades
                                join a in dbContext.TradingAccounts on t.TradingAccountId equals a.TradingAccountId
                                where (isSuperAdmin || a.CreatedBy == callerId)
                                && t.Status != 0
                                && (model.TradeId == t.TradeId || model.TradeId == 0)
                                && (model.TradingAccountId == t.TradingAccountId || model.TradingAccountId == 0)
                                && (model.Status == t.Status || model.Status == 0)
                                && (symbolFilter == null || (t.Symbol != null && t.Symbol.ToUpper().Contains(symbolFilter)))
                                orderby t.OpenTime descending
                                select new
                                {
                                    t.TradeId,
                                    t.TradingAccountId,
                                    a.AccountName,
                                    a.AccountNumber,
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
                                    t.Status,
                                    t.CreatedDate,
                                    t.UpdatedDate,
                                    t.PositionTicket,
                                    t.GrossProfit,
                                    t.Fee,
                                    t.EntryVolume,
                                    t.ExitVolume,
                                    t.RemainingVolume,
                                    t.TradeDurationSeconds,
                                    t.IsAggregated,
                                    t.IsIncomplete,
                                    t.Source,
                                    t.ExitDetailsJson,
                                    t.MistakeTags,
                                    t.StrategyId,
                                    t.PreMarketPlanId,
                                    t.Protocol,
                                    t.PerformanceRating,
                                    t.RiskChecklistJson,
                                    t.TradeChecklistJson,
                                    t.Confluences,
                                    t.TradeManagement,
                                    t.TradeNotes
                                }).ToList();

                    var list = rawList.Select(t =>
                    {
                        bool isUtcSource = t.Source == "DeltaExchange" || t.Source == "MetaApi";
                        string cleanMistakes = t.MistakeTags;
                        if (t.Source == "DeltaExchange"
                            && !string.IsNullOrWhiteSpace(cleanMistakes)
                            && string.Equals(cleanMistakes.Trim(), "OVERLEVERAGED", StringComparison.OrdinalIgnoreCase)
                            && (!t.RMultiple.HasValue || t.RMultiple.Value > -2.0m))
                        {
                            cleanMistakes = null;
                        }

                        if (string.IsNullOrWhiteSpace(cleanMistakes))
                        {
                            bool hasSl = t.StopLoss.HasValue && t.StopLoss.Value > 0m;
                            bool hasTp = t.TakeProfit.HasValue && t.TakeProfit.Value > 0m;
                            if (t.RMultiple.HasValue && t.RMultiple.Value <= -2.0m)
                                cleanMistakes = "OVERLEVERAGED";
                            else if (t.NetProfit > 0m && hasSl && hasTp)
                                cleanMistakes = "SL_TP_DISCIPLINED";
                            else if (hasSl && t.NetProfit >= 0m)
                                cleanMistakes = "SL_PROTECTED";
                            else if (t.NetProfit > 0m)
                                cleanMistakes = "DISCIPLINED";
                            else if (t.NetProfit < 0m && !hasSl)
                                cleanMistakes = "NO_STOP_LOSS";
                            else if (t.NetProfit < 0m)
                                cleanMistakes = "CONTROLLED_LOSS";
                        }

                        return new
                        {
                            t.TradeId,
                            t.TradingAccountId,
                            t.AccountName,
                            t.AccountNumber,
                            t.Symbol,
                            t.TradeType,
                            t.Volume,
                            t.OpenPrice,
                            t.ClosePrice,
                            t.StopLoss,
                            t.TakeProfit,
                            OpenTime = isUtcSource ? DateTime.SpecifyKind(t.OpenTime, DateTimeKind.Utc) : t.OpenTime,
                            CloseTime = (isUtcSource && t.CloseTime.HasValue) ? DateTime.SpecifyKind(t.CloseTime.Value, DateTimeKind.Utc) : t.CloseTime,
                            t.Commission,
                            t.Swap,
                            t.NetProfit,
                            t.RMultiple,
                            t.SetupStrategy,
                            t.SessionName,
                            t.ScreenshotUrl,
                            t.Notes,
                            t.Status,
                            t.CreatedDate,
                            t.UpdatedDate,
                            t.PositionTicket,
                            t.GrossProfit,
                            t.Fee,
                            t.EntryVolume,
                            t.ExitVolume,
                            t.RemainingVolume,
                            t.TradeDurationSeconds,
                            t.IsAggregated,
                            t.IsIncomplete,
                            t.Source,
                            t.ExitDetailsJson,
                            MistakeTags = cleanMistakes,
                            t.StrategyId,
                            t.PreMarketPlanId,
                            t.Protocol,
                            t.PerformanceRating,
                            t.RiskChecklistJson,
                            t.TradeChecklistJson,
                            t.Confluences,
                            t.TradeManagement,
                            t.TradeNotes
                        };
                    }).ToList();

                    // Institutional Position Reconciliation:
                    // Only completed closed trades (ClosePrice > 0, CloseTime != null, !IsIncomplete, not open holding) are counted towards realized performance metrics.
                    var completedList = list.Where(x =>
                        x.Status != 0
                        && !x.IsIncomplete
                        && x.ClosePrice.HasValue && x.ClosePrice.Value > 0m
                        && x.CloseTime.HasValue
                        && (string.IsNullOrEmpty(x.Notes) || (!x.Notes.Contains("<!--HOLDING:OPEN_POSITION-->") && !x.Notes.Contains("\"status\":\"OPEN\"")))
                    ).ToList();

                    decimal grossProfit = Math.Round(completedList.Where(x => x.NetProfit > 0m).Sum(x => x.NetProfit), 2);
                    decimal netProfit = Math.Round(completedList.Sum(x => x.NetProfit), 2);
                    decimal grossLoss = Math.Round(Math.Abs(completedList.Where(x => x.NetProfit < 0m).Sum(x => x.NetProfit)), 2);
                    decimal profitFactor = grossLoss > 0m ? Math.Round(grossProfit / grossLoss, 2) : (grossProfit > 0m ? 99.99m : 0m);

                    int winCount = completedList.Count(x => x.NetProfit > 0m);
                    int lossCount = completedList.Count(x => x.NetProfit < 0m);
                    int breakevenCount = completedList.Count(x => x.NetProfit == 0m);

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        TradeList = list,
                        TotalTrades = completedList.Count,
                        TotalPnL = netProfit,
                        GrossProfit = grossProfit,
                        GrossLoss = grossLoss,
                        ProfitFactor = profitFactor,
                        WinCount = winCount,
                        LossCount = lossCount,
                        BreakevenCount = breakevenCount,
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
        [Route("saveTrade")]
        [JwtAuthentication]
        public HttpResponseMessage SaveTrade(RequestModel requestModel)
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
                Trade model = JsonConvert.DeserializeObject<Trade>(decryptData);
                if (model == null)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Invalid trade data payload.", StatusCode = 400 });
                }

                using (MyTradeLabContext dbContext = new MyTradeLabContext())
                {
                    // Authorize access to destination trading account
                    var account = dbContext.TradingAccounts.FirstOrDefault(x => x.TradingAccountId == model.TradingAccountId);
                    if (account == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Trading Account not found.", StatusCode = 404 });
                    }

                    if (!isSuperAdmin && account.CreatedBy != callerId)
                    {
                        return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: You do not own this trading account.", StatusCode = 403 });
                    }

                    if (!string.IsNullOrEmpty(model.ScreenshotUrl) && model.ScreenshotUrl.StartsWith("data:image"))
                    {
                        model.ScreenshotUrl = Utils.SaveFile(model.ScreenshotUrl, "TradeScreenshots", ".png");
                    }

                    // Validate trade integrity fields before persistence
                    if (string.IsNullOrWhiteSpace(model.Symbol))
                    {
                        return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Symbol is required.", StatusCode = 400 });
                    }
                    if (model.TradeType != 1 && model.TradeType != 2)
                    {
                        return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradeType must be 1 (Buy) or 2 (Sell).", StatusCode = 400 });
                    }
                    if (model.Volume <= 0m)
                    {
                        return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Volume must be greater than zero.", StatusCode = 400 });
                    }
                    if (model.OpenPrice <= 0m)
                    {
                        return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Entry/Open price must be greater than zero.", StatusCode = 400 });
                    }
                    if (model.ClosePrice.HasValue && model.ClosePrice.Value <= 0m)
                    {
                        return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Exit/Close price must be greater than zero.", StatusCode = 400 });
                    }
                    if (model.OpenTime != default(DateTime) && model.CloseTime.HasValue && model.CloseTime.Value < model.OpenTime)
                    {
                        return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Exit time cannot precede Entry time.", StatusCode = 400 });
                    }

                    Trade trade = null;
                    bool wasPreviouslyClosed = false;
                    decimal previousNetProfit = 0m;

                    if (model.TradeId > 0)
                    {
                        trade = dbContext.Trades.FirstOrDefault(x => x.TradeId == model.TradeId);
                        if (trade == null)
                        {
                            return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Trade not found.", StatusCode = 404 });
                        }

                        if (!isSuperAdmin && trade.TradingAccount != null && trade.TradingAccount.CreatedBy != callerId)
                        {
                            return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: You do not own this trade.", StatusCode = 403 });
                        }

                        wasPreviouslyClosed = trade.CloseTime.HasValue && trade.ClosePrice.HasValue;
                        previousNetProfit = trade.NetProfit;

                        trade.TradingAccountId = model.TradingAccountId;
                        trade.Symbol = model.Symbol.Trim().ToUpperInvariant();
                        trade.TradeType = model.TradeType;
                        trade.Volume = model.Volume;
                        trade.OpenPrice = model.OpenPrice;
                        trade.ClosePrice = model.ClosePrice;
                        trade.StopLoss = model.StopLoss;
                        trade.TakeProfit = model.TakeProfit;
                        trade.OpenTime = model.OpenTime;
                        trade.CloseTime = model.CloseTime;
                        trade.Commission = model.Commission;
                        trade.Swap = model.Swap;
                        trade.Fee = model.Fee;
                        trade.NetProfit = model.NetProfit;
                        trade.RMultiple = model.RMultiple;
                        trade.SetupStrategy = model.SetupStrategy;
                        trade.SessionName = model.SessionName;
                        if (!string.IsNullOrEmpty(model.ScreenshotUrl)) trade.ScreenshotUrl = model.ScreenshotUrl;
                        trade.Notes = model.Notes;
                        trade.Status = model.Status;
                        if (!string.IsNullOrEmpty(model.MistakeTags)) trade.MistakeTags = model.MistakeTags;
                        if (model.StrategyId.HasValue) trade.StrategyId = model.StrategyId;
                        trade.PreMarketPlanId = model.PreMarketPlanId;
                        trade.Protocol = model.Protocol;
                        trade.PerformanceRating = model.PerformanceRating;
                        trade.RiskChecklistJson = model.RiskChecklistJson;
                        trade.TradeChecklistJson = model.TradeChecklistJson;
                        trade.Confluences = model.Confluences;
                        trade.TradeManagement = model.TradeManagement;
                        trade.TradeNotes = model.TradeNotes;
                        trade.UpdatedBy = callerId;
                        trade.UpdatedDate = DateTime.Now;
                    }
                    else
                    {
                        trade = model;
                        trade.Symbol = model.Symbol.Trim().ToUpperInvariant();
                        if (trade.Status == 0)
                            trade.Status = (byte)Status.Active;
                        if (trade.OpenTime == default(DateTime))
                            trade.OpenTime = DateTime.Now;

                        trade.CreatedBy = callerId;
                        trade.UpdatedBy = callerId;
                        trade.CreatedDate = DateTime.Now;
                        trade.UpdatedDate = DateTime.Now;

                        dbContext.Trades.Add(trade);
                    }

                    // Keep GrossProfit consistent without double-counting Commission/Swap/Fee
                    if (trade.ClosePrice.HasValue && trade.ClosePrice.Value > 0m)
                    {
                        if (!trade.CloseTime.HasValue)
                        {
                            trade.CloseTime = trade.OpenTime;
                        }
                        if (trade.GrossProfit == 0m && trade.NetProfit != 0m)
                        {
                            trade.GrossProfit = Math.Round(trade.NetProfit - trade.Commission - trade.Swap - trade.Fee, 2);
                        }
                    }
                    else
                    {
                        // Open position: realized NetProfit and GrossProfit stay 0
                        trade.NetProfit = 0m;
                        trade.GrossProfit = 0m;
                    }

                    if (trade.RMultiple == null && trade.StopLoss.HasValue && trade.StopLoss.Value > 0 && trade.ClosePrice.HasValue)
                    {
                        decimal risk = Math.Abs(trade.OpenPrice - trade.StopLoss.Value);
                        if (risk > 0)
                        {
                            decimal reward = trade.TradeType == 1
                                ? (trade.ClosePrice.Value - trade.OpenPrice)
                                : (trade.OpenPrice - trade.ClosePrice.Value);
                            trade.RMultiple = Math.Round(reward / risk, 2);
                        }
                    }

                    dbContext.SaveChanges();

                    bool isNowClosed = trade.CloseTime.HasValue && trade.ClosePrice.HasValue;
                    decimal balanceDelta = 0m;
                    if (!wasPreviouslyClosed && isNowClosed)
                    {
                        balanceDelta = trade.NetProfit;
                    }
                    else if (wasPreviouslyClosed && isNowClosed)
                    {
                        balanceDelta = trade.NetProfit - previousNetProfit;
                    }
                    else if (wasPreviouslyClosed && !isNowClosed)
                    {
                        balanceDelta = -previousNetProfit;
                    }

                    if (balanceDelta != 0m)
                    {
                        account.CurrentBalance += balanceDelta;
                        account.CurrentEquity = account.CurrentBalance + account.FloatingProfit;
                        account.UpdatedDate = DateTime.Now;
                        dbContext.SaveChanges();
                    }

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        TradeId = trade.TradeId,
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
        [Route("deleteTrade")]
        [JwtAuthentication]
        public HttpResponseMessage DeleteTrade(RequestModel requestModel)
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
                Trade model = JsonConvert.DeserializeObject<Trade>(decryptData);
                if (model == null || model.TradeId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Invalid trade ID.", StatusCode = 400 });
                }

                using (MyTradeLabContext dbContext = new MyTradeLabContext())
                {
                    var trade = dbContext.Trades.FirstOrDefault(x => x.TradeId == model.TradeId);
                    if (trade != null)
                    {
                        if (!isSuperAdmin && trade.TradingAccount != null && trade.TradingAccount.CreatedBy != callerId)
                        {
                            return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: You do not own this trade.", StatusCode = 403 });
                        }

                        dbContext.Trades.Remove(trade);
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

        [HttpPost]
        [Route("BulkImportTrades")]
        [JwtAuthentication]
        public HttpResponseMessage BulkImportTrades(RequestModel requestModel)
        {
            try
            {
                // Assert zero live broker execution invariant
                ExecutionGuard.AssertExecutionProhibited();

                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);

                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new {
                        Message = "Unauthorized: Valid user credentials required.",
                        StatusCode = 401,
                        ImportedCount = 0
                    });
                }

                var decryptData = CryptoJs.Decrypt(requestModel.request, CryptoJs.key, CryptoJs.iv);
                var payload = JsonConvert.DeserializeObject<BulkImportRequest>(decryptData);
                if (payload == null || payload.Trades == null || payload.Trades.Count == 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new {
                        Message = "No trades provided for import.",
                        StatusCode = 400,
                        ImportedCount = 0
                    });
                }

                if (payload.TradingAccountId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new {
                        Message = "Invalid destination trading account ID.",
                        StatusCode = 400,
                        ImportedCount = 0
                    });
                }

                using (MyTradeLabContext dbContext = new MyTradeLabContext())
                {
                    var account = dbContext.TradingAccounts.FirstOrDefault(x => x.TradingAccountId == payload.TradingAccountId);
                    if (account == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.NotFound, new {
                            Message = "Destination trading account not found.",
                            StatusCode = 404,
                            ImportedCount = 0
                        });
                    }

                    // Authorize caller against target trading account
                    var authDecision = BulkImportEngine.AuthorizeImport(
                        callerId,
                        true, // Caller verified active by JwtAuthenticationAttribute
                        isSuperAdmin,
                        account
                    );

                    if (!authDecision.IsAuthorized)
                    {
                        return Request.CreateResponse(HttpStatusCode.Forbidden, new {
                            Message = authDecision.Message,
                            StatusCode = 403,
                            ImportedCount = 0,
                            TotalSubmitted = payload.Trades.Count
                        });
                    }

                    using (var transaction = dbContext.Database.BeginTransaction())
                    {
                        try
                        {
                            var existingTrades = dbContext.Trades
                                .Where(t => t.TradingAccountId == payload.TradingAccountId)
                                .ToList();

                            int duplicateCount = 0;
                            List<string> validationErrors;
                            var acceptedTrades = BulkImportEngine.ProcessTradeBatch(
                                account,
                                payload.Trades,
                                existingTrades,
                                callerId, // Stamped directly from server-side authenticated identity
                                out duplicateCount,
                                out validationErrors,
                                enforceStrictValidation: true
                            );

                            // Invariant: Historical closed trade imports MUST NOT alter TradingAccount.CurrentBalance
                            // or TradingAccount.CurrentEquity. Existing balances and floating equity are preserved.
                            if (acceptedTrades.Count > 0)
                            {
                                dbContext.Trades.AddRange(acceptedTrades);
                                dbContext.SaveChanges();
                            }

                            transaction.Commit();

                            return Request.CreateResponse(HttpStatusCode.OK, new {
                                ImportedCount = acceptedTrades.Count,
                                DuplicateCount = duplicateCount,
                                InvalidCount = validationErrors.Count,
                                ValidationErrors = validationErrors,
                                TotalSubmitted = payload.Trades.Count,
                                Message = ConstantData.SuccessMessage,
                                StatusCode = 200
                            });
                        }
                        catch (Exception ex)
                        {
                            transaction.Rollback();
                            return Request.CreateResponse(HttpStatusCode.InternalServerError, new {
                                Message = "An internal error occurred during trade persistence: " + ex.Message,
                                StatusCode = 500,
                                ImportedCount = 0,
                                TotalSubmitted = payload.Trades.Count
                            });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new {
                    Message = ex.Message,
                    StatusCode = 400,
                    ImportedCount = 0
                });
            }
        }

        [HttpPost]
        [Route("InspectExcelSheets")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> InspectExcelSheets()
        {
            try
            {
                ExecutionGuard.AssertExecutionProhibited();
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized: Valid user credentials required.", StatusCode = 401 });
                }

                if (!Request.Content.IsMimeMultipartContent())
                {
                    return Request.CreateResponse(HttpStatusCode.UnsupportedMediaType, new { Message = "Unsupported media type. Multipart/form-data expected.", StatusCode = 415 });
                }

                var provider = new MultipartMemoryStreamProvider();
                await Request.Content.ReadAsMultipartAsync(provider);

                var fileContent = provider.Contents.FirstOrDefault(c => !string.IsNullOrEmpty(c.Headers.ContentDisposition?.FileName));
                if (fileContent == null)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "No file was attached in the multipart request.", StatusCode = 400 });
                }

                string fileName = fileContent.Headers.ContentDisposition.FileName.Trim('\"');
                byte[] fileBytes = await fileContent.ReadAsByteArrayAsync();
                if (fileBytes.Length == 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Attached file is empty (0 bytes).", StatusCode = 400 });
                }

                if (!ExcelImportEngine.IsExcelFile(fileBytes, fileName))
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "The attached file is not a supported .xls or .xlsx Excel workbook.", StatusCode = 400 });
                }

                var sheets = ExcelImportEngine.InspectSheets(fileBytes, fileName);
                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    Success = true,
                    FileName = fileName,
                    FileSizeKb = Math.Round(fileBytes.Length / 1024.0, 1),
                    Worksheets = sheets,
                    StatusCode = 200
                });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("UploadCsv")]
        [JwtAuthentication]
        public async Task<HttpResponseMessage> UploadCsv()
        {
            try
            {
                ExecutionGuard.AssertExecutionProhibited();
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);

                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized: Valid user credentials required.", StatusCode = 401 });
                }

                if (!Request.Content.IsMimeMultipartContent())
                {
                    return Request.CreateResponse(HttpStatusCode.UnsupportedMediaType, new { Message = "Unsupported media type. Multipart/form-data expected.", StatusCode = 415 });
                }

                // Enforce max upload size limit: 20MB
                const long maxSizeBytes = 20 * 1024 * 1024;
                if (Request.Content.Headers.ContentLength.HasValue && Request.Content.Headers.ContentLength.Value > maxSizeBytes)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "File size exceeds the 20MB upload limit.", StatusCode = 400 });
                }

                var provider = new MultipartMemoryStreamProvider();
                await Request.Content.ReadAsMultipartAsync(provider);

                int tradingAccountId = 0;
                bool isPreviewOnly = false;
                int timezoneOffsetHours = 0;
                string worksheetName = null;
                string selectedIndicesStr = null;

                // Read parameters from multipart form fields
                foreach (var item in provider.Contents)
                {
                    string name = item.Headers.ContentDisposition?.Name?.Trim('\"');
                    if (string.Equals(name, "tradingAccountId", StringComparison.OrdinalIgnoreCase))
                    {
                        string str = await item.ReadAsStringAsync();
                        int.TryParse(str, out tradingAccountId);
                    }
                    else if (string.Equals(name, "previewOnly", StringComparison.OrdinalIgnoreCase))
                    {
                        string str = await item.ReadAsStringAsync();
                        bool.TryParse(str, out isPreviewOnly);
                    }
                    else if (string.Equals(name, "timezoneOffsetHours", StringComparison.OrdinalIgnoreCase))
                    {
                        string str = await item.ReadAsStringAsync();
                        int.TryParse(str, out timezoneOffsetHours);
                    }
                    else if (string.Equals(name, "worksheetName", StringComparison.OrdinalIgnoreCase))
                    {
                        worksheetName = await item.ReadAsStringAsync();
                    }
                    else if (string.Equals(name, "selectedIndices", StringComparison.OrdinalIgnoreCase))
                    {
                        selectedIndicesStr = await item.ReadAsStringAsync();
                    }
                }

                var fileContent = provider.Contents.FirstOrDefault(c => !string.IsNullOrEmpty(c.Headers.ContentDisposition?.FileName));
                if (fileContent == null)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "No file was attached in the multipart request.", StatusCode = 400 });
                }

                string fileName = fileContent.Headers.ContentDisposition.FileName.Trim('\"');
                string ext = Path.GetExtension(fileName).ToLowerInvariant();
                var allowedExts = new[] { ".csv", ".tsv", ".txt", ".html", ".htm", ".xlsx", ".xls" };
                if (!allowedExts.Contains(ext))
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = $"File extension '{ext}' is not supported. Supported extensions: .csv, .tsv, .txt, .html, .htm, .xlsx, .xls.", StatusCode = 400 });
                }

                byte[] fileBytes = await fileContent.ReadAsByteArrayAsync();
                if (fileBytes.Length == 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Attached file is empty (0 bytes).", StatusCode = 400 });
                }

                using (var db = new MyTradeLabContext())
                {
                    TradingAccount account = null;
                    if (tradingAccountId > 0)
                    {
                        account = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == tradingAccountId);
                    }
                    else
                    {
                        account = db.TradingAccounts.FirstOrDefault(a => (isSuperAdmin || a.CreatedBy == callerId) && a.Status == (byte)Status.Active);
                    }

                    if (account == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Target destination trading account not found.", StatusCode = 400 });
                    }

                    var auth = BulkImportEngine.AuthorizeImport(callerId, true, isSuperAdmin, account);
                    if (!auth.IsAuthorized)
                    {
                        return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = auth.Message, StatusCode = 403 });
                    }

                    // Multi-format ingestion supporting NPOI Excel (.xls & .xlsx), OpenXML, SpreadsheetML, HTML, and delimited CSV/TSV
                    CsvParseResult parseResult;
                    if (ExcelImportEngine.IsExcelFile(fileBytes, fileName))
                    {
                        parseResult = ExcelImportEngine.ParseExcel(fileBytes, fileName, account.TradingAccountId, worksheetName, timezoneOffsetHours);
                    }
                    else
                    {
                        parseResult = Mt5CsvParser.ParseBytes(fileBytes, fileName, account.TradingAccountId, timezoneOffsetHours);
                    }

                    // If zero valid trades were parsed and errors exist, fail fast with explicit line-level feedback
                    if (parseResult.Summary.ValidTradesCount == 0 && parseResult.Summary.FailedRowsCount > 0 && !isPreviewOnly)
                    {
                        string firstErr = parseResult.Summary.Errors.FirstOrDefault()?.ErrorMessage ?? "No valid trades could be extracted from the provided file.";
                        return Request.CreateResponse(HttpStatusCode.BadRequest, new
                        {
                            Success = false,
                            Message = firstErr,
                            Summary = parseResult.Summary,
                            StatusCode = 400
                        });
                    }

                    var existingTrades = db.Trades.Where(t => t.TradingAccountId == account.TradingAccountId).ToList();
                    int duplicateCount = 0;
                    List<string> validationErrors;
                    var acceptedTrades = BulkImportEngine.ProcessTradeBatch(
                        account,
                        parseResult.Trades,
                        existingTrades,
                        callerId,
                        out duplicateCount,
                        out validationErrors,
                        enforceStrictValidation: true);
                    parseResult.Summary.DuplicateCount = duplicateCount;
                    if (validationErrors.Count > 0)
                    {
                        parseResult.Summary.FailedRowsCount += validationErrors.Count;
                        foreach (var errMsg in validationErrors.Take(20))
                        {
                            parseResult.Summary.Errors.Add(new CsvImportRowError
                            {
                                RowNumber = 0,
                                RawLine = fileName,
                                ErrorMessage = errMsg
                            });
                        }
                    }

                    if (isPreviewOnly)
                    {
                        return Request.CreateResponse(HttpStatusCode.OK, new
                        {
                            Success = true,
                            IsPreview = true,
                            FileName = fileName,
                            FileSizeKb = Math.Round(fileBytes.Length / 1024.0, 1),
                            DetectedFormat = parseResult.Summary.DetectedFormat,
                            SelectedWorksheet = parseResult.Summary.SelectedWorksheet,
                            Summary = parseResult.Summary,
                            ColumnMappings = parseResult.Summary.ColumnMappings,
                            Worksheets = parseResult.Summary.AvailableWorksheets,
                            PreviewTrades = acceptedTrades.Take(100).Select((t, index) => new
                            {
                                Index = index,
                                TicketId = t.TicketId,
                                t.Symbol,
                                TradeType = t.TradeType == 1 ? "BUY" : "SELL",
                                t.Volume,
                                t.OpenPrice,
                                t.ClosePrice,
                                t.OpenTime,
                                t.CloseTime,
                                t.Commission,
                                t.Swap,
                                t.NetProfit,
                                t.RMultiple,
                                t.Notes
                            }),
                            Adjustments = parseResult.Adjustments,
                            StatusCode = 200
                        });
                    }

                    // If specific indices were selected by trader from the preview, filter to only those
                    if (!string.IsNullOrWhiteSpace(selectedIndicesStr))
                    {
                        var selectedIndexSet = new HashSet<int>(
                            selectedIndicesStr.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                                              .Select(s => int.TryParse(s, out int i) ? i : -1)
                                              .Where(i => i >= 0)
                        );
                        if (selectedIndexSet.Count > 0)
                        {
                            acceptedTrades = acceptedTrades.Where((t, index) => selectedIndexSet.Contains(index)).ToList();
                        }
                    }

                    using (var tx = db.Database.BeginTransaction())
                    {
                        try
                        {
                            if (acceptedTrades.Count > 0)
                            {
                                db.Trades.AddRange(acceptedTrades);
                                db.SaveChanges();
                            }

                            // Preserve existing account balance and equity on historical trade imports.
                            // Only initialize InitialBalance/CurrentBalance if the account has no initial balance yet and deposits were explicitly imported.
                            var deposits = parseResult.Adjustments
                                .Where(a => string.Equals(a.Type, "deposit", StringComparison.OrdinalIgnoreCase))
                                .ToList();

                            if (account.InitialBalance <= 0 && deposits.Count > 0)
                            {
                                decimal totalRealizedPnL = db.Trades
                                    .Where(t => t.TradingAccountId == account.TradingAccountId && t.Status != 0 && !t.IsIncomplete && t.CloseTime != null)
                                    .Select(t => (decimal?)t.NetProfit)
                                    .DefaultIfEmpty(0m)
                                    .Sum() ?? 0m;
                                decimal totalDeposits = deposits.Sum(a => a.Amount);
                                decimal totalWithdrawals = parseResult.Adjustments
                                    .Where(a => string.Equals(a.Type, "withdrawal", StringComparison.OrdinalIgnoreCase))
                                    .Sum(a => a.Amount);

                                account.InitialBalance = deposits.First().Amount;
                                if (account.CurrentBalance <= 0)
                                {
                                    account.CurrentBalance = totalDeposits + totalRealizedPnL - totalWithdrawals;
                                    account.CurrentEquity = account.CurrentBalance + account.FloatingProfit;
                                }
                                account.UpdatedDate = DateTime.Now;
                                db.SaveChanges();
                            }

                            // Preserve import audit trail in SyncHistory
                            db.SyncHistories.Add(new SyncHistory
                            {
                                TradingAccountId = account.TradingAccountId,
                                SyncType = ExcelImportEngine.IsExcelFile(fileBytes, fileName) ? "Excel_Import" : "CSV_Import",
                                StartTimeUtc = DateTime.UtcNow,
                                EndTimeUtc = DateTime.UtcNow,
                                Status = "Completed",
                                DealsFetched = parseResult.Summary.TotalRowsRead,
                                TradesAggregated = acceptedTrades.Count,
                                ErrorMessage = parseResult.Summary.FailedRowsCount > 0
                                    ? $"{duplicateCount} duplicates skipped, {parseResult.Summary.FailedRowsCount} invalid rows ({fileName})"
                                    : $"Imported {acceptedTrades.Count}, skipped {duplicateCount} duplicates ({fileName})"
                            });
                            db.SaveChanges();

                            tx.Commit();

                            return Request.CreateResponse(HttpStatusCode.OK, new
                            {
                                Success = true,
                                IsPreview = false,
                                FileName = fileName,
                                ImportedCount = acceptedTrades.Count,
                                DuplicateCount = duplicateCount,
                                Summary = parseResult.Summary,
                                Message = $"Successfully imported {acceptedTrades.Count} trades ({duplicateCount} duplicates skipped, {parseResult.Summary.FailedRowsCount} invalid rows).",
                                StatusCode = 200
                            });
                        }
                        catch (Exception ex)
                        {
                            tx.Rollback();
                            return Request.CreateResponse(HttpStatusCode.InternalServerError, new
                            {
                                Success = false,
                                Message = "Database error persisting imported trades: " + ex.Message,
                                StatusCode = 500
                            });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Success = false, Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpPost]
        [Route("UploadScreenshot")]
        [JwtAuthentication]
        public HttpResponseMessage UploadScreenshot(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);

                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized: Invalid or missing token.", StatusCode = 401 });
                }

                string rawJson = requestModel.request;
                if (!string.IsNullOrWhiteSpace(rawJson) && !rawJson.TrimStart().StartsWith("{"))
                {
                    rawJson = CryptoJs.Decrypt(rawJson, CryptoJs.key, CryptoJs.iv);
                }

                var payload = JsonConvert.DeserializeObject<ScreenshotUploadDto>(rawJson);
                if (payload == null || payload.TradeId <= 0 || string.IsNullOrWhiteSpace(payload.ScreenshotUrl))
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradeId and ScreenshotUrl are required.", StatusCode = 400 });
                }

                using (MyTradeLabContext dbContext = new MyTradeLabContext())
                {
                    var trade = dbContext.Trades.FirstOrDefault(t => t.TradeId == payload.TradeId);
                    if (trade == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Trade not found.", StatusCode = 404 });
                    }

                    if (!isSuperAdmin && trade.TradingAccount != null && trade.TradingAccount.CreatedBy != callerId)
                    {
                        return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: You do not own this trade.", StatusCode = 403 });
                    }

                    trade.ScreenshotUrl = payload.ScreenshotUrl;
                    trade.UpdatedBy = callerId;
                    trade.UpdatedDate = DateTime.UtcNow;

                    dbContext.SaveChanges();

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        TradeId = trade.TradeId,
                        ScreenshotUrl = trade.ScreenshotUrl,
                        Message = "Screenshot attached successfully.",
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
        [Route("UpdateTags")]
        [JwtAuthentication]
        public HttpResponseMessage UpdateTags(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);

                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized: Invalid or missing token.", StatusCode = 401 });
                }

                string rawJson = requestModel.request;
                if (!string.IsNullOrWhiteSpace(rawJson) && !rawJson.TrimStart().StartsWith("{"))
                {
                    rawJson = CryptoJs.Decrypt(rawJson, CryptoJs.key, CryptoJs.iv);
                }

                var payload = JsonConvert.DeserializeObject<TradeTagUpdateDto>(rawJson);
                if (payload == null || payload.TradeId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "TradeId is required.", StatusCode = 400 });
                }

                using (MyTradeLabContext dbContext = new MyTradeLabContext())
                {
                    var trade = dbContext.Trades.FirstOrDefault(t => t.TradeId == payload.TradeId);
                    if (trade == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Trade not found.", StatusCode = 404 });
                    }

                    if (!isSuperAdmin && trade.TradingAccount != null && trade.TradingAccount.CreatedBy != callerId)
                    {
                        return Request.CreateResponse(HttpStatusCode.Forbidden, new { Message = "Access Denied: You do not own this trade.", StatusCode = 403 });
                    }

                    if (!string.IsNullOrWhiteSpace(payload.SetupStrategy))
                    {
                        trade.SetupStrategy = payload.SetupStrategy.Trim();
                    }

                    if (!string.IsNullOrWhiteSpace(payload.SessionName))
                    {
                        trade.SessionName = payload.SessionName.Trim();
                    }

                    if (!string.IsNullOrWhiteSpace(payload.MistakeTag))
                    {
                        string mistakeMarker = $"[Mistake: {payload.MistakeTag.Trim()}]";
                        if (string.IsNullOrWhiteSpace(trade.Notes))
                        {
                            trade.Notes = mistakeMarker;
                        }
                        else if (!trade.Notes.Contains(mistakeMarker))
                        {
                            trade.Notes = $"{trade.Notes} | {mistakeMarker}";
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(payload.Notes))
                    {
                        trade.Notes = payload.Notes;
                    }

                    trade.UpdatedBy = callerId;
                    trade.UpdatedDate = DateTime.UtcNow;

                    dbContext.SaveChanges();

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        TradeId = trade.TradeId,
                        SetupStrategy = trade.SetupStrategy,
                        SessionName = trade.SessionName,
                        Notes = trade.Notes,
                        Message = "Trade tags updated successfully.",
                        StatusCode = 200
                    });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        public class ScreenshotUploadDto
        {
            public int TradeId { get; set; }
            public string ScreenshotUrl { get; set; }
        }

        public class TradeTagUpdateDto
        {
            public int TradeId { get; set; }
            public string MistakeTag { get; set; }
            public string SetupStrategy { get; set; }
            public string SessionName { get; set; }
            public string Notes { get; set; }
        }
    }
}
