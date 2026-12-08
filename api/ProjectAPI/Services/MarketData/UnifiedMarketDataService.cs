using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using System.Threading.Tasks;
using ProjectAPI.Models.MarketData;

namespace ProjectAPI.Services.MarketData
{
    public interface IUnifiedMarketDataService
    {
        Task<NormalizedMarketDataResponse> GetCandlesAsync(string symbol, string timeframe, int limit = 300, long? endTimeUtc = null);
        Task<CandleQualityReport> ValidateCandleSeriesAsync(List<CanonicalCandle> candles);
        Task<DegradedDataState> CheckDataHealthAsync(string symbol, string timeframe);
        InstrumentSpecification GetInstrumentSpec(string symbol);
    }

    public class NormalizedMarketDataResponse
    {
        public string Symbol { get; set; }
        public string Market { get; set; } // Forex, Crypto, Commodity, Index
        public string Provider { get; set; } // MetaApi, MT5, DeltaExchange, Database
        public string Timeframe { get; set; }
        public List<CanonicalCandle> Candles { get; set; } = new List<CanonicalCandle>();
        public DegradedDataState HealthState { get; set; } = new DegradedDataState();
        public DateTime FetchedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class DegradedDataState
    {
        public bool IsDegraded { get; set; }
        public bool IsStale { get; set; }
        public long LastCandleAgeSeconds { get; set; }
        public string QualityGrade { get; set; } = "VERIFIED"; // VERIFIED, ACCEPTABLE, DEGRADED, REJECTED
        public List<string> Warnings { get; set; } = new List<string>();
        public DataProvenance DominantProvenance { get; set; } = DataProvenance.BrokerHistorical;
    }

    public class UnifiedMarketDataService : IUnifiedMarketDataService
    {
        private static readonly Lazy<UnifiedMarketDataService> _instance =
            new Lazy<UnifiedMarketDataService>(() => new UnifiedMarketDataService());

        public static UnifiedMarketDataService Instance => _instance.Value;

        private readonly string _connectionString;

        public UnifiedMarketDataService() : this(null)
        {
        }

        public UnifiedMarketDataService(string connectionString)
        {
            _connectionString = connectionString 
                ?? System.Configuration.ConfigurationManager.ConnectionStrings["MyTradeLabConnection"]?.ConnectionString
                ?? @"data source=.\SQLEXPRESS01;initial catalog=MyTradeLab;integrated security=True;trustservercertificate=True;";
        }

        public InstrumentSpecification GetInstrumentSpec(string symbol)
        {
            if (string.IsNullOrWhiteSpace(symbol)) return null;
            return InstrumentCapabilityRegistry.Instance.GetSpecification(symbol.Trim().ToUpperInvariant());
        }

        public async Task<NormalizedMarketDataResponse> GetCandlesAsync(string symbol, string timeframe, int limit = 300, long? endTimeUtc = null)
        {
            string cleanSymbol = (symbol ?? "XAUUSD").Trim().ToUpperInvariant();
            string cleanTf = (timeframe ?? "M15").Trim().ToUpperInvariant();
            if (limit <= 0) limit = 300;
            if (limit > 5000) limit = 5000;

            var spec = GetInstrumentSpec(cleanSymbol);
            string market = "Forex";
            string provider = "Database";

            if (cleanSymbol.Contains("BTC") || cleanSymbol.Contains("ETH") || cleanSymbol.Contains("SOL") || cleanSymbol.EndsWith("USDT"))
            {
                market = "Crypto";
                provider = "DeltaExchange";
            }
            else if (cleanSymbol.Contains("XAU") || cleanSymbol.Contains("XAG"))
            {
                market = "Commodity";
                provider = "MT5";
            }

            var candles = new List<CanonicalCandle>();

            using (var conn = new SqlConnection(_connectionString))
            {
                await conn.OpenAsync().ConfigureAwait(false);

                string sql = @"
                    SELECT TOP (@Limit)
                        CandleId, Symbol, Timeframe, TimestampUtc, [Open], High, Low, [Close], Volume, Spread, Provenance, SourceMetadata
                    FROM dbo.HistoricalCandles WITH (NOLOCK)
                    WHERE UPPER(Symbol) = @Symbol 
                      AND UPPER(Timeframe) = @Timeframe" +
                      (endTimeUtc.HasValue ? " AND TimestampUtc <= @EndTimeUtc" : "") + @"
                    ORDER BY TimestampUtc DESC;";

                using (var cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.Add("@Symbol", SqlDbType.NVarChar, 50).Value = cleanSymbol;
                    cmd.Parameters.Add("@Timeframe", SqlDbType.NVarChar, 20).Value = cleanTf;
                    cmd.Parameters.Add("@Limit", SqlDbType.Int).Value = limit;
                    if (endTimeUtc.HasValue)
                    {
                        cmd.Parameters.Add("@EndTimeUtc", SqlDbType.BigInt).Value = endTimeUtc.Value;
                    }

                    using (var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false))
                    {
                        while (await reader.ReadAsync().ConfigureAwait(false))
                        {
                            int provVal = 1;
                            if (!reader.IsDBNull(reader.GetOrdinal("Provenance")))
                            {
                                provVal = Convert.ToInt32(reader["Provenance"]);
                            }

                            var c = new CanonicalCandle
                            {
                                Symbol = cleanSymbol,
                                Timeframe = cleanTf,
                                TimestampUtc = Convert.ToInt64(reader["TimestampUtc"]),
                                Open = Convert.ToDecimal(reader["Open"]),
                                High = Convert.ToDecimal(reader["High"]),
                                Low = Convert.ToDecimal(reader["Low"]),
                                Close = Convert.ToDecimal(reader["Close"]),
                                Volume = Convert.ToDecimal(reader["Volume"]),
                                Spread = reader.IsDBNull(reader.GetOrdinal("Spread")) ? (decimal?)null : Convert.ToDecimal(reader["Spread"]),
                                Provenance = Enum.IsDefined(typeof(DataProvenance), provVal) ? (DataProvenance)provVal : DataProvenance.BrokerHistorical,
                                SourceMetadata = reader.IsDBNull(reader.GetOrdinal("SourceMetadata")) ? null : reader["SourceMetadata"].ToString(),
                                IsCompleted = true
                            };
                            candles.Add(c);
                        }
                    }
                }
            }

            // Order chronological oldest -> newest
            candles.Reverse();

            // Sanitize & validate quality
            var sanitized = CandleQualityValidator.ValidateAndSanitizeSeries(candles, out var qualityReport);

            var health = CalculateHealthState(sanitized, cleanTf);

            return new NormalizedMarketDataResponse
            {
                Symbol = cleanSymbol,
                Market = market,
                Provider = provider,
                Timeframe = cleanTf,
                Candles = sanitized,
                HealthState = health,
                FetchedAtUtc = DateTime.UtcNow
            };
        }

        public Task<CandleQualityReport> ValidateCandleSeriesAsync(List<CanonicalCandle> candles)
        {
            CandleQualityValidator.ValidateAndSanitizeSeries(candles, out var report);
            return Task.FromResult(report);
        }

        public async Task<DegradedDataState> CheckDataHealthAsync(string symbol, string timeframe)
        {
            var res = await GetCandlesAsync(symbol, timeframe, limit: 10).ConfigureAwait(false);
            return res.HealthState;
        }

        private DegradedDataState CalculateHealthState(List<CanonicalCandle> candles, string timeframe)
        {
            var state = new DegradedDataState();

            if (candles == null || candles.Count == 0)
            {
                state.IsDegraded = true;
                state.IsStale = true;
                state.QualityGrade = "REJECTED";
                state.Warnings.Add("No candle data available in storage.");
                return state;
            }

            long currentEpoch = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long latestCandleEpoch = candles.Max(c => c.TimestampUtc);
            long ageSeconds = Math.Max(0, currentEpoch - latestCandleEpoch);
            state.LastCandleAgeSeconds = ageSeconds;

            long expectedDuration = GetTimeframeSeconds(timeframe);
            long staleThreshold = expectedDuration * 3;

            if (ageSeconds > staleThreshold)
            {
                state.IsStale = true;
                state.Warnings.Add($"Latest candle is {ageSeconds / 60} minutes old (threshold for {timeframe} is {staleThreshold / 60}m). Data may be historical or session is closed.");
            }

            // Check provenance
            var synthetic = candles.Count(c => c.Provenance == DataProvenance.SyntheticBrownian);
            var broker = candles.Count(c => c.Provenance == DataProvenance.BrokerHistorical || c.Provenance == DataProvenance.BrokerLive);
            var user = candles.Count(c => c.Provenance == DataProvenance.UserImported);

            if (broker > user)
            {
                state.DominantProvenance = DataProvenance.BrokerHistorical;
            }
            else if (user > 0)
            {
                state.DominantProvenance = DataProvenance.UserImported;
            }

            if (state.IsStale)
            {
                state.IsDegraded = true;
                state.QualityGrade = "DEGRADED";
            }
            else
            {
                state.QualityGrade = "VERIFIED";
            }

            return state;
        }

        private long GetTimeframeSeconds(string timeframe)
        {
            switch ((timeframe ?? "M15").Trim().ToUpperInvariant())
            {
                case "M1": return 60;
                case "M5": return 300;
                case "M15": return 900;
                case "M30": return 1800;
                case "H1": return 3600;
                case "H4": return 14400;
                case "D1": return 86400;
                case "W1": return 604800;
                default: return 900;
            }
        }
    }
}
