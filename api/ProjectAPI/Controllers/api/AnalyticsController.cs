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
    [RoutePrefix("api/Analytics")]
    public class AnalyticsController : ApiController
    {
        public class AnalyticsFilterRequest
        {
            public int TradingAccountId { get; set; }
            public string Symbol { get; set; }
            public DateTime? StartDate { get; set; }
            public DateTime? EndDate { get; set; }
            public int? TimezoneOffsetMinutes { get; set; }
        }

        private static DateTime ToDisplayTime(DateTime dt, string source, int? timezoneOffsetMinutes)
        {
            if (timezoneOffsetMinutes.HasValue && (source == "DeltaExchange" || source == "MetaApi" || source == "CSV"))
            {
                var utc = dt.Kind == DateTimeKind.Utc ? dt : DateTime.SpecifyKind(dt, DateTimeKind.Utc);
                // JS getTimezoneOffset() returns (UTC - local) in minutes, e.g. -330 for IST (+05:30)
                return utc.AddMinutes(-timezoneOffsetMinutes.Value);
            }
            return dt;
        }

        [HttpPost]
        [Route("DashboardMetrics")]
        [JwtAuthentication]
        public HttpResponseMessage DashboardMetrics(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                var isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                var decryptData = CryptoJs.Decrypt(requestModel.request, CryptoJs.key, CryptoJs.iv);
                var filter = JsonConvert.DeserializeObject<AnalyticsFilterRequest>(decryptData) ?? new AnalyticsFilterRequest();

                using (var dbContext = new MyTradeLabContext())
                {
                    var rawTrades = (from t in dbContext.Trades
                                join a in dbContext.TradingAccounts on t.TradingAccountId equals a.TradingAccountId
                                where (isSuperAdmin || a.CreatedBy == callerId)
                                && (filter.TradingAccountId != 0 || a.Status == 1)
                                && (filter.TradingAccountId == 0 || t.TradingAccountId == filter.TradingAccountId)
                                && (string.IsNullOrEmpty(filter.Symbol) || t.Symbol == filter.Symbol)
                                && t.ClosePrice != null && t.ClosePrice > 0m
                                && t.CloseTime != null
                                && !t.IsIncomplete
                                && t.Status != 0
                                orderby t.CloseTime ascending
                                select new
                                {
                                    t.TradeId,
                                    t.TradingAccountId,
                                    a.AccountName,
                                    a.InitialBalance,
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
                                    t.Fee,
                                    t.NetProfit,
                                    t.GrossProfit,
                                    t.RMultiple,
                                    t.SetupStrategy,
                                    t.SessionName,
                                    t.Source,
                                    t.Notes
                                }).ToList();

                    var trades = rawTrades
                        .Where(x => string.IsNullOrEmpty(x.Notes) || (!x.Notes.Contains("<!--HOLDING:OPEN_POSITION-->") && !x.Notes.Contains("\"status\":\"OPEN\"")))
                        .Where(x =>
                        {
                            DateTime displayClose = ToDisplayTime(x.CloseTime ?? x.OpenTime, x.Source, filter.TimezoneOffsetMinutes);
                            if (filter.StartDate.HasValue && displayClose < filter.StartDate.Value) return false;
                            if (filter.EndDate.HasValue && displayClose > filter.EndDate.Value) return false;
                            return true;
                        })
                        .ToList();

                    // Reference starting balance
                    decimal startingBalance = 5000m;
                    if (filter.TradingAccountId > 0)
                    {
                        var acc = dbContext.TradingAccounts.FirstOrDefault(x => x.TradingAccountId == filter.TradingAccountId);
                        if (acc != null && acc.InitialBalance > 0) startingBalance = acc.InitialBalance;
                        else if (acc != null && acc.Currency == "INR") startingBalance = 500m;
                    }
                    else
                    {
                        var userAccs = dbContext.TradingAccounts.Where(x => (isSuperAdmin || x.CreatedBy == callerId) && x.Status == 1).ToList();
                        if (userAccs.Any(x => x.InitialBalance > 0))
                        {
                            startingBalance = userAccs.Sum(x => x.InitialBalance);
                        }
                        else if (userAccs.Any(x => x.Currency == "INR"))
                        {
                            startingBalance = 500m;
                        }
                    }

                    // Convert to domain trades for Centralized RiskEngine calculations
                    var domainTrades = trades.Select(x => new Trade
                    {
                        TradeId = x.TradeId,
                        TradingAccountId = x.TradingAccountId,
                        Symbol = x.Symbol,
                        TradeType = x.TradeType,
                        Volume = x.Volume,
                        OpenPrice = x.OpenPrice,
                        ClosePrice = x.ClosePrice,
                        StopLoss = x.StopLoss,
                        TakeProfit = x.TakeProfit,
                        OpenTime = x.OpenTime,
                        CloseTime = x.CloseTime,
                        Commission = x.Commission,
                        Swap = x.Swap,
                        Fee = x.Fee,
                        NetProfit = x.NetProfit,
                        GrossProfit = x.GrossProfit,
                        RMultiple = x.RMultiple,
                        SetupStrategy = x.SetupStrategy,
                        SessionName = x.SessionName,
                        Source = x.Source
                    }).ToList();

                    var aggMetrics = RiskEngine.CalculateAggregateMetrics(domainTrades, startingBalance);

                    int totalTrades = aggMetrics.TotalTrades;
                    int winningTrades = aggMetrics.WinningTrades;
                    int losingTrades = aggMetrics.LosingTrades;
                    int breakEvenTrades = aggMetrics.BreakevenTrades;

                    decimal winRate = aggMetrics.WinRate;
                    decimal lossRate = aggMetrics.LossRate;
                    decimal grossProfit = aggMetrics.GrossProfit;
                    decimal grossLoss = aggMetrics.GrossLoss;
                    decimal netProfit = aggMetrics.NetProfit;
                    decimal profitFactor = aggMetrics.ProfitFactor;
                    decimal avgWin = aggMetrics.AverageWin;
                    decimal avgLoss = aggMetrics.AverageLoss;
                    decimal expectancy = aggMetrics.Expectancy;
                    decimal avgRMultiple = aggMetrics.AverageRMultiple;

                    // Drawdown and equity curve calculation
                    decimal currentRunningEquity = startingBalance;
                    decimal highWaterMark = startingBalance;
                    decimal maxDrawdownAmount = 0;
                    decimal maxDrawdownPercent = 0;

                    var equityCurve = new List<object>();
                    equityCurve.Add(new
                    {
                        Date = trades.Count > 0 ? trades[0].OpenTime.AddMinutes(-5) : DateTime.Now,
                        Equity = startingBalance,
                        PnL = 0m,
                        TradeId = 0
                    });

                    int currentStreak = 0;
                    int maxWinStreak = 0;
                    int maxLossStreak = 0;
                    int tempWinStreak = 0;
                    int tempLossStreak = 0;

                    foreach (var tr in trades)
                    {
                        currentRunningEquity += tr.NetProfit;
                        if (currentRunningEquity > highWaterMark)
                        {
                            highWaterMark = currentRunningEquity;
                        }

                        decimal currentDdAmount = highWaterMark - currentRunningEquity;
                        decimal currentDdPct = highWaterMark > 0 ? (currentDdAmount / highWaterMark) * 100 : 0;

                        if (currentDdAmount > maxDrawdownAmount) maxDrawdownAmount = currentDdAmount;
                        if (currentDdPct > maxDrawdownPercent) maxDrawdownPercent = currentDdPct;

                        bool isWin = tr.NetProfit > 0m;
                        bool isLoss = tr.NetProfit < 0m;

                        if (isWin)
                        {
                            tempWinStreak++;
                            tempLossStreak = 0;
                            if (tempWinStreak > maxWinStreak) maxWinStreak = tempWinStreak;
                        }
                        else if (isLoss)
                        {
                            tempLossStreak++;
                            tempWinStreak = 0;
                            if (tempLossStreak > maxLossStreak) maxLossStreak = tempLossStreak;
                        }
                        else
                        {
                            tempWinStreak = 0;
                            tempLossStreak = 0;
                        }

                        equityCurve.Add(new
                        {
                            Date = tr.CloseTime ?? tr.OpenTime,
                            Equity = Math.Round(currentRunningEquity, 2),
                            PnL = tr.NetProfit,
                            TradeId = tr.TradeId
                        });
                    }

                    if (trades.Count > 0)
                    {
                        var last = trades.Last();
                        if (last.NetProfit > 0) currentStreak = tempWinStreak;
                        else if (last.NetProfit < 0) currentStreak = -tempLossStreak;
                    }

                    // Distribution by Symbol
                    var bySymbol = trades.GroupBy(x => x.Symbol).Select(g => new
                    {
                        Symbol = g.Key,
                        Count = g.Count(),
                        NetProfit = Math.Round(g.Sum(x => x.NetProfit), 2),
                        WinRate = Math.Round((decimal)g.Count(x => x.NetProfit > 0) / g.Count() * 100, 1)
                    }).OrderByDescending(x => x.Count).ToList();

                    // Distribution by Direction (Buy vs Sell)
                    var byDirection = trades.GroupBy(x => x.TradeType).Select(g => new
                    {
                        Direction = g.Key == 1 ? "Buy" : "Sell",
                        Count = g.Count(),
                        NetProfit = Math.Round(g.Sum(x => x.NetProfit), 2),
                        WinRate = Math.Round((decimal)g.Count(x => x.NetProfit > 0) / g.Count() * 100, 1)
                    }).ToList();

                    // Distribution by Day of Week
                    var byDay = trades.GroupBy(x => x.OpenTime.DayOfWeek.ToString()).Select(g => new
                    {
                        Day = g.Key,
                        Count = g.Count(),
                        NetProfit = Math.Round(g.Sum(x => x.NetProfit), 2),
                        WinRate = Math.Round((decimal)g.Count(x => x.NetProfit > 0) / g.Count() * 100, 1)
                    }).ToList();

                    // Daily win rate calculation using consistent display dates
                    var dailyGroups = trades.GroupBy(x => ToDisplayTime(x.CloseTime ?? x.OpenTime, x.Source, filter.TimezoneOffsetMinutes).Date).ToList();
                    int totalTradingDays = dailyGroups.Count;
                    int profitableDays = dailyGroups.Count(g => Math.Round(g.Sum(x => x.NetProfit), 2) > 0m);
                    decimal dailyWinRate = totalTradingDays > 0 ? Math.Round(((decimal)profitableDays / totalTradingDays) * 100, 2) : 0;

                    decimal bestTrade = trades.Count > 0 ? trades.Max(x => x.NetProfit) : 0;
                    decimal worstTrade = trades.Count > 0 ? trades.Min(x => x.NetProfit) : 0;

                    // Monthly calendar daily PnL map
                    var calendarDays = dailyGroups.Select(g =>
                    {
                        decimal dayNet = Math.Round(g.Sum(x => x.NetProfit), 2);
                        int dayCount = g.Count();
                        int dayWins = g.Count(x => x.NetProfit > 0m);
                        int dayLosses = g.Count(x => x.NetProfit < 0m);
                        int dayBreakevens = g.Count(x => x.NetProfit == 0m);
                        decimal dayWr = dayCount > 0 ? Math.Round(((decimal)dayWins / dayCount) * 100m, 2) : 0m;
                        return new
                        {
                            Date = g.Key.ToString("yyyy-MM-dd"),
                            NetProfit = dayNet,
                            TradeCount = dayCount,
                            WinCount = dayWins,
                            LossCount = dayLosses,
                            BreakevenCount = dayBreakevens,
                            WinRate = dayWr,
                            IsProfitable = dayNet > 0m,
                            IsLoss = dayNet < 0m,
                            IsBreakeven = dayNet == 0m
                        };
                    }).OrderBy(x => x.Date).ToList();

                    // Model Performance Breakdown Table
                    var modelPerformance = trades
                        .GroupBy(x => !string.IsNullOrEmpty(x.SetupStrategy) ? x.SetupStrategy : "Discretionary")
                        .Select(g =>
                        {
                            int mTotal = g.Count();
                            int mWins = g.Count(x => x.NetProfit > 0);
                            decimal mWinRate = mTotal > 0 ? Math.Round(((decimal)mWins / mTotal) * 100, 1) : 0;
                            decimal mNetProfit = Math.Round(g.Sum(x => x.NetProfit), 2);
                            decimal mGrossWin = g.Where(x => x.NetProfit > 0).Sum(x => x.NetProfit);
                            decimal mGrossLoss = Math.Abs(g.Where(x => x.NetProfit < 0).Sum(x => x.NetProfit));
                            decimal mProfitFactor = mGrossLoss > 0 ? Math.Round(mGrossWin / mGrossLoss, 2) : (mGrossWin > 0 ? mGrossWin : 0);
                            var mRList = g.Where(x => x.RMultiple.HasValue).Select(x => x.RMultiple.Value).ToList();
                            decimal mAvgR = mRList.Count > 0 ? Math.Round(mRList.Average(), 2) : 0;
                            decimal mAvgWin = mWins > 0 ? Math.Round(mGrossWin / mWins, 2) : 0;
                            int mLosses = g.Count(x => x.NetProfit < 0);
                            decimal mAvgLoss = mLosses > 0 ? Math.Round(mGrossLoss / mLosses, 2) : 0;

                            return new
                            {
                                Model = g.Key,
                                ModelName = g.Key,
                                TotalTrades = mTotal,
                                WinRate = mWinRate,
                                NetProfit = mNetProfit,
                                AverageRMultiple = mAvgR,
                                ProfitFactor = mProfitFactor,
                                AverageWin = mAvgWin,
                                AverageLoss = mAvgLoss,
                                BestTrade = g.Max(x => x.NetProfit),
                                WorstTrade = g.Min(x => x.NetProfit)
                            };
                        }).OrderByDescending(x => x.TotalTrades).ToList();

                    // Account Summary metrics
                    TradingAccount targetAccount = null;
                    if (filter.TradingAccountId > 0)
                    {
                        targetAccount = dbContext.TradingAccounts.FirstOrDefault(x => x.TradingAccountId == filter.TradingAccountId);
                    }
                    else
                    {
                        targetAccount = dbContext.TradingAccounts.FirstOrDefault(x => (isSuperAdmin || x.CreatedBy == callerId) && x.Status == 1);
                    }

                    string accName = targetAccount?.AccountName ?? "All Accounts";
                    decimal accStartBal = targetAccount?.InitialBalance > 0 ? targetAccount.InitialBalance : startingBalance;
                    decimal accCurrentBal = targetAccount != null && targetAccount.CurrentBalance > 0 ? targetAccount.CurrentBalance : (accStartBal + netProfit);
                    decimal accFloating = targetAccount != null ? targetAccount.FloatingProfit : 0;
                    decimal accCurrentEq = targetAccount != null && targetAccount.CurrentEquity > 0 ? targetAccount.CurrentEquity : (accCurrentBal + accFloating);
                    decimal accReturnPct = accStartBal > 0 ? Math.Round((netProfit / accStartBal) * 100, 2) : 0;

                    // Funded-Account Daily Loss & Drawdown Calculation
                    DateTime todayUtc = DateTime.UtcNow.Date;
                    DateTime todayLocal = filter.TimezoneOffsetMinutes.HasValue
                        ? DateTime.UtcNow.AddMinutes(-filter.TimezoneOffsetMinutes.Value).Date
                        : DateTime.Today;

                    // Identify trades closed today in user's display timezone
                    var todayTrades = trades.Where(x => {
                        DateTime dt = ToDisplayTime(x.CloseTime ?? x.OpenTime, x.Source, filter.TimezoneOffsetMinutes);
                        return filter.TimezoneOffsetMinutes.HasValue
                            ? dt.Date == todayLocal
                            : (dt.Date == todayUtc || dt.Date == todayLocal);
                    }).ToList();

                    decimal todayNetRealizedPnL = todayTrades.Sum(x => x.NetProfit);
                    decimal todayClosedLoss = todayTrades.Where(x => x.NetProfit < 0).Sum(x => Math.Abs(x.NetProfit));

                    // Account daily starting baseline: Balance prior to today's closed executions
                    decimal dailyStartingEquity = accCurrentBal - todayNetRealizedPnL;
                    if (dailyStartingEquity <= 0) dailyStartingEquity = accStartBal > 0 ? accStartBal : startingBalance;

                    // Check if an opening snapshot exists for today
                    int? targetAccId = targetAccount?.TradingAccountId;
                    DateTime startOfDay = todayLocal < todayUtc ? todayLocal : todayUtc;
                    DateTime endOfDay = (todayLocal > todayUtc ? todayLocal : todayUtc).AddDays(1);

                    var todaySnapshot = dbContext.AccountSnapshots
                        .Where(s => (!targetAccId.HasValue || s.TradingAccountId == targetAccId.Value) 
                                 && s.SnapshotTimeUtc >= startOfDay 
                                 && s.SnapshotTimeUtc < endOfDay)
                        .OrderBy(s => s.SnapshotTimeUtc)
                        .FirstOrDefault();

                    if (todaySnapshot != null && todaySnapshot.Equity > 0)
                    {
                        dailyStartingEquity = todaySnapshot.Equity;
                    }

                    // Daily Drawdown: Intraday equity drop from the daily baseline to current equity
                    decimal dailyDrawdownAmount = 0m;
                    if (accCurrentEq < dailyStartingEquity)
                    {
                        dailyDrawdownAmount = dailyStartingEquity - accCurrentEq;
                    }
                    else if (todayNetRealizedPnL < 0)
                    {
                        dailyDrawdownAmount = Math.Abs(todayNetRealizedPnL);
                    }

                    decimal dailyDrawdownPct = dailyStartingEquity > 0 
                        ? Math.Round((dailyDrawdownAmount / dailyStartingEquity) * 100m, 2) 
                        : 0m;

                    var accountSummary = new
                    {
                        AccountName = accName,
                        StartingBalance = Math.Round(accStartBal, 2),
                        CurrentBalance = Math.Round(accCurrentBal, 2),
                        CurrentEquity = Math.Round(accCurrentEq, 2),
                        TotalRealizedPnL = Math.Round(netProfit, 2),
                        FloatingPnL = Math.Round(accFloating, 2),
                        MaxDrawdown = Math.Round(maxDrawdownAmount, 2),
                        MaxDrawdownPercent = Math.Round(maxDrawdownPercent, 2),
                        DailyDrawdown = Math.Round(dailyDrawdownAmount, 2),
                        DailyDrawdownPercent = dailyDrawdownPct,
                        DailyStartingEquity = Math.Round(dailyStartingEquity, 2),
                        DailyRealizedPnL = Math.Round(todayNetRealizedPnL, 2),
                        DailyClosedLoss = Math.Round(todayClosedLoss, 2),
                        AccountReturnPercent = accReturnPct
                    };

                    // Session Breakdown
                    var bySession = trades
                        .GroupBy(x => !string.IsNullOrEmpty(x.SessionName) ? x.SessionName : "Unspecified")
                        .Select(g => new
                        {
                            Session = g.Key,
                            Count = g.Count(),
                            NetProfit = Math.Round(g.Sum(x => x.NetProfit), 2),
                            WinRate = Math.Round((decimal)g.Count(x => x.NetProfit > 0) / g.Count() * 100, 1)
                        }).ToList();

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Metrics = new
                        {
                            TotalTrades = totalTrades,
                            WinningTrades = winningTrades,
                            LosingTrades = losingTrades,
                            BreakEvenTrades = breakEvenTrades,
                            WinRate = winRate,
                            DailyWinRate = dailyWinRate,
                            LossRate = lossRate,
                            GrossProfit = Math.Round(grossProfit, 2),
                            GrossLoss = Math.Round(grossLoss, 2),
                            NetProfit = Math.Round(netProfit, 2),
                            ProfitFactor = profitFactor,
                            AverageWin = avgWin,
                            AverageLoss = avgLoss,
                            BestTrade = Math.Round(bestTrade, 2),
                            WorstTrade = Math.Round(worstTrade, 2),
                            Expectancy = expectancy,
                            AverageRMultiple = avgRMultiple,
                            MaxDrawdownAmount = Math.Round(maxDrawdownAmount, 2),
                            MaxDrawdownPercent = Math.Round(maxDrawdownPercent, 2),
                            MaxWinStreak = maxWinStreak,
                            MaxLossStreak = maxLossStreak,
                            CurrentStreak = currentStreak,
                            StartingBalance = Math.Round(accStartBal, 2),
                            HighWaterMark = Math.Round(highWaterMark, 2)
                        },
                        EquityCurve = equityCurve,
                        CalendarDays = calendarDays,
                        ModelPerformance = modelPerformance,
                        AccountSummary = accountSummary,
                        TradeBreakdown = new
                        {
                            WinningCount = winningTrades,
                            LosingCount = losingTrades,
                            BreakEvenCount = breakEvenTrades,
                            LongWinRate = byDirection.FirstOrDefault(d => d.Direction == "Buy")?.WinRate ?? 0m,
                            ShortWinRate = byDirection.FirstOrDefault(d => d.Direction == "Sell")?.WinRate ?? 0m,
                            BySymbol = bySymbol,
                            ByDirection = byDirection,
                            ByDay = byDay,
                            BySession = bySession
                        },
                        BySymbol = bySymbol,
                        ByDirection = byDirection,
                        ByDay = byDay,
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
