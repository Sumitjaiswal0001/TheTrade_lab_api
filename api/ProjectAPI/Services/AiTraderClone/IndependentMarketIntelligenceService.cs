using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Threading.Tasks;
using Project;
using Project.AiTraderClone;
using ProjectAPI.Models.MarketData;
using ProjectAPI.Models.MarketStructure;
using ProjectAPI.Services.DeltaExchange;
using ProjectAPI.Services.MarketData;
using ProjectAPI.Services.MarketStructure;

namespace ProjectAPI.Services.AiTraderClone
{
    /// <summary>
    /// Module 2: Independent Market Intelligence.
    /// Analyzes configured trading instruments strictly from price action, SMC structure
    /// (BOS, CHOCH, FVG, Order Blocks, Liquidity, Premium/Discount), multi-timeframe confluence,
    /// volatility/volume, and trading session — completely independent of user's personal strategy.
    /// Reuses MarketStructureEngine, TechnicalIndicatorEngine, and UnifiedMarketDataService.
    /// </summary>
    public class IndependentMarketIntelligenceService
    {
        private static readonly Lazy<IndependentMarketIntelligenceService> _instance =
            new Lazy<IndependentMarketIntelligenceService>(() => new IndependentMarketIntelligenceService());

        public static IndependentMarketIntelligenceService Instance => _instance.Value;

        private readonly IMarketStructureEngine _structureEngine;
        private readonly ITechnicalIndicatorEngine _indicatorEngine;
        private static readonly ConcurrentDictionary<string, (IndependentMarketAnalysisDto Dto, DateTime ExpiryUtc)> _snapshotCache =
            new ConcurrentDictionary<string, (IndependentMarketAnalysisDto, DateTime)>(StringComparer.OrdinalIgnoreCase);

        public static readonly string[] DefaultConfiguredInstruments = new[]
        {
            "XAUUSD", "BTCUSD", "ETHUSD", "EURUSD", "GBPUSD", "USDJPY"
        };

        public IndependentMarketIntelligenceService(
            IMarketStructureEngine structureEngine = null,
            ITechnicalIndicatorEngine indicatorEngine = null)
        {
            _structureEngine = structureEngine ?? MarketStructureEngine.Instance;
            _indicatorEngine = indicatorEngine ?? TechnicalIndicatorEngine.Instance;
        }

        public static string ResolveHigherTimeframe(string ltf)
        {
            string norm = NormalizeTf(ltf);
            switch (norm)
            {
                case "M1": return "M15";
                case "M5": return "H1";
                case "M15": return "H1";
                case "M30": return "H4";
                case "H1": return "H4";
                case "H4": return "D1";
                case "D1": return "W1";
                default: return "H4";
            }
        }

        public static string NormalizeTf(string tf)
        {
            if (string.IsNullOrWhiteSpace(tf)) return "M15";
            string u = tf.Trim().ToUpperInvariant();
            if (u == "1M" || u == "1") return "M1";
            if (u == "5M" || u == "5") return "M5";
            if (u == "15M" || u == "15") return "M15";
            if (u == "30M" || u == "30") return "M30";
            if (u == "1H" || u == "60") return "H1";
            if (u == "4H" || u == "240") return "H4";
            if (u == "1D" || u == "D") return "D1";
            if (u == "1W" || u == "W") return "W1";
            return u;
        }

        public async Task<IndependentMarketAnalysisDto> AnalyzeInstrumentAsync(
            string symbol,
            string timeframe = "M15",
            IEnumerable<CanonicalCandle> ltfCandles = null,
            IEnumerable<CanonicalCandle> htfCandles = null)
        {
            var bundle = await AnalyzeInstrumentWithSeriesAsync(symbol, timeframe, ltfCandles, htfCandles).ConfigureAwait(false);
            return bundle.Analysis;
        }

        public async Task<(IndependentMarketAnalysisDto Analysis, List<CanonicalCandle> LtfCandles, List<CanonicalCandle> HtfCandles)> AnalyzeInstrumentWithSeriesAsync(
            string symbol,
            string timeframe = "M15",
            IEnumerable<CanonicalCandle> ltfCandles = null,
            IEnumerable<CanonicalCandle> htfCandles = null)
        {
            ExecutionGuard.AssertExecutionProhibited();

            string cleanSymbol = string.IsNullOrWhiteSpace(symbol) ? "XAUUSD" : symbol.Trim().ToUpperInvariant();
            string cleanLtf = NormalizeTf(timeframe);
            string cleanHtf = ResolveHigherTimeframe(cleanLtf);

            string ltfSource = "ClientChartSeries";
            List<CanonicalCandle> ltfList = ltfCandles?.ToList();
            if (ltfList == null || ltfList.Count == 0)
            {
                var loadedLtf = await LoadCandlesWithSourceAsync(cleanSymbol, cleanLtf, 250).ConfigureAwait(false);
                ltfList = loadedLtf.Candles;
                ltfSource = loadedLtf.DataSource;
            }

            List<CanonicalCandle> htfList = htfCandles?.ToList();
            if (htfList == null || htfList.Count == 0)
            {
                var loadedHtf = await LoadCandlesWithSourceAsync(cleanSymbol, cleanHtf, 200).ConfigureAwait(false);
                htfList = loadedHtf.Candles;
            }

            var analysis = AnalyzeSeries(cleanSymbol, cleanLtf, cleanHtf, ltfList, htfList, ltfSource);
            return (analysis, ltfList ?? new List<CanonicalCandle>(), htfList ?? new List<CanonicalCandle>());
        }

        public async Task<List<string>> DiscoverConfiguredInstrumentsAsync(int callerId, bool isSuperAdmin)
        {
            var discovered = new List<string>();
            try
            {
                using (var db = new MyTradeLabContext())
                {
                    var accIds = await db.TradingAccounts
                        .Where(a => a.Status == 1 && (isSuperAdmin || a.CreatedBy == callerId))
                        .Select(a => a.TradingAccountId)
                        .ToListAsync()
                        .ConfigureAwait(false);

                    if (accIds.Count > 0)
                    {
                        var deltaSyms = await db.DeltaExchangePositions
                            .Where(p => accIds.Contains(p.TradingAccountId))
                            .Select(p => p.ProductSymbol)
                            .Distinct()
                            .ToListAsync()
                            .ConfigureAwait(false);
                        discovered.AddRange(deltaSyms);

                        var mt5Syms = await db.Mt5Positions
                            .Where(p => accIds.Contains(p.TradingAccountId))
                            .Select(p => p.Symbol)
                            .Distinct()
                            .ToListAsync()
                            .ConfigureAwait(false);
                        discovered.AddRange(mt5Syms);

                        var tradeSyms = await db.Trades
                            .Where(t => accIds.Contains(t.TradingAccountId) && t.Status != 0 && t.Symbol != null)
                            .OrderByDescending(t => t.OpenTime)
                            .Select(t => t.Symbol)
                            .Distinct()
                            .Take(10)
                            .ToListAsync()
                            .ConfigureAwait(false);
                        discovered.AddRange(tradeSyms);
                    }
                }
            }
            catch { }

            return discovered
                .Concat(DefaultConfiguredInstruments)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim().ToUpperInvariant())
                .Distinct()
                .Take(12)
                .ToList();
        }

        public async Task<MarketScanResultDto> ScanConfiguredInstrumentsAsync(
            IEnumerable<string> symbols = null,
            string timeframe = "M15")
        {
            ExecutionGuard.AssertExecutionProhibited();

            var list = (symbols ?? DefaultConfiguredInstruments)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim().ToUpperInvariant())
                .Distinct()
                .Take(12)
                .ToList();

            var tasks = list.Select(sym => AnalyzeInstrumentAsync(sym, timeframe));
            var results = await Task.WhenAll(tasks).ConfigureAwait(false);

            return new MarketScanResultDto
            {
                InstrumentsScanned = results.Length,
                Opportunities = results
                    .OrderByDescending(r => r.HasSufficientData)
                    .ThenByDescending(r => r.TechnicalConfluenceScore)
                    .ToList(),
                ScannedAtUtc = DateTime.UtcNow
            };
        }

        public IndependentMarketAnalysisDto AnalyzeSeries(
            string symbol,
            string timeframe,
            string higherTimeframe,
            IEnumerable<CanonicalCandle> ltfCandles,
            IEnumerable<CanonicalCandle> htfCandles = null,
            string dataSource = "ClientChartSeries")
        {
            string cleanSymbol = string.IsNullOrWhiteSpace(symbol) ? "XAUUSD" : symbol.Trim().ToUpperInvariant();
            string cleanLtf = NormalizeTf(timeframe);
            string cleanHtf = string.IsNullOrWhiteSpace(higherTimeframe) ? ResolveHigherTimeframe(cleanLtf) : NormalizeTf(higherTimeframe);
            string resolvedSource = string.IsNullOrWhiteSpace(dataSource) ? "ClientChartSeries" : dataSource;

            var validLtf = CandleQualityValidator.ValidateAndSanitizeSeries(ltfCandles ?? Enumerable.Empty<CanonicalCandle>(), out _);
            var validHtf = CandleQualityValidator.ValidateAndSanitizeSeries(htfCandles ?? Enumerable.Empty<CanonicalCandle>(), out _);

            var dto = new IndependentMarketAnalysisDto
            {
                Symbol = cleanSymbol,
                Timeframe = cleanLtf,
                HigherTimeframe = cleanHtf,
                BarsAnalyzed = validLtf.Count,
                HtfBarsAnalyzed = validHtf.Count,
                DataSource = resolvedSource,
                AnalyzedAtUtc = DateTime.UtcNow
            };

            if (validLtf.Count < 20)
            {
                dto.HasSufficientData = false;
                dto.IsDataStale = true;
                dto.DataFreshnessGrade = "MISSING";
                dto.SetupClassification = "INVALID";
                dto.InsufficientDataReason = $"Insufficient historical OHLCV data for {cleanSymbol} ({cleanLtf}): found {validLtf.Count} valid bar(s), minimum 20 required for SMC & indicator detection.";
                dto.HigherTimeframeBias = "INSUFFICIENT_DATA";
                dto.LowerTimeframeBias = "INSUFFICIENT_DATA";
                dto.IndependentMarketBias = "INSUFFICIENT_DATA";
                dto.MarketStructureSummary = dto.InsufficientDataReason;
                dto.ChronologicalNarrative = dto.InsufficientDataReason;
                dto.MarketRegime = "INSUFFICIENT_DATA";
                dto.DealingRangeZone = "UNDEFINED";
                dto.LiquidityCondition = "Unavailable due to insufficient candle history.";
                dto.OpportunityDirection = "NONE";
                dto.MissingConfirmations.Add($"Minimum 20 verified {cleanLtf} candles required (found {validLtf.Count}).");
                dto.ScannerReasons.Add(dto.InsufficientDataReason);
                dto.Warnings.Add(dto.InsufficientDataReason);
                return dto;
            }

            var latestBar = validLtf[validLtf.Count - 1];
            long ltfLastTs = latestBar.TimestampUtc;
            long htfLastTs = validHtf.Count > 0 ? validHtf[validHtf.Count - 1].TimestampUtc : 0L;
            decimal htfLastClose = validHtf.Count > 0 ? validHtf[validHtf.Count - 1].Close : 0m;
            long nowEpochSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long candleAgeSec = Math.Max(0L, nowEpochSec - ltfLastTs);
            long expectedTfSec = MapTfSeconds(cleanLtf);
            long staleThresholdSec = Math.Max(1800L, expectedTfSec * 3L);
            bool isStale = candleAgeSec > staleThresholdSec;
            string freshnessGrade = candleAgeSec <= expectedTfSec * 2L ? "LIVE" : (isStale ? "STALE" : "ACCEPTABLE");

            string snapKey = $"{cleanSymbol}|{cleanLtf}|{cleanHtf}|{resolvedSource}|{validLtf.Count}|{ltfLastTs}|{latestBar.Close:0.#####}|{validHtf.Count}|{htfLastTs}|{htfLastClose:0.#####}";

            if (_snapshotCache.TryGetValue(snapKey, out var cached) && cached.ExpiryUtc > DateTime.UtcNow)
            {
                AiProviderRouter.Instance.RecordMarketSnapshotCacheHit(0);
                var cloned = Newtonsoft.Json.JsonConvert.DeserializeObject<IndependentMarketAnalysisDto>(
                    Newtonsoft.Json.JsonConvert.SerializeObject(cached.Dto));
                if (cloned != null)
                {
                    cloned.FromSnapshotCache = true;
                    cloned.LastCandleAgeSeconds = candleAgeSec;
                    cloned.IsDataStale = isStale;
                    cloned.DataFreshnessGrade = freshnessGrade;
                    return cloned;
                }
            }

            dto.HasSufficientData = true;
            dto.CurrentPrice = latestBar.Close;
            dto.LatestLtfTimestampUtc = ltfLastTs;
            dto.LatestHtfTimestampUtc = htfLastTs;
            dto.LastCandleAgeSeconds = candleAgeSec;
            dto.IsDataStale = isStale;
            dto.DataFreshnessGrade = freshnessGrade;
            if (isStale)
            {
                dto.Warnings.Add($"Candle feed is stale ({candleAgeSec / 60}m old vs {staleThresholdSec / 60}m {cleanLtf} threshold). Verify market session / live stream.");
            }
            dto.ActiveTradingSession = ClassifyUtcSession(latestBar.TimestampUtc);

            // Deterministic SMC analysis (zero-lookahead)
            var ltfSmc = _structureEngine.Analyze(validLtf, cleanSymbol, cleanLtf);
            var htfSmc = validHtf.Count >= 20 ? _structureEngine.Analyze(validHtf, cleanSymbol, cleanHtf) : null;

            // Deterministic technical indicators
            IndicatorSnapshot ind = null;
            try
            {
                ind = _indicatorEngine.ComputeLatestSnapshot(validLtf);
            }
            catch
            {
                ind = null;
            }

            dto.Ema20 = ind?.Ema20;
            dto.Ema50 = ind?.Ema50;
            dto.Rsi14 = ind?.Rsi14;
            dto.Atr14 = ind?.Atr14;

            if (validLtf.Count >= 20)
            {
                decimal avgVol = validLtf.Skip(validLtf.Count - 20).Take(19).Average(c => c.Volume);
                if (avgVol > 0m)
                {
                    dto.AvgVolumeRatio = Math.Round(latestBar.Volume / avgVol, 2);
                }
            }

            // LTF bias
            string ltfBias = ltfSmc.CurrentBias == StructureDirection.Bullish
                ? "BULLISH"
                : (ltfSmc.CurrentBias == StructureDirection.Bearish ? "BEARISH" : "NEUTRAL");

            if (ltfBias == "NEUTRAL" && dto.Ema20.HasValue && dto.Ema50.HasValue)
            {
                if (latestBar.Close > dto.Ema20.Value && dto.Ema20.Value > dto.Ema50.Value) ltfBias = "BULLISH";
                else if (latestBar.Close < dto.Ema20.Value && dto.Ema20.Value < dto.Ema50.Value) ltfBias = "BEARISH";
            }
            dto.LowerTimeframeBias = ltfBias;

            // HTF bias
            string htfBias = "INSUFFICIENT_DATA";
            if (htfSmc != null)
            {
                htfBias = htfSmc.CurrentBias == StructureDirection.Bullish
                    ? "BULLISH"
                    : (htfSmc.CurrentBias == StructureDirection.Bearish ? "BEARISH" : "NEUTRAL");
                if (htfBias == "NEUTRAL")
                {
                    var htfInd = _indicatorEngine.ComputeLatestSnapshot(validHtf);
                    if (htfInd?.Ema20 != null && htfInd?.Ema50 != null)
                    {
                        htfBias = validHtf.Last().Close >= htfInd.Ema50.Value && htfInd.Ema20.Value >= htfInd.Ema50.Value
                            ? "BULLISH"
                            : "BEARISH";
                    }
                }
            }
            else
            {
                dto.Warnings.Add($"Higher timeframe ({cleanHtf}) candles unavailable (<20 bars); HTF confluence cannot be verified independently.");
            }
            dto.HigherTimeframeBias = htfBias;

            dto.IsHtfLtfAligned = htfBias != "INSUFFICIENT_DATA" && htfBias != "NEUTRAL" && string.Equals(htfBias, ltfBias, StringComparison.OrdinalIgnoreCase);

            // Overall Independent Bias
            if (dto.IsHtfLtfAligned)
            {
                dto.IndependentMarketBias = ltfBias;
            }
            else if (htfBias == "BULLISH" || htfBias == "BEARISH")
            {
                dto.IndependentMarketBias = ltfBias == "NEUTRAL" ? htfBias : "NEUTRAL";
            }
            else
            {
                dto.IndependentMarketBias = ltfBias;
            }

            // Dealing Range / Premium & Discount
            if (ltfSmc.DealingRange != null && ltfSmc.DealingRange.RangeHigh > ltfSmc.DealingRange.RangeLow)
            {
                dto.DealingRangeZone = (ltfSmc.DealingRange.CurrentZone ?? "Undefined").ToUpperInvariant();
                dto.DealingRangePercent = ltfSmc.DealingRange.RangePercent;
                dto.DealingRangeHigh = ltfSmc.DealingRange.RangeHigh;
                dto.DealingRangeLow = ltfSmc.DealingRange.RangeLow;
            }
            else
            {
                dto.DealingRangeZone = "UNDEFINED";
            }

            // Market Regime Classification
            dto.MarketRegime = ClassifyMarketRegime(validLtf, ltfSmc, dto);

            // SMC Key Zones (BOS, CHOCH, FVG, OB, Liquidity Pools, Sweeps)
            var breaks = ltfSmc.Events.Where(e => e.EventType == MarketStructureEventType.BOS || e.EventType == MarketStructureEventType.CHOCH)
                .OrderByDescending(e => e.ConfirmedTimestampUtc).Take(3).ToList();
            var sweeps = ltfSmc.Events.Where(e => e.EventType == MarketStructureEventType.LiquiditySweep)
                .OrderByDescending(e => e.ConfirmedTimestampUtc).Take(2).ToList();
            var fvgs = (ltfSmc.ActiveFairValueGaps ?? new List<SmcEventEvidence>()).OrderByDescending(f => f.ConfirmedTimestampUtc).Take(3).ToList();
            var obs = (ltfSmc.ActiveOrderBlocks ?? new List<SmcEventEvidence>()).OrderByDescending(o => o.ConfirmedTimestampUtc).Take(3).ToList();
            var liqPools = (ltfSmc.LiquidityPools ?? new List<SmcEventEvidence>()).OrderByDescending(l => l.ConfirmedTimestampUtc).Take(3).ToList();

            foreach (var ev in breaks.Concat(sweeps).Concat(fvgs).Concat(obs).Concat(liqPools))
            {
                decimal hi = ev.PriceZone?.Top ?? ev.PriceLevel;
                decimal lo = ev.PriceZone?.Bottom ?? ev.PriceLevel;
                dto.KeyZones.Add(new SmcKeyZoneDto
                {
                    ZoneType = ev.EventTypeName.ToUpperInvariant(),
                    Direction = ev.DirectionName.ToUpperInvariant(),
                    PriceHigh = Math.Round(hi, 5),
                    PriceLow = Math.Round(lo, 5),
                    Midpoint = Math.Round((hi + lo) / 2m, 5),
                    EventTimestampUtc = ev.ConfirmedTimestampUtc > 0 ? ev.ConfirmedTimestampUtc : ev.EventTimestampUtc,
                    IsMitigated = ev.IsMitigated,
                    Explanation = ev.SupportingEvidence ?? ev.DetectionRule
                });
            }

            // Liquidity summary
            var latestSweep = sweeps.FirstOrDefault();
            var bsl = liqPools.FirstOrDefault(l => l.EventType == MarketStructureEventType.BuySideLiquidity);
            var ssl = liqPools.FirstOrDefault(l => l.EventType == MarketStructureEventType.SellSideLiquidity);
            var liqParts = new List<string>();
            if (latestSweep != null) liqParts.Add($"Recent {latestSweep.DirectionName} sweep @ {latestSweep.PriceLevel:0.####}");
            if (bsl != null) liqParts.Add($"BSL pool @ {bsl.PriceLevel:0.####}");
            if (ssl != null) liqParts.Add($"SSL pool @ {ssl.PriceLevel:0.####}");
            dto.LiquidityCondition = liqParts.Count > 0 ? string.Join(" | ", liqParts) : "No prominent resting BSL/SSL pools detected in recent swings.";

            // Structure summary & confluence scoring
            int bosCount = breaks.Count(b => b.EventType == MarketStructureEventType.BOS);
            int chochCount = breaks.Count(b => b.EventType == MarketStructureEventType.CHOCH);
            var lastBreak = breaks.FirstOrDefault();
            dto.MarketStructureSummary = lastBreak != null
                ? $"{lastBreak.DirectionName} {lastBreak.EventTypeName} @ {lastBreak.PriceLevel:0.####}; {obs.Count} active OB(s), {fvgs.Count} active FVG(s), Zone: {dto.DealingRangeZone} ({dto.DealingRangePercent:0.#}%)."
                : $"Sideways structure across {validLtf.Count} bars; {obs.Count} active OB(s), {fvgs.Count} active FVG(s), Zone: {dto.DealingRangeZone}.";

            int score = 45;
            if (dto.IsHtfLtfAligned) { score += 20; dto.Evidence.Add($"HTF ({cleanHtf}: {htfBias}) and LTF ({cleanLtf}: {ltfBias}) structures aligned."); }
            else if (htfBias != "INSUFFICIENT_DATA" && htfBias != ltfBias)
            {
                score -= 10;
                dto.Warnings.Add($"HTF ({cleanHtf}: {htfBias}) conflicts with LTF ({cleanLtf}: {ltfBias}).");
            }

            if (chochCount > 0) { score += 10; dto.Evidence.Add($"{chochCount} recent CHoCH structural shift event(s) detected."); }
            if (bosCount > 0) { score += 8; dto.Evidence.Add($"{bosCount} BOS continuation break(s) detected."); }
            if (sweeps.Count > 0) { score += 10; dto.Evidence.Add($"Liquidity sweep detected at {sweeps[0].PriceLevel:0.####}."); }
            if (fvgs.Count > 0) { score += 5; dto.Evidence.Add($"{fvgs.Count} unmitigated FVG zone(s) nearby."); }
            if (obs.Count > 0) { score += 5; dto.Evidence.Add($"{obs.Count} active Order Block origin(s) mapped."); }

            if (dto.IndependentMarketBias == "BULLISH" && dto.DealingRangeZone == "DISCOUNT")
            {
                score += 8;
                dto.Evidence.Add("Price sits in Discount zone of dealing range favoring Longs.");
            }
            else if (dto.IndependentMarketBias == "BEARISH" && dto.DealingRangeZone == "PREMIUM")
            {
                score += 8;
                dto.Evidence.Add("Price sits in Premium zone of dealing range favoring Shorts.");
            }
            else if ((dto.IndependentMarketBias == "BULLISH" && dto.DealingRangeZone == "PREMIUM") ||
                     (dto.IndependentMarketBias == "BEARISH" && dto.DealingRangeZone == "DISCOUNT"))
            {
                score -= 8;
                dto.Warnings.Add($"Price is extended in {dto.DealingRangeZone} against optimal institutional entry pricing.");
            }

            if (dto.AvgVolumeRatio.HasValue && dto.AvgVolumeRatio.Value >= 1.25m)
            {
                score += 4;
                dto.Evidence.Add($"Volume expansion {dto.AvgVolumeRatio.Value:0.##}x above 20-bar average.");
            }

            dto.TechnicalConfluenceScore = Math.Max(0, Math.Min(100, score));
            dto.OpportunityDirection = (dto.IndependentMarketBias == "BULLISH" && dto.TechnicalConfluenceScore >= 60)
                ? "BUY"
                : ((dto.IndependentMarketBias == "BEARISH" && dto.TechnicalConfluenceScore >= 60) ? "SELL" : "NONE");

            // Phase 9: Deterministic Chronological Market Narrative strictly grounded in actual events
            BuildChronologicalNarrative(dto, cleanHtf, cleanLtf, htfBias, ltfBias, ltfSmc, breaks, sweeps, fvgs, obs);

            // Phase 10: Live Setup Scanner Classification (VALID / WAIT / INVALID — zero fictional prices)
            ClassifyLiveScannerOpportunity(dto, obs, fvgs, sweeps, breaks);

            if (_snapshotCache.Count > 200) _snapshotCache.Clear();
            _snapshotCache[snapKey] = (dto, DateTime.UtcNow.AddSeconds(45));

            return dto;
        }

        private static void ClassifyLiveScannerOpportunity(
            IndependentMarketAnalysisDto dto,
            List<SmcEventEvidence> obs,
            List<SmcEventEvidence> fvgs,
            List<SmcEventEvidence> sweeps,
            List<SmcEventEvidence> breaks)
        {
            if (dto == null || !dto.HasSufficientData)
            {
                return;
            }

            string dir = dto.OpportunityDirection;
            if (dir != "BUY" && dir != "SELL")
            {
                dir = dto.IndependentMarketBias == "BULLISH" ? "BUY" : (dto.IndependentMarketBias == "BEARISH" ? "SELL" : "NONE");
            }

            var reasons = new List<string>();
            var missing = new List<string>();

            if (dto.IsHtfLtfAligned)
                reasons.Add($"HTF ({dto.HigherTimeframe}) & LTF ({dto.Timeframe}) aligned {dto.IndependentMarketBias}.");
            else if (dto.HigherTimeframeBias == "INSUFFICIENT_DATA")
                missing.Add($"Higher timeframe ({dto.HigherTimeframe}) structure unavailable.");
            else if (dto.HigherTimeframeBias != dto.LowerTimeframeBias)
                missing.Add($"HTF ({dto.HigherTimeframe}: {dto.HigherTimeframeBias}) conflicts with LTF ({dto.LowerTimeframeBias}).");

            if (sweeps.Count > 0) reasons.Add($"Liquidity sweep @ {sweeps[0].PriceLevel:0.####}.");
            if (breaks.Count > 0) reasons.Add($"{breaks[0].DirectionName} {breaks[0].EventTypeName} @ {breaks[0].PriceLevel:0.####}.");
            if (fvgs.Count > 0) reasons.Add($"{fvgs.Count} FVG zone(s) mapped.");
            if (obs.Count > 0) reasons.Add($"{obs.Count} active Order Block(s) mapped.");

            if (dto.IsDataStale)
            {
                missing.Add($"Stale feed ({dto.LastCandleAgeSeconds / 60}m old) — awaiting live candle update.");
            }
            if (dir == "NONE")
            {
                missing.Add("No directional structure edge (Consolidation / Neutral bias).");
            }

            SmcEventEvidence alignedOb = obs.FirstOrDefault(o =>
                (dir == "BUY" && o.Direction == StructureDirection.Bullish) ||
                (dir == "SELL" && o.Direction == StructureDirection.Bearish));
            SmcEventEvidence alignedFvg = fvgs.FirstOrDefault(f =>
                (dir == "BUY" && f.Direction == StructureDirection.Bullish) ||
                (dir == "SELL" && f.Direction == StructureDirection.Bearish));

            decimal atr = dto.Atr14 ?? (dto.CurrentPrice * 0.003m);
            if (dir == "BUY")
            {
                dto.PotentialEntryPrice = alignedOb?.PriceZone != null
                    ? Math.Round((alignedOb.PriceZone.Bottom + alignedOb.PriceZone.Top) / 2m, 5)
                    : (alignedFvg?.PriceZone != null ? Math.Round((alignedFvg.PriceZone.Bottom + alignedFvg.PriceZone.Top) / 2m, 5) : dto.CurrentPrice);
                dto.InvalidationLevel = alignedOb?.PriceZone != null
                    ? Math.Round(alignedOb.PriceZone.Bottom - atr * 0.3m, 5)
                    : Math.Round(dto.CurrentPrice - atr * 1.3m, 5);
            }
            else if (dir == "SELL")
            {
                dto.PotentialEntryPrice = alignedOb?.PriceZone != null
                    ? Math.Round((alignedOb.PriceZone.Bottom + alignedOb.PriceZone.Top) / 2m, 5)
                    : (alignedFvg?.PriceZone != null ? Math.Round((alignedFvg.PriceZone.Bottom + alignedFvg.PriceZone.Top) / 2m, 5) : dto.CurrentPrice);
                dto.InvalidationLevel = alignedOb?.PriceZone != null
                    ? Math.Round(alignedOb.PriceZone.Top + atr * 0.3m, 5)
                    : Math.Round(dto.CurrentPrice + atr * 1.3m, 5);
            }
            else
            {
                dto.PotentialEntryPrice = null;
                dto.InvalidationLevel = null;
            }

            bool conflictingBias = dto.HigherTimeframeBias != "INSUFFICIENT_DATA" &&
                                   dto.HigherTimeframeBias != "NEUTRAL" &&
                                   dto.LowerTimeframeBias != "NEUTRAL" &&
                                   !string.Equals(dto.HigherTimeframeBias, dto.LowerTimeframeBias, StringComparison.OrdinalIgnoreCase);

            if (!conflictingBias && dir == "NONE" && dto.TechnicalConfluenceScore < 35)
            {
                dto.SetupClassification = "INVALID";
            }
            else if (conflictingBias || dto.IsDataStale || dir == "NONE" || dto.TechnicalConfluenceScore < 60 || missing.Count > 0)
            {
                dto.SetupClassification = "WAIT";
            }
            else
            {
                dto.SetupClassification = "VALID";
            }

            dto.ScannerReasons = reasons;
            dto.MissingConfirmations = missing;
        }

        private static void BuildChronologicalNarrative(
            IndependentMarketAnalysisDto dto,
            string cleanHtf,
            string cleanLtf,
            string htfBias,
            string ltfBias,
            MarketStructureAnalysisResult ltfSmc,
            List<SmcEventEvidence> breaks,
            List<SmcEventEvidence> sweeps,
            List<SmcEventEvidence> fvgs,
            List<SmcEventEvidence> obs)
        {
            var steps = new List<NarrativeEventStepDto>();
            int order = 1;

            if (htfBias != "INSUFFICIENT_DATA")
            {
                steps.Add(new NarrativeEventStepDto
                {
                    StepOrder = order++,
                    Timeframe = cleanHtf,
                    EventType = "HTF_BIAS",
                    PriceLevel = dto.CurrentPrice,
                    EventTimestampUtc = dto.LatestHtfTimestampUtc,
                    IsoTimestampUtc = dto.LatestHtfTimestampUtc > 0 ? DateTimeOffset.FromUnixTimeSeconds(dto.LatestHtfTimestampUtc).UtcDateTime.ToString("u") : "",
                    Description = $"HTF ({cleanHtf}) {htfBias.ToLowerInvariant()} structure"
                });
            }

            var chronoEvents = ltfSmc.Events
                .Where(e => e.EventType == MarketStructureEventType.LiquiditySweep ||
                            e.EventType == MarketStructureEventType.BOS ||
                            e.EventType == MarketStructureEventType.CHOCH ||
                            e.EventType == MarketStructureEventType.Displacement ||
                            e.EventType == MarketStructureEventType.FairValueGap ||
                            e.EventType == MarketStructureEventType.OrderBlock)
                .OrderBy(e => e.ConfirmedTimestampUtc > 0 ? e.ConfirmedTimestampUtc : e.EventTimestampUtc)
                .ThenBy(e => e.BarIndex)
                .ToList();

            var tailEvents = chronoEvents.Skip(Math.Max(0, chronoEvents.Count - 5)).ToList();
            foreach (var ev in tailEvents)
            {
                long ts = ev.ConfirmedTimestampUtc > 0 ? ev.ConfirmedTimestampUtc : ev.EventTimestampUtc;
                string label;
                switch (ev.EventType)
                {
                    case MarketStructureEventType.LiquiditySweep:
                        label = $"{ev.DirectionName.ToLowerInvariant()} liquidity swept @ {ev.PriceLevel:0.####}";
                        break;
                    case MarketStructureEventType.CHOCH:
                        label = $"{ev.DirectionName.ToLowerInvariant()} CHOCH @ {ev.PriceLevel:0.####}";
                        break;
                    case MarketStructureEventType.BOS:
                        label = $"{ev.DirectionName.ToLowerInvariant()} BOS @ {ev.PriceLevel:0.####}";
                        break;
                    case MarketStructureEventType.Displacement:
                        label = $"{ev.DirectionName.ToLowerInvariant()} displacement candle";
                        break;
                    case MarketStructureEventType.FairValueGap:
                        label = ev.PriceZone != null
                            ? $"{ev.DirectionName.ToLowerInvariant()} FVG ({ev.PriceZone.Bottom:0.####}-{ev.PriceZone.Top:0.####})"
                            : $"{ev.DirectionName.ToLowerInvariant()} FVG @ {ev.PriceLevel:0.####}";
                        break;
                    case MarketStructureEventType.OrderBlock:
                        label = ev.PriceZone != null
                            ? $"{ev.DirectionName.ToLowerInvariant()} OB ({ev.PriceZone.Bottom:0.####}-{ev.PriceZone.Top:0.####})"
                            : $"{ev.DirectionName.ToLowerInvariant()} OB @ {ev.PriceLevel:0.####}";
                        break;
                    default:
                        label = $"{ev.EventTypeName} @ {ev.PriceLevel:0.####}";
                        break;
                }

                steps.Add(new NarrativeEventStepDto
                {
                    StepOrder = order++,
                    Timeframe = cleanLtf,
                    EventType = ev.EventTypeName.ToUpperInvariant(),
                    PriceLevel = ev.PriceLevel,
                    EventTimestampUtc = ts,
                    IsoTimestampUtc = ts > 0 ? DateTimeOffset.FromUnixTimeSeconds(ts).UtcDateTime.ToString("u") : "",
                    Description = label
                });
            }

            if (steps.Count == 0)
            {
                steps.Add(new NarrativeEventStepDto
                {
                    StepOrder = 1,
                    Timeframe = cleanLtf,
                    EventType = "CONSOLIDATION",
                    PriceLevel = dto.CurrentPrice,
                    EventTimestampUtc = dto.LatestLtfTimestampUtc,
                    Description = $"Consolidation / balanced range ({dto.DealingRangeZone}) — awaiting structural break"
                });
            }
            else
            {
                string nextExpectation = dto.OpportunityDirection == "NONE"
                    ? $"price in {dto.DealingRangeZone} ({dto.MarketRegime}) — wait for aligned confirmation"
                    : $"price in {dto.DealingRangeZone} — {dto.OpportunityDirection} retracement/continuation watch";
                steps.Add(new NarrativeEventStepDto
                {
                    StepOrder = order++,
                    Timeframe = cleanLtf,
                    EventType = "CURRENT_STATE",
                    PriceLevel = dto.CurrentPrice,
                    EventTimestampUtc = dto.LatestLtfTimestampUtc,
                    Description = nextExpectation
                });
            }

            dto.MarketNarrativeSteps = steps;
            dto.ChronologicalNarrative = string.Join(" \u2192 ", steps.Select(s => s.Description));
        }

        private static string ClassifyMarketRegime(List<CanonicalCandle> candles, MarketStructureAnalysisResult smc, IndependentMarketAnalysisDto dto)
        {
            if (dto.Atr14.HasValue && dto.CurrentPrice > 0m)
            {
                decimal atrPct = dto.Atr14.Value / dto.CurrentPrice * 100m;
                if (atrPct >= 1.2m && dto.AvgVolumeRatio.HasValue && dto.AvgVolumeRatio.Value >= 1.5m)
                {
                    return "EXPANSION";
                }
                if (atrPct <= 0.12m)
                {
                    return "COMPRESSION";
                }
            }

            if (smc.CurrentBias == StructureDirection.Bullish) return "TRENDING_BULL";
            if (smc.CurrentBias == StructureDirection.Bearish) return "TRENDING_BEAR";
            return "RANGING";
        }

        public static string ClassifyUtcSession(long unixSeconds)
        {
            var dt = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).UtcDateTime;
            int h = dt.Hour;
            if (h >= 0 && h < 7) return "Asia";
            if (h >= 7 && h < 13) return "London";
            if (h >= 13 && h < 17) return "NYAM";
            if (h >= 17 && h < 22) return "NYPM";
            return "Rollover";
        }

        private static async Task<(List<CanonicalCandle> Candles, string DataSource)> LoadCandlesWithSourceAsync(string symbol, string timeframe, int limit)
        {
            List<CanonicalCandle> dbCandles = null;
            string source = "Unavailable";
            int tfSec = MapTfSeconds(timeframe);
            long staleCutoffSec = Math.Max(1800, tfSec * 3);
            long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            // 1. Try local SQL Server HistoricalCandles via UnifiedMarketDataService
            try
            {
                var dbRes = await UnifiedMarketDataService.Instance.GetCandlesAsync(symbol, timeframe, limit).ConfigureAwait(false);
                if (dbRes?.Candles != null && dbRes.Candles.Count >= 20)
                {
                    dbCandles = dbRes.Candles;
                    source = string.IsNullOrWhiteSpace(dbRes.Provider) ? "UnifiedDatabase" : dbRes.Provider;
                    long latestDb = dbCandles.Max(c => c.TimestampUtc);
                    if (nowSec - latestDb <= staleCutoffSec)
                    {
                        source = TryMergeLiveQuoteIntoCandles(symbol, timeframe, dbCandles, source);
                        return (dbCandles, source);
                    }
                }
            }
            catch { }

            // 2. Try read-only Twelve Data OHLCV bars (Forex / Commodities / Crypto when key configured)
            if (!string.Equals(symbol, "XAUTUSD", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var mktSvc = new MarketDataService();
                    var tdBars = await mktSvc.GetTwelveDataCandlesAsync(symbol, timeframe, Math.Min(250, limit)).ConfigureAwait(false);
                    if (tdBars != null && tdBars.Count >= 20)
                    {
                        var tdList = tdBars
                            .Where(c => c != null && c.time > 0 && c.high >= c.low && c.close > 0m)
                            .OrderBy(c => c.time)
                            .Select(c => new CanonicalCandle
                            {
                                Symbol = symbol,
                                Timeframe = timeframe,
                                TimestampUtc = c.time,
                                Open = c.open,
                                High = c.high,
                                Low = c.low,
                                Close = c.close,
                                Volume = c.volume ?? 100m,
                                Provenance = DataProvenance.BrokerHistorical,
                                IsCompleted = true
                            })
                            .ToList();
                        if (tdList.Count >= 20)
                        {
                            string tdSource = TryMergeLiveQuoteIntoCandles(symbol, timeframe, tdList, "TwelveData");
                            return (tdList, tdSource);
                        }
                    }
                }
                catch { }
            }

            // 3. Try read-only Delta Exchange India public candles for any crypto / gold perp symbol
            try
            {
                string deltaSym = ResolveDeltaSymbol(symbol);
                if (!string.IsNullOrEmpty(deltaSym))
                {
                    string res = MapDeltaResolution(timeframe);
                    long end = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    long start = end - (long)Math.Max(60, limit) * tfSec;
                    var deltaSvc = new DeltaExchangeService("IndiaProduction");
                    var hist = await deltaSvc.GetPublicHistoryCandlesAsync(deltaSym, res, start, end).ConfigureAwait(false);
                    if (hist != null && hist.Success && hist.Result != null && hist.Result.Count > 0)
                    {
                        var deltaList = hist.Result
                            .Where(c => c.Time > 0 && c.High >= c.Low && c.Close > 0)
                            .OrderBy(c => c.Time)
                            .Select(c => new CanonicalCandle
                            {
                                Symbol = symbol,
                                Timeframe = timeframe,
                                TimestampUtc = c.Time,
                                Open = c.Open,
                                High = c.High,
                                Low = c.Low,
                                Close = c.Close,
                                Volume = c.Volume,
                                Provenance = DataProvenance.BrokerHistorical,
                                IsCompleted = true
                            })
                            .ToList();
                        if (deltaList.Count >= 20)
                        {
                            string dSource = TryMergeLiveQuoteIntoCandles(symbol, timeframe, deltaList, "DeltaExchangePublic");
                            return (deltaList, dSource);
                        }
                    }
                }
            }
            catch { }

            if (dbCandles != null && dbCandles.Count >= 20)
            {
                source = TryMergeLiveQuoteIntoCandles(symbol, timeframe, dbCandles, source);
                return (dbCandles, source);
            }

            return (new List<CanonicalCandle>(), "Unavailable");
        }

        private static string TryMergeLiveQuoteIntoCandles(string symbol, string timeframe, List<CanonicalCandle> candles, string baseSource)
        {
            if (candles == null || candles.Count == 0) return baseSource;

            long tfSec = MapTfSeconds(timeframe);
            var last = candles[candles.Count - 1];

            // 1. Check sub-second MT5 live tick stream
            try
            {
                var tick = ProjectAPI.Controllers.api.MarketDataController.TryGetLatestTick(symbol);
                if (tick != null && tick.Close > 0m && tick.Time >= last.TimestampUtc)
                {
                    long bucket = (tick.Time / tfSec) * tfSec;
                    if (bucket == last.TimestampUtc)
                    {
                        last.Close = tick.Close;
                        last.High = Math.Max(last.High, tick.Close);
                        last.Low = Math.Min(last.Low, tick.Close);
                    }
                    else if (bucket > last.TimestampUtc)
                    {
                        candles.Add(new CanonicalCandle
                        {
                            Symbol = symbol,
                            Timeframe = timeframe,
                            TimestampUtc = bucket,
                            Open = tick.Open > 0m ? tick.Open : tick.Close,
                            High = tick.High > 0m ? Math.Max(tick.High, tick.Close) : tick.Close,
                            Low = tick.Low > 0m ? Math.Min(tick.Low, tick.Close) : tick.Close,
                            Close = tick.Close,
                            Volume = tick.Volume > 0m ? tick.Volume : 1m,
                            Provenance = DataProvenance.BrokerLive,
                            IsCompleted = false
                        });
                    }
                    return $"{baseSource}+MT5LiveTick";
                }
            }
            catch { }

            // 2. Check active Delta Exchange WebSocket live quote
            try
            {
                if (DeltaExchangeWebSocketService.Instance.IsConnected)
                {
                    string deltaSym = ResolveDeltaSymbol(symbol) ?? symbol;
                    var quote = DeltaExchangeWebSocketService.Instance.GetLatestQuote(deltaSym) ??
                                DeltaExchangeWebSocketService.Instance.GetLatestQuote(symbol);
                    if (quote.HasValue && quote.Value.LastPrice > 0m)
                    {
                        long nowBucket = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() / tfSec) * tfSec;
                        decimal px = quote.Value.LastPrice;
                        if (nowBucket == last.TimestampUtc)
                        {
                            last.Close = px;
                            last.High = Math.Max(last.High, px);
                            last.Low = Math.Min(last.Low, px);
                        }
                        else if (nowBucket > last.TimestampUtc && (nowBucket - last.TimestampUtc) <= tfSec * 2)
                        {
                            candles.Add(new CanonicalCandle
                            {
                                Symbol = symbol,
                                Timeframe = timeframe,
                                TimestampUtc = nowBucket,
                                Open = px,
                                High = px,
                                Low = px,
                                Close = px,
                                Volume = 1m,
                                Provenance = DataProvenance.BrokerLive,
                                IsCompleted = false
                            });
                        }
                        return $"{baseSource}+DeltaWebSocket";
                    }
                }
            }
            catch { }

            return baseSource;
        }

        private static string ResolveDeltaSymbol(string symbol)
        {
            string s = (symbol ?? "").Trim().ToUpperInvariant().Replace("/", "").Replace("-", "");
            if (s == "XAUUSD" || s == "XAUTUSD" || s == "GOLD") return "XAUTUSD";
            if (s == "BTCUSDT") return "BTCUSD";
            if (s == "ETHUSDT") return "ETHUSD";
            if (s == "SOLUSDT") return "SOLUSD";
            if (s.EndsWith("USDT") && s.Length > 4) return s.Substring(0, s.Length - 1);
            // Major spot FX pairs do not trade on Delta Exchange crypto perp book
            string[] fxPairs = new[] { "EURUSD", "GBPUSD", "USDJPY", "AUDUSD", "USDCAD", "USDCHF", "NZDUSD", "EURGBP", "EURJPY", "GBPJPY" };
            if (fxPairs.Contains(s)) return null;
            if (s.EndsWith("USD")) return s;
            return null;
        }

        private static string MapDeltaResolution(string tf)
        {
            switch (NormalizeTf(tf))
            {
                case "M1": return "1m";
                case "M5": return "5m";
                case "M15": return "15m";
                case "M30": return "30m";
                case "H1": return "1h";
                case "H4": return "4h";
                case "D1": return "1d";
                case "W1": return "1w";
                default: return "15m";
            }
        }

        private static int MapTfSeconds(string tf)
        {
            switch (NormalizeTf(tf))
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
