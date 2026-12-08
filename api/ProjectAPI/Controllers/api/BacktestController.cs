using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using Newtonsoft.Json;
using Project;
using ProjectAPI.Models.Backtesting;
using ProjectAPI.Models.MarketData;
using ProjectAPI.Models.Strategy;
using ProjectAPI.Security;
using ProjectAPI.Services.Backtesting;
using ProjectAPI.Services.MarketStructure;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/Backtest")]
    public class BacktestController : ApiController
    {
        public class BacktestRequest
        {
            public string StrategyName { get; set; }
            public string StrategyType { get; set; } // "EmaCrossover", "RsiReversal", "Breakout"
            public string Symbol { get; set; }
            public string Timeframe { get; set; }
            public decimal InitialCapital { get; set; }
            public decimal RiskPercent { get; set; }
            public int FastPeriod { get; set; }
            public int SlowPeriod { get; set; }
            public int RsiPeriod { get; set; }
            public decimal RsiOversold { get; set; }
            public decimal RsiOverbought { get; set; }
            public decimal StopLossPoints { get; set; }
            public decimal TakeProfitPoints { get; set; }
            public decimal CommissionPerLot { get; set; }
            public decimal SlippagePoints { get; set; }
            public List<CandleInput> Candles { get; set; }
        }

        public class CandleInput
        {
            public long time { get; set; }
            public decimal open { get; set; }
            public decimal high { get; set; }
            public decimal low { get; set; }
            public decimal close { get; set; }
            public decimal? volume { get; set; }
        }

        public class BacktestTradeResult
        {
            public int TradeNumber { get; set; }
            public string Direction { get; set; }
            public long EntryTime { get; set; }
            public decimal EntryPrice { get; set; }
            public long ExitTime { get; set; }
            public decimal ExitPrice { get; set; }
            public string ExitReason { get; set; }
            public decimal LotSize { get; set; }
            public decimal GrossProfit { get; set; }
            public decimal Commission { get; set; }
            public decimal NetProfit { get; set; }
            public decimal RunningBalance { get; set; }
            public decimal RMultiple { get; set; }
        }

        [HttpPost]
        [Route("Run")]
        [JwtAuthentication]
        public HttpResponseMessage Run(RequestModel requestModel)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                var decryptData = CryptoJs.Decrypt(requestModel.request, CryptoJs.key, CryptoJs.iv);
                var req = JsonConvert.DeserializeObject<BacktestRequest>(decryptData) ?? new BacktestRequest();

                if (req.Candles == null || req.Candles.Count < 30)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new
                    {
                        Message = "At least 30 historical candle bars are required for deterministic backtesting.",
                        StatusCode = 400
                    });
                }

                decimal capital = req.InitialCapital > 0 ? req.InitialCapital : 10000m;
                decimal riskPct = req.RiskPercent > 0 ? req.RiskPercent : 1.0m;
                int fastP = req.FastPeriod > 0 ? req.FastPeriod : 9;
                int slowP = req.SlowPeriod > fastP ? req.SlowPeriod : 21;
                decimal slPoints = req.StopLossPoints > 0 ? req.StopLossPoints : 5.0m;
                decimal tpPoints = req.TakeProfitPoints > 0 ? req.TakeProfitPoints : 10.0m;
                decimal comm = req.CommissionPerLot >= 0 ? req.CommissionPerLot : 3.0m;
                decimal slippage = req.SlippagePoints >= 0 ? req.SlippagePoints : 0.1m;

                var candles = req.Candles.OrderBy(c => c.time).ToList();

                // Calculate EMAs
                var closes = candles.Select(c => c.close).ToList();
                var fastEma = CalculateEma(closes, fastP);
                var slowEma = CalculateEma(closes, slowP);

                decimal runningBalance = capital;
                decimal peakBalance = capital;
                decimal maxDrawdownAmount = 0;
                decimal maxDrawdownPercent = 0;

                var trades = new List<BacktestTradeResult>();
                var equityPoints = new List<object>();

                equityPoints.Add(new { time = candles[0].time, equity = runningBalance });

                int tradeCounter = 0;
                bool inPosition = false;
                string currentDirection = "";
                decimal entryPrice = 0;
                long entryTime = 0;
                decimal stopLoss = 0;
                decimal takeProfit = 0;
                decimal currentLotSize = 0;

                int startIndex = Math.Max(slowP + 1, 10);

                for (int i = startIndex; i < candles.Count; i++)
                {
                    var prevBar = candles[i - 1];
                    var currentBar = candles[i];

                    // Check exit if currently in position
                    if (inPosition)
                    {
                        bool exitTriggered = false;
                        decimal exitPrice = 0;
                        string exitReason = "";

                        if (currentDirection == "Buy")
                        {
                            bool slHit = currentBar.low <= stopLoss;
                            bool tpHit = currentBar.high >= takeProfit;

                            if (slHit && tpHit)
                            {
                                // Conservative conflict resolution: SL takes precedence
                                exitPrice = stopLoss - slippage;
                                exitReason = "StopLoss (Conflict)";
                                exitTriggered = true;
                            }
                            else if (slHit)
                            {
                                exitPrice = stopLoss - slippage;
                                exitReason = "StopLoss";
                                exitTriggered = true;
                            }
                            else if (tpHit)
                            {
                                exitPrice = takeProfit + slippage;
                                exitReason = "TakeProfit";
                                exitTriggered = true;
                            }
                        }
                        else if (currentDirection == "Sell")
                        {
                            bool slHit = currentBar.high >= stopLoss;
                            bool tpHit = currentBar.low <= takeProfit;

                            if (slHit && tpHit)
                            {
                                exitPrice = stopLoss + slippage;
                                exitReason = "StopLoss (Conflict)";
                                exitTriggered = true;
                            }
                            else if (slHit)
                            {
                                exitPrice = stopLoss + slippage;
                                exitReason = "StopLoss";
                                exitTriggered = true;
                            }
                            else if (tpHit)
                            {
                                exitPrice = takeProfit - slippage;
                                exitReason = "TakeProfit";
                                exitTriggered = true;
                            }
                        }

                        if (exitTriggered)
                        {
                            tradeCounter++;
                            decimal pointChange = currentDirection == "Buy" ? (exitPrice - entryPrice) : (entryPrice - exitPrice);
                            decimal gross = Math.Round(pointChange * currentLotSize * 100m, 2);
                            decimal totalComm = Math.Round(comm * currentLotSize, 2);
                            decimal net = gross - totalComm;

                            runningBalance += net;
                            if (runningBalance > peakBalance) peakBalance = runningBalance;
                            decimal ddAmt = peakBalance - runningBalance;
                            decimal ddPct = peakBalance > 0 ? (ddAmt / peakBalance) * 100m : 0;
                            if (ddAmt > maxDrawdownAmount) maxDrawdownAmount = ddAmt;
                            if (ddPct > maxDrawdownPercent) maxDrawdownPercent = ddPct;

                            decimal rMultiple = slPoints > 0 ? Math.Round(pointChange / slPoints, 2) : 0;

                            trades.Add(new BacktestTradeResult
                            {
                                TradeNumber = tradeCounter,
                                Direction = currentDirection,
                                EntryTime = entryTime,
                                EntryPrice = entryPrice,
                                ExitTime = currentBar.time,
                                ExitPrice = exitPrice,
                                ExitReason = exitReason,
                                LotSize = currentLotSize,
                                GrossProfit = gross,
                                Commission = totalComm,
                                NetProfit = net,
                                RunningBalance = Math.Round(runningBalance, 2),
                                RMultiple = rMultiple
                            });

                            equityPoints.Add(new { time = currentBar.time, equity = Math.Round(runningBalance, 2) });
                            inPosition = false;
                        }
                    }

                    // Check entry signals (formed on bar i-1, executed on bar i open)
                    if (!inPosition && i < candles.Count - 1)
                    {
                        bool buySignal = false;
                        bool sellSignal = false;

                        if (req.StrategyType == "RsiReversal")
                        {
                            // RSI reversal logic
                            var rsi = CalculateRsi(closes, req.RsiPeriod > 0 ? req.RsiPeriod : 14);
                            if (i - 1 < rsi.Count && i - 2 < rsi.Count)
                            {
                                buySignal = rsi[i - 2] < req.RsiOversold && rsi[i - 1] >= req.RsiOversold;
                                sellSignal = rsi[i - 2] > req.RsiOverbought && rsi[i - 1] <= req.RsiOverbought;
                            }
                        }
                        else
                        {
                            // Default: EMA Crossover
                            bool crossedAbove = fastEma[i - 2] <= slowEma[i - 2] && fastEma[i - 1] > slowEma[i - 1];
                            bool crossedBelow = fastEma[i - 2] >= slowEma[i - 2] && fastEma[i - 1] < slowEma[i - 1];

                            buySignal = crossedAbove;
                            sellSignal = crossedBelow;
                        }

                        if (buySignal)
                        {
                            inPosition = true;
                            currentDirection = "Buy";
                            entryTime = currentBar.time;
                            entryPrice = currentBar.open + slippage;
                            stopLoss = entryPrice - slPoints;
                            takeProfit = entryPrice + tpPoints;

                            decimal riskAmount = runningBalance * (riskPct / 100m);
                            currentLotSize = slPoints > 0 ? Math.Max(0.01m, Math.Round(riskAmount / (slPoints * 100m), 2)) : 0.1m;
                        }
                        else if (sellSignal)
                        {
                            inPosition = true;
                            currentDirection = "Sell";
                            entryTime = currentBar.time;
                            entryPrice = currentBar.open - slippage;
                            stopLoss = entryPrice + slPoints;
                            takeProfit = entryPrice - tpPoints;

                            decimal riskAmount = runningBalance * (riskPct / 100m);
                            currentLotSize = slPoints > 0 ? Math.Max(0.01m, Math.Round(riskAmount / (slPoints * 100m), 2)) : 0.1m;
                        }
                    }
                }

                int wins = trades.Count(t => t.NetProfit > 0);
                int losses = trades.Count(t => t.NetProfit < 0);
                decimal grossWins = trades.Where(t => t.NetProfit > 0).Sum(t => t.NetProfit);
                decimal grossLosses = Math.Abs(trades.Where(t => t.NetProfit < 0).Sum(t => t.NetProfit));

                decimal winRate = trades.Count > 0 ? Math.Round(((decimal)wins / trades.Count) * 100m, 1) : 0;
                decimal pf = grossLosses > 0 ? Math.Round(grossWins / grossLosses, 2) : (grossWins > 0 ? 999.0m : 0);
                decimal netPnl = Math.Round(runningBalance - capital, 2);
                decimal returnPct = capital > 0 ? Math.Round((netPnl / capital) * 100m, 2) : 0;

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    StrategyName = req.StrategyName ?? "Trend Follower",
                    StrategyType = req.StrategyType ?? "EmaCrossover",
                    Symbol = req.Symbol,
                    Timeframe = req.Timeframe,
                    CandlesTested = candles.Count,
                    Summary = new
                    {
                        InitialCapital = capital,
                        FinalBalance = Math.Round(runningBalance, 2),
                        NetProfit = netPnl,
                        ReturnPercent = returnPct,
                        TotalTrades = trades.Count,
                        WinningTrades = wins,
                        LosingTrades = losses,
                        WinRate = winRate,
                        ProfitFactor = pf,
                        MaxDrawdownAmount = Math.Round(maxDrawdownAmount, 2),
                        MaxDrawdownPercent = Math.Round(maxDrawdownPercent, 2),
                        ExecutionAssumptions = "Chronological fills on T+1 open. Conservative conflict resolution (SL prioritized). Spread and slippage deducted."
                    },
                    Trades = trades,
                    EquityCurve = equityPoints,
                    Message = ConstantData.SuccessMessage,
                    StatusCode = 200
                });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        private static List<decimal> CalculateEma(List<decimal> values, int period)
        {
            var result = new List<decimal>(new decimal[values.Count]);
            if (values.Count < period) return result;

            decimal multiplier = 2m / (period + 1);
            decimal sma = 0;
            for (int i = 0; i < period; i++) sma += values[i];
            sma /= period;
            result[period - 1] = sma;

            for (int i = period; i < values.Count; i++)
            {
                result[i] = (values[i] - result[i - 1]) * multiplier + result[i - 1];
            }
            return result;
        }

        private static List<decimal> CalculateRsi(List<decimal> values, int period)
        {
            var result = new List<decimal>(new decimal[values.Count]);
            if (values.Count <= period) return result;

            decimal gainSum = 0;
            decimal lossSum = 0;

            for (int i = 1; i <= period; i++)
            {
                decimal diff = values[i] - values[i - 1];
                if (diff >= 0) gainSum += diff;
                else lossSum += Math.Abs(diff);
            }

            decimal avgGain = gainSum / period;
            decimal avgLoss = lossSum / period;

            result[period] = avgLoss == 0 ? 100m : Math.Round(100m - (100m / (1m + (avgGain / avgLoss))), 2);

            for (int i = period + 1; i < values.Count; i++)
            {
                decimal diff = values[i] - values[i - 1];
                decimal currentGain = diff >= 0 ? diff : 0;
                decimal currentLoss = diff < 0 ? Math.Abs(diff) : 0;

                avgGain = ((avgGain * (period - 1)) + currentGain) / period;
                avgLoss = ((avgLoss * (period - 1)) + currentLoss) / period;

                if (avgLoss == 0) result[i] = 100m;
                else
                {
                    decimal rs = avgGain / avgLoss;
                    result[i] = Math.Round(100m - (100m / (1m + rs)), 2);
                }
            }
            return result;
        }

        private static string GetSqlConnectionString()
        {
            var cs = ConfigurationManager.ConnectionStrings["MyTradeLabConnection"];
            if (cs != null && !string.IsNullOrWhiteSpace(cs.ConnectionString))
            {
                return cs.ConnectionString;
            }
            return @"data source=.\SQLEXPRESS01;initial catalog=MyTradeLab;integrated security=True;trustservercertificate=True;";
        }

        private static string ExtractJsonPayload(object payload)
        {
            if (payload == null) return "{}";
            if (payload is string s) return s;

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
                            return CryptoJs.Decrypt(reqStr, CryptoJs.key, CryptoJs.iv);
                        }
                        return reqStr;
                    }
                }
                catch { }
            }
            return raw;
        }

        private static LiquidityStrategyDto LoadStrategyDto(int strategyId, int callerId)
        {
            try
            {
                using (var conn = new SqlConnection(GetSqlConnectionString()))
                {
                    conn.Open();
                    string sql = @"
                        SELECT s.StrategyId, s.Name, s.Description, s.Timeframe, s.Status,
                               v.VersionNumber, v.TargetSymbolsJson, v.PrimaryTimeframe, v.HigherTimeframe, v.DirectionBias,
                               v.StopLossRuleJson, v.TakeProfitRuleJson, v.SessionFilterJson, v.ConfluenceRequirementsJson
                        FROM dbo.Strategy s
                        LEFT JOIN dbo.StrategyVersion v ON s.ActiveVersionId = v.StrategyVersionId
                        WHERE s.StrategyId = @StrategyId";

                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@StrategyId", strategyId);
                        using (var reader = cmd.ExecuteReader())
                        {
                            if (reader.Read())
                            {
                                string dir = reader.IsDBNull(9) ? "BOTH" : reader.GetString(9);
                                if (string.Equals(dir, "BIDIRECTIONAL", StringComparison.OrdinalIgnoreCase)) dir = "BOTH";

                                var dto = new LiquidityStrategyDto
                                {
                                    StrategyId = reader.GetInt32(0),
                                    Name = reader.GetString(1),
                                    Description = reader.IsDBNull(2) ? "" : reader.GetString(2),
                                    Timeframe = reader.IsDBNull(3) ? "M15" : reader.GetString(3),
                                    Direction = dir,
                                    DirectionBias = dir,
                                    Risk = new StrategyRiskConfig
                                    {
                                        RiskPerTradePercent = 1.0m,
                                        MaxDailyLossPercent = 5.0m,
                                        MaxTradesPerDay = 5
                                    }
                                };

                                if (!reader.IsDBNull(6))
                                {
                                    var syms = JsonConvert.DeserializeObject<List<string>>(reader.GetString(6));
                                    if (syms != null && syms.Count > 0) dto.Instrument = syms[0];
                                }

                                return dto;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to load strategy DTO: {ex.Message}");
            }
            return null;
        }

        [HttpPost]
        [Route("RunLiquidityStrategy")]
        [JwtAuthentication]
        public HttpResponseMessage RunLiquidityStrategy([FromBody] object payload)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                string json = ExtractJsonPayload(payload);
                var req = JsonConvert.DeserializeObject<LiquidityBacktestRequest>(json) ?? new LiquidityBacktestRequest();

                if ((req.Strategy == null || string.IsNullOrWhiteSpace(req.Strategy.Name)) && req.StrategyId.HasValue && req.StrategyId.Value > 0)
                {
                    req.Strategy = LoadStrategyDto(req.StrategyId.Value, callerId);
                }

                var result = HistoricalBacktestEngine.Instance.ExecuteBacktest(req, callerId);
                return Request.CreateResponse(HttpStatusCode.OK, result);
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpGet]
        [Route("History")]
        [JwtAuthentication]
        public HttpResponseMessage GetBacktestHistory(int? strategyId = null, int limit = 20)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0)
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                var list = new List<object>();
                using (var conn = new SqlConnection(GetSqlConnectionString()))
                {
                    conn.Open();
                    string sql = @"
                        SELECT TOP (@Limit)
                            BacktestRunId, StrategyId, StrategyName, Symbol, Timeframe,
                            StartDateUtc, EndDateUtc, InitialCapital, EndingCapital, NetProfit, NetProfitPercent,
                            TotalTrades, WinningTrades, LosingTrades, WinRate, ProfitFactor, MaxDrawdownPercent,
                            Expectancy, AverageRMultiple, CreatedAtUtc
                        FROM dbo.BacktestRun
                        WHERE StaffLoginId = @CallerId" + (strategyId.HasValue ? " AND StrategyId = @StrategyId" : "") + @"
                        ORDER BY CreatedAtUtc DESC";

                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@CallerId", callerId);
                        cmd.Parameters.AddWithValue("@Limit", limit > 0 ? limit : 20);
                        if (strategyId.HasValue) cmd.Parameters.AddWithValue("@StrategyId", strategyId.Value);

                        using (var reader = cmd.ExecuteReader())
                        {
                            while (reader.Read())
                            {
                                list.Add(new
                                {
                                    RunId = reader.GetString(0),
                                    StrategyId = reader.GetInt32(1),
                                    StrategyName = reader.GetString(2),
                                    Symbol = reader.GetString(3),
                                    Timeframe = reader.GetString(4),
                                    StartDateUtc = reader.GetDateTime(5),
                                    EndDateUtc = reader.GetDateTime(6),
                                    InitialCapital = reader.GetDecimal(7),
                                    EndingCapital = reader.GetDecimal(8),
                                    NetProfit = reader.GetDecimal(9),
                                    NetProfitPercent = reader.GetDecimal(10),
                                    TotalTrades = reader.GetInt32(11),
                                    WinningTrades = reader.GetInt32(12),
                                    LosingTrades = reader.GetInt32(13),
                                    WinRate = reader.GetDecimal(14),
                                    ProfitFactor = reader.GetDecimal(15),
                                    MaxDrawdownPercent = reader.GetDecimal(16),
                                    Expectancy = reader.GetDecimal(17),
                                    AverageRMultiple = reader.GetDecimal(18),
                                    CreatedAtUtc = reader.GetDateTime(19)
                                });
                            }
                        }
                    }
                }

                return Request.CreateResponse(HttpStatusCode.OK, list);
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }

        [HttpGet]
        [Route("RunDetails")]
        [JwtAuthentication]
        public HttpResponseMessage GetRunDetails(string runId)
        {
            try
            {
                var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                if (callerId <= 0 || string.IsNullOrWhiteSpace(runId))
                {
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, new { Message = "Unauthorized", StatusCode = 401 });
                }

                using (var conn = new SqlConnection(GetSqlConnectionString()))
                {
                    conn.Open();
                    string sql = @"
                        SELECT BacktestRunId, StrategyId, StrategyName, Symbol, Timeframe,
                               StartDateUtc, EndDateUtc, InitialCapital, EndingCapital, NetProfit, NetProfitPercent,
                               TotalTrades, WinningTrades, LosingTrades, WinRate, ProfitFactor, MaxDrawdownPercent,
                               Expectancy, AverageRMultiple, ParametersJson, TradesJson, EquityCurveJson, MonthlyBreakdownJson, CreatedAtUtc
                        FROM dbo.BacktestRun
                        WHERE BacktestRunId = @RunId AND StaffLoginId = @CallerId";

                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@RunId", runId.Trim());
                        cmd.Parameters.AddWithValue("@CallerId", callerId);

                        using (var reader = cmd.ExecuteReader())
                        {
                            if (reader.Read())
                            {
                                var run = new
                                {
                                    RunId = reader.GetString(0),
                                    StrategyId = reader.GetInt32(1),
                                    StrategyName = reader.GetString(2),
                                    Symbol = reader.GetString(3),
                                    Timeframe = reader.GetString(4),
                                    StartDateUtc = reader.GetDateTime(5),
                                    EndDateUtc = reader.GetDateTime(6),
                                    Summary = new
                                    {
                                        InitialCapital = reader.GetDecimal(7),
                                        FinalBalance = reader.GetDecimal(8),
                                        NetProfit = reader.GetDecimal(9),
                                        NetProfitPercent = reader.GetDecimal(10),
                                        TotalTrades = reader.GetInt32(11),
                                        WinningTrades = reader.GetInt32(12),
                                        LosingTrades = reader.GetInt32(13),
                                        WinRate = reader.GetDecimal(14),
                                        ProfitFactor = reader.GetDecimal(15),
                                        MaxDrawdownPercent = reader.GetDecimal(16),
                                        Expectancy = reader.GetDecimal(17),
                                        AverageRMultiple = reader.GetDecimal(18)
                                    },
                                    Parameters = reader.IsDBNull(19) ? null : JsonConvert.DeserializeObject(reader.GetString(19)),
                                    Trades = reader.IsDBNull(20) ? null : JsonConvert.DeserializeObject<List<BacktestTradeRecord>>(reader.GetString(20)),
                                    EquityCurve = reader.IsDBNull(21) ? null : JsonConvert.DeserializeObject<List<EquityCurvePoint>>(reader.GetString(21)),
                                    MonthlyBreakdown = reader.IsDBNull(22) ? null : JsonConvert.DeserializeObject<List<MonthlyPerformance>>(reader.GetString(22)),
                                    CreatedAtUtc = reader.GetDateTime(23)
                                };
                                return Request.CreateResponse(HttpStatusCode.OK, run);
                            }
                        }
                    }
                }

                return Request.CreateResponse(HttpStatusCode.NotFound, new { Message = "Backtest run not found", StatusCode = 404 });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message, StatusCode = 400 });
            }
        }
    }
}
