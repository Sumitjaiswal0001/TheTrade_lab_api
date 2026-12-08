using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using Newtonsoft.Json;
using Project;
using ProjectAPI.Security;
using ProjectAPI.Services.Risk;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/Risk")]
    public class RiskAnalyticsController : ApiController
    {
        public class RiskAnalysisRequestDto
        {
            public int TradingAccountId { get; set; }
            public decimal StartingBalance { get; set; } = 10000m;
            public int Permutations { get; set; } = 10000;
            public decimal MaxDrawdownThresholdPct { get; set; } = 10.0m;
            public decimal DailyLossLimitPct { get; set; } = 5.0m;
        }

        private static string GetSqlConnectionString()
        {
            var cs = ConfigurationManager.ConnectionStrings["MyTradeLabConnection"];
            if (cs != null && !string.IsNullOrWhiteSpace(cs.ConnectionString))
            {
                return cs.ConnectionString;
            }
            return @"data source=.\SQLEXPRESS01;initial catalog=MyTradeLab;integrated security=True;trustservercertificate=True;MultipleActiveResultSets=True;";
        }

        public static decimal GetPipSize(string symbol)
        {
            if (string.IsNullOrWhiteSpace(symbol)) return 0.0001m;
            string s = symbol.ToUpperInvariant();
            if (s.Contains("JPY")) return 0.01m;
            if (s.Contains("XAU") || s.Contains("GOLD")) return 0.1m;
            if (s.Contains("BTC") || s.Contains("ETH") || s.Contains("US30") || s.Contains("NAS") || s.Contains("SPX")) return 1.0m;
            return 0.0001m;
        }

        public static bool TryComputeGenuineExcursion(
            SqlConnection conn,
            string symbol,
            byte tradeType,
            decimal openPrice,
            decimal closePrice,
            DateTime openTime,
            DateTime closeTime,
            out decimal? mfePrice,
            out decimal? maePrice,
            out decimal? mfePips,
            out decimal? maePips)
        {
            mfePrice = null;
            maePrice = null;
            mfePips = null;
            maePips = null;

            if (openPrice <= 0 || closeTime < openTime || string.IsNullOrWhiteSpace(symbol) || conn == null)
            {
                return false;
            }

            // Convert to Unix epoch seconds matching dbo.HistoricalCandles.TimestampUtc
            long openSec = new DateTimeOffset(openTime.ToUniversalTime()).ToUnixTimeSeconds();
            long closeSec = new DateTimeOffset(closeTime.ToUniversalTime()).ToUnixTimeSeconds();

            if (closeSec < openSec) closeSec = openSec;

            try
            {
                string sql = @"
                    SELECT MIN(Low) AS MinLow, MAX(High) AS MaxHigh, COUNT(*) AS BarCount
                    FROM dbo.HistoricalCandles WITH (NOLOCK)
                    WHERE Symbol = @Symbol 
                      AND TimestampUtc >= @OpenSec 
                      AND TimestampUtc <= @CloseSec;";

                using (var cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@Symbol", symbol.ToUpperInvariant().Trim());
                    cmd.Parameters.AddWithValue("@OpenSec", openSec);
                    cmd.Parameters.AddWithValue("@CloseSec", closeSec);

                    using (var reader = cmd.ExecuteReader())
                    {
                        if (reader.Read() && !reader.IsDBNull(2) && Convert.ToInt32(reader[2]) > 0 && !reader.IsDBNull(0) && !reader.IsDBNull(1))
                        {
                            decimal minLow = Convert.ToDecimal(reader[0]);
                            decimal maxHigh = Convert.ToDecimal(reader[1]);
                            decimal pipSize = GetPipSize(symbol);

                            CalculateExcursionFromExtremes(
                                tradeType, openPrice, closePrice, minLow, maxHigh, pipSize,
                                out decimal calcMfePrice, out decimal calcMaePrice,
                                out decimal calcMfePips, out decimal calcMaePips);

                            mfePrice = calcMfePrice;
                            maePrice = calcMaePrice;
                            mfePips = calcMfePips;
                            maePips = calcMaePips;

                            return true;
                        }
                    }
                }
            }
            catch
            {
                // On query failure, fail closed and return false
            }

            return false;
        }

        public static void CalculateExcursionFromExtremes(
            byte tradeType,
            decimal openPrice,
            decimal closePrice,
            decimal minLow,
            decimal maxHigh,
            decimal pipSize,
            out decimal mfePrice,
            out decimal maePrice,
            out decimal mfePips,
            out decimal maePips)
        {
            decimal lowestPrice = Math.Min(minLow, Math.Min(openPrice, closePrice));
            decimal highestPrice = Math.Max(maxHigh, Math.Max(openPrice, closePrice));

            bool isLong = tradeType == 1;
            if (isLong)
            {
                mfePrice = highestPrice;
                maePrice = lowestPrice;
                decimal mfeDist = Math.Max(0m, mfePrice - openPrice);
                decimal maeDist = Math.Max(0m, openPrice - maePrice);
                mfePips = pipSize > 0 ? Math.Round(mfeDist / pipSize, 1) : 0m;
                maePips = pipSize > 0 ? Math.Round(maeDist / pipSize, 1) : 0m;
            }
            else
            {
                mfePrice = lowestPrice;
                maePrice = highestPrice;
                decimal mfeDist = Math.Max(0m, openPrice - mfePrice);
                decimal maeDist = Math.Max(0m, maePrice - openPrice);
                mfePips = pipSize > 0 ? Math.Round(mfeDist / pipSize, 1) : 0m;
                maePips = pipSize > 0 ? Math.Round(maeDist / pipSize, 1) : 0m;
            }
        }

        [HttpPost]
        [Route("MonteCarlo")]
        public HttpResponseMessage RunMonteCarlo(RiskAnalysisRequestDto request)
        {
            try
            {
                var simRequest = new MonteCarloRequest
                {
                    StartingBalance = request?.StartingBalance > 0 ? request.StartingBalance : 10000m,
                    PermutationsCount = request?.Permutations > 0 ? request.Permutations : 10000,
                    MaxDrawdownThresholdPct = request?.MaxDrawdownThresholdPct > 0 ? request.MaxDrawdownThresholdPct : 10.0m,
                    DailyDrawdownThresholdPct = request?.DailyLossLimitPct > 0 ? request.DailyLossLimitPct : 5.0m
                };

                using (var dbContext = new MyTradeLabContext())
                {
                    var query = dbContext.Trades.Where(t => t.ClosePrice != null && t.Status != 0);
                    if (request != null && request.TradingAccountId > 0)
                    {
                        var account = dbContext.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == request.TradingAccountId);
                        if (account != null && account.InitialBalance > 0 && request.StartingBalance <= 0)
                        {
                            simRequest.StartingBalance = account.InitialBalance;
                        }
                        query = query.Where(t => t.TradingAccountId == request.TradingAccountId);
                    }

                    var closedTrades = query.OrderBy(t => t.CloseTime).ToList();
                    if (closedTrades.Count > 0)
                    {
                        simRequest.HistoricalTradePnLs = closedTrades.Select(t => t.NetProfit).ToList();
                        simRequest.HistoricalTradeVolumes = closedTrades.Select(t => t.Volume).ToList();
                        simRequest.HistoricalTradeCloseTimes = closedTrades.Select(t => t.CloseTime ?? t.OpenTime).ToList();
                    }
                }

                var result = MonteCarloEngine.RunSimulation(simRequest);
                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    Success = true,
                    Data = result,
                    StatusCode = 200
                });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpGet]
        [Route("EconomicCalendar")]
        public HttpResponseMessage GetEconomicCalendar()
        {
            try
            {
                var events = MonteCarloEngine.GetHighImpactEconomicEvents();
                var imminent = events.FirstOrDefault(e => e.IsImminent);

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    Success = true,
                    Events = events,
                    HasActiveWarning = imminent != null,
                    Warning = imminent != null
                        ? $"HIGH IMPACT WARNING: {imminent.Currency} - {imminent.EventName} release at {imminent.ReleaseTimeUtc:HH:mm} UTC."
                        : null,
                    StatusCode = 200
                });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpGet]
        [Route("ExcursionMetrics")]
        public HttpResponseMessage GetTradeExcursionMetrics(int tradingAccountId = 0)
        {
            try
            {
                using (var dbContext = new MyTradeLabContext())
                {
                    var query = dbContext.Trades.Where(t => t.ClosePrice != null && t.Status != 0);
                    if (tradingAccountId > 0)
                    {
                        query = query.Where(t => t.TradingAccountId == tradingAccountId);
                    }

                    var trades = query
                        .OrderByDescending(t => t.CloseTime)
                        .Take(500)
                        .ToList();

                    var excursions = new List<object>(trades.Count);
                    string connStr = GetSqlConnectionString();

                    using (var sqlConn = new SqlConnection(connStr))
                    {
                        sqlConn.Open();

                        foreach (var t in trades)
                        {
                            bool isLong = t.TradeType == 1; // 1 = Buy, 2 = Sell
                            decimal open = t.OpenPrice;
                            decimal close = t.ClosePrice ?? t.OpenPrice;
                            DateTime openDt = t.OpenTime;
                            DateTime closeDt = t.CloseTime ?? t.OpenTime;

                            decimal? mfePrice = null;
                            decimal? maePrice = null;
                            decimal? mfePips = null;
                            decimal? maePips = null;

                            bool hasGenuineData = TryComputeGenuineExcursion(
                                sqlConn,
                                t.Symbol,
                                t.TradeType,
                                open,
                                close,
                                openDt,
                                closeDt,
                                out mfePrice,
                                out maePrice,
                                out mfePips,
                                out maePips);

                            excursions.Add(new
                            {
                                TradeId = t.TradeId,
                                TicketId = t.PositionTicket.HasValue ? t.PositionTicket.Value.ToString() : (t.TicketId.HasValue ? t.TicketId.Value.ToString() : t.TradeId.ToString()),
                                Symbol = t.Symbol,
                                TradeType = isLong ? "BUY" : "SELL",
                                Volume = t.Volume,
                                OpenPrice = open,
                                ClosePrice = close,
                                OpenTime = t.OpenTime,
                                CloseTime = t.CloseTime,
                                openTime = t.OpenTime,
                                closeTime = t.CloseTime,
                                NetProfit = t.NetProfit,
                                RMultiple = t.RMultiple ?? 0,
                                MfePrice = mfePrice,
                                MaePrice = maePrice,
                                MfePips = mfePips,
                                MaePips = maePips,
                                IsExcursionAvailable = hasGenuineData,
                                SessionName = t.SessionName ?? "New York",
                                SetupStrategy = t.SetupStrategy ?? "Market Structure",
                                MistakeTag = t.MistakeTags ?? "None",
                                EmotionalState = "Calm",
                                ScreenshotUrl = t.ScreenshotUrl
                            });
                        }
                    }

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        Excursions = excursions,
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
