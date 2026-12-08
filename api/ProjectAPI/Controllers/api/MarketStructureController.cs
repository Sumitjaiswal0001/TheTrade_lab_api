using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data.SqlClient;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using Newtonsoft.Json;
using ProjectAPI.Models.MarketData;
using ProjectAPI.Models.MarketStructure;
using ProjectAPI.Services.MarketData;
using ProjectAPI.Services.MarketStructure;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/market-structure")]
    public class MarketStructureController : ApiController
    {
        private readonly IMarketStructureEngine _engine;

        public MarketStructureController() : this(MarketStructureEngine.Instance)
        {
        }

        public MarketStructureController(IMarketStructureEngine engine)
        {
            _engine = engine ?? MarketStructureEngine.Instance;
        }

        public class MarketStructureRequestDto
        {
            [JsonProperty("symbol")]
            public string Symbol { get; set; } = "XAUUSD";

            [JsonProperty("timeframe")]
            public string Timeframe { get; set; } = "M15";

            [JsonProperty("candles")]
            public List<CanonicalCandle> Candles { get; set; }

            [JsonProperty("config")]
            public MarketStructureConfig Config { get; set; }

            [JsonProperty("evaluationTimestampUtc")]
            public long? EvaluationTimestampUtc { get; set; }
        }

        public class MtfAnalysisRequestDto
        {
            [JsonProperty("symbol")]
            public string Symbol { get; set; } = "XAUUSD";

            [JsonProperty("htfTimeframe")]
            public string HtfTimeframe { get; set; } = "H1";

            [JsonProperty("ltfTimeframe")]
            public string LtfTimeframe { get; set; } = "M15";

            [JsonProperty("htfCandles")]
            public List<CanonicalCandle> HtfCandles { get; set; }

            [JsonProperty("ltfCandles")]
            public List<CanonicalCandle> LtfCandles { get; set; }

            [JsonProperty("config")]
            public MarketStructureConfig Config { get; set; }

            [JsonProperty("evaluationTimestampUtc")]
            public long? EvaluationTimestampUtc { get; set; }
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

        [HttpPost]
        [Route("analyze")]
        public HttpResponseMessage PostAnalyzeMarketStructure([FromBody] MarketStructureRequestDto request)
        {
            if (request == null)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Request payload is required." });
            }

            string symbol = (request.Symbol ?? "XAUUSD").Trim().ToUpperInvariant();
            string timeframe = (request.Timeframe ?? "M15").Trim().ToUpperInvariant();

            // Capability gatekeeper check
            if (!InstrumentCapabilityRegistry.Instance.CanScan(symbol, timeframe, out string rejectionReason))
            {
                // If caller provided explicit verified candles, allow scan
                if (request.Candles == null || request.Candles.Count == 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new
                    {
                        Success = false,
                        Message = rejectionReason
                    });
                }
            }

            List<CanonicalCandle> candles = request.Candles;
            if (candles == null || candles.Count == 0)
            {
                candles = LoadCandlesFromDatabase(symbol, timeframe);
            }
            else
            {
                // Ingestion security gate: client cannot self-certify broker authenticity
                foreach (var c in candles)
                {
                    CandleQualityValidator.SanitizeClientIngestedProvenance(c);
                }
            }

            var result = _engine.Analyze(candles, symbol, timeframe, request.Config);
            return Request.CreateResponse(HttpStatusCode.OK, result);
        }

        [HttpGet]
        [Route("symbol/{symbol}")]
        public HttpResponseMessage GetAnalyzeBySymbol(string symbol, [FromUri] string timeframe = "M15")
        {
            if (string.IsNullOrWhiteSpace(symbol))
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Symbol parameter is required." });
            }

            string cleanSymbol = symbol.Trim().ToUpperInvariant();
            string cleanTf = (timeframe ?? "M15").Trim().ToUpperInvariant();

            var candles = LoadCandlesFromDatabase(cleanSymbol, cleanTf);
            var result = _engine.Analyze(candles, cleanSymbol, cleanTf);

            return Request.CreateResponse(HttpStatusCode.OK, result);
        }

        [HttpPost]
        [Route("align-mtf")]
        public HttpResponseMessage PostAlignMultiTimeframe([FromBody] MtfAnalysisRequestDto request)
        {
            if (request == null)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "MTF payload is required." });
            }

            string symbol = (request.Symbol ?? "XAUUSD").Trim().ToUpperInvariant();
            string htfTf = (request.HtfTimeframe ?? "H1").Trim().ToUpperInvariant();
            string ltfTf = (request.LtfTimeframe ?? "M15").Trim().ToUpperInvariant();

            if (request.HtfCandles != null)
            {
                foreach (var c in request.HtfCandles) CandleQualityValidator.SanitizeClientIngestedProvenance(c);
            }
            if (request.LtfCandles != null)
            {
                foreach (var c in request.LtfCandles) CandleQualityValidator.SanitizeClientIngestedProvenance(c);
            }

            var htfCandles = request.HtfCandles ?? LoadCandlesFromDatabase(symbol, htfTf);
            var ltfCandles = request.LtfCandles ?? LoadCandlesFromDatabase(symbol, ltfTf);

            var htfResult = _engine.Analyze(htfCandles, symbol, htfTf, request.Config);
            var ltfResult = _engine.Analyze(ltfCandles, symbol, ltfTf, request.Config);

            var alignment = _engine.AlignMultiTimeframe(htfResult, ltfResult, request.EvaluationTimestampUtc);

            return Request.CreateResponse(HttpStatusCode.OK, new
            {
                Symbol = symbol,
                Alignment = alignment,
                HigherTimeframeResult = htfResult,
                LowerTimeframeResult = ltfResult
            });
        }

        private List<CanonicalCandle> LoadCandlesFromDatabase(string symbol, string timeframe)
        {
            var list = new List<CanonicalCandle>();
            string cs = GetSqlConnectionString();

            try
            {
                using (var conn = new SqlConnection(cs))
                {
                    conn.Open();
                    string sql = @"
                        SELECT TOP 500 Symbol, Timeframe, TimestampUtc, [Open], [High], [Low], [Close], [Volume]
                        FROM dbo.HistoricalCandles WITH (NOLOCK)
                        WHERE Symbol = @Symbol
                        ORDER BY TimestampUtc ASC;";

                    using (var cmd = new SqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@Symbol", symbol);
                        using (var reader = cmd.ExecuteReader())
                        {
                            while (reader.Read())
                            {
                                list.Add(new CanonicalCandle
                                {
                                    Symbol = reader["Symbol"]?.ToString(),
                                    Timeframe = reader["Timeframe"]?.ToString() ?? timeframe,
                                    TimestampUtc = Convert.ToInt64(reader["TimestampUtc"]),
                                    Open = Convert.ToDecimal(reader["Open"]),
                                    High = Convert.ToDecimal(reader["High"]),
                                    Low = Convert.ToDecimal(reader["Low"]),
                                    Close = Convert.ToDecimal(reader["Close"]),
                                    Volume = Convert.ToDecimal(reader["Volume"]),
                                    IsCompleted = true,
                                    Provenance = DataProvenance.BrokerHistorical
                                });
                            }
                        }
                    }
                }
            }
            catch
            {
                // Disconnected or test fallback
            }

            return list;
        }
    }
}
