using System;
using System.Collections.Generic;
using System.Linq;
using Project;
using ProjectAPI.Controllers.api;
using ProjectAPI.Models.MarketData;
using ProjectAPI.Services.MarketData;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class MarketDataFoundationTests
    {
        // =========================================================================
        // 1. SYNTHETIC BROWNIAN DATA EXCLUSION
        // =========================================================================

        [Fact]
        public void SyntheticCandles_AreExcludedFromAnalyticalPipelines()
        {
            var syntheticCandle = new CanonicalCandle
            {
                Symbol = "XAUUSD",
                Timeframe = "M15",
                TimestampUtc = 1700000000,
                Open = 2000.00m,
                High = 2010.00m,
                Low = 1995.00m,
                Close = 2005.00m,
                Volume = 500m,
                Provenance = DataProvenance.SyntheticBrownian,
                SourceMetadata = "Brownian_Geometric_Generator"
            };

            bool isValid = CandleQualityValidator.ValidateCandle(syntheticCandle, out string failureReason);

            Assert.False(isValid);
            Assert.Contains("Synthetic Brownian candles are strictly prohibited", failureReason);

            var series = new List<CanonicalCandle>
            {
                syntheticCandle,
                new CanonicalCandle
                {
                    Symbol = "XAUUSD",
                    Timeframe = "M15",
                    TimestampUtc = 1700000900,
                    Open = 2005.00m,
                    High = 2015.00m,
                    Low = 2002.00m,
                    Close = 2010.00m,
                    Volume = 600m,
                    Provenance = DataProvenance.BrokerHistorical,
                    SourceMetadata = "MT5_Terminal"
                }
            };

            var sanitized = CandleQualityValidator.ValidateAndSanitizeSeries(series, out var report);

            Assert.Equal(1, report.RejectedSyntheticCount);
            Assert.Single(sanitized);
            Assert.Equal(DataProvenance.BrokerHistorical, sanitized[0].Provenance);
        }

        // =========================================================================
        // 2. UNKNOWN PROVENANCE REJECTION
        // =========================================================================

        [Fact]
        public void UnknownProvenanceCandles_AreRejectedByDefault()
        {
            var unknownCandle = new CanonicalCandle
            {
                Symbol = "BTCUSD",
                Timeframe = "H1",
                TimestampUtc = 1700000000,
                Open = 60000.00m,
                High = 60500.00m,
                Low = 59800.00m,
                Close = 60200.00m,
                Volume = 10m,
                Provenance = DataProvenance.Unknown
            };

            bool isValid = CandleQualityValidator.ValidateCandle(unknownCandle, out string failureReason);

            Assert.False(isValid);
            Assert.Contains("unknown or unverified data provenance", failureReason);

            var series = new List<CanonicalCandle> { unknownCandle };
            var sanitized = CandleQualityValidator.ValidateAndSanitizeSeries(series, out var report);

            Assert.Equal(1, report.RejectedUnknownCount);
            Assert.Empty(sanitized);
        }

        // =========================================================================
        // 3. INVALID OHLC BOUNDS REJECTION
        // =========================================================================

        [Fact]
        public void InvalidOhlcCandles_AreRejected()
        {
            // Case A: High < Low
            var highLessThanLow = new CanonicalCandle
            {
                Symbol = "EURUSD",
                TimestampUtc = 1700000000,
                Open = 1.0850m,
                High = 1.0800m, // High < Low!
                Low = 1.0890m,
                Close = 1.0860m,
                Volume = 100m,
                Provenance = DataProvenance.BrokerHistorical
            };

            // Case B: High < Open
            var highLessThanOpen = new CanonicalCandle
            {
                Symbol = "EURUSD",
                TimestampUtc = 1700000900,
                Open = 1.0900m,
                High = 1.0880m, // High < Open!
                Low = 1.0850m,
                Close = 1.0870m,
                Volume = 100m,
                Provenance = DataProvenance.BrokerHistorical
            };

            // Case C: Low > Close
            var lowGreaterThanClose = new CanonicalCandle
            {
                Symbol = "EURUSD",
                TimestampUtc = 1700001800,
                Open = 1.0850m,
                High = 1.0900m,
                Low = 1.0870m, // Low > Close!
                Close = 1.0840m,
                Volume = 100m,
                Provenance = DataProvenance.BrokerHistorical
            };

            // Case D: Zero / Negative Price
            var zeroPrice = new CanonicalCandle
            {
                Symbol = "EURUSD",
                TimestampUtc = 1700002700,
                Open = 0m, // Zero!
                High = 1.0900m,
                Low = 1.0800m,
                Close = 1.0850m,
                Volume = 100m,
                Provenance = DataProvenance.BrokerHistorical
            };

            var invalidBatch = new List<CanonicalCandle>
            {
                highLessThanLow,
                highLessThanOpen,
                lowGreaterThanClose,
                zeroPrice
            };

            var sanitized = CandleQualityValidator.ValidateAndSanitizeSeries(invalidBatch, out var report);

            Assert.Equal(4, report.RejectedInvalidOhlcCount);
            Assert.Empty(sanitized);
            Assert.False(report.IsValidSeries);
        }

        // =========================================================================
        // 4. DUPLICATE AND OUT-OF-ORDER CANDLE DETECTION
        // =========================================================================

        [Fact]
        public void DuplicateAndOutOfOrderCandles_AreDetectedAndSanitized()
        {
            var bar1 = new CanonicalCandle
            {
                Symbol = "XAUUSD",
                TimestampUtc = 1700001000,
                Open = 2000m,
                High = 2005m,
                Low = 1998m,
                Close = 2002m,
                Volume = 100m,
                Provenance = DataProvenance.BrokerHistorical
            };

            // Out-of-order bar (timestamp is earlier than previous)
            var barOutOfOrder = new CanonicalCandle
            {
                Symbol = "XAUUSD",
                TimestampUtc = 1700000500, // Inverted!
                Open = 1995m,
                High = 2001m,
                Low = 1994m,
                Close = 2000m,
                Volume = 100m,
                Provenance = DataProvenance.BrokerHistorical
            };

            // Duplicate timestamp of bar1
            var barDuplicate = new CanonicalCandle
            {
                Symbol = "XAUUSD",
                TimestampUtc = 1700001000, // Duplicate!
                Open = 2000m,
                High = 2005m,
                Low = 1998m,
                Close = 2002m,
                Volume = 100m,
                Provenance = DataProvenance.BrokerHistorical
            };

            var bar3 = new CanonicalCandle
            {
                Symbol = "XAUUSD",
                TimestampUtc = 1700001900,
                Open = 2002m,
                High = 2010m,
                Low = 2001m,
                Close = 2008m,
                Volume = 100m,
                Provenance = DataProvenance.BrokerHistorical
            };

            var series = new List<CanonicalCandle> { bar1, barOutOfOrder, barDuplicate, bar3 };
            var sanitized = CandleQualityValidator.ValidateAndSanitizeSeries(series, out var report);

            Assert.True(report.HasChronologicalInversion);
            Assert.Equal(1, report.OutOfOrderCount);
            Assert.Equal(1, report.DuplicateBarsCount);
            Assert.Equal(3, sanitized.Count);

            // Verify clean chronological sorting
            Assert.Equal(1700000500, sanitized[0].TimestampUtc);
            Assert.Equal(1700001000, sanitized[1].TimestampUtc);
            Assert.Equal(1700001900, sanitized[2].TimestampUtc);
        }

        // =========================================================================
        // 5. UTC TIMESTAMP HANDLING CONSISTENCY
        // =========================================================================

        [Fact]
        public void UtcTimestampHandling_IsStrictlyConsistent()
        {
            long epochSec = 1768464000; // Known UTC Unix epoch
            var candle = new CanonicalCandle
            {
                Symbol = "XAUUSD",
                TimestampUtc = epochSec,
                Open = 2000m,
                High = 2005m,
                Low = 1995m,
                Close = 2001m,
                Volume = 100m,
                Provenance = DataProvenance.BrokerHistorical
            };

            Assert.Equal(DateTimeKind.Utc, candle.IsoTimestampUtc.Kind);
            Assert.Equal(epochSec, new DateTimeOffset(candle.IsoTimestampUtc).ToUnixTimeSeconds());

            // Far future timestamp beyond allowed clock skew (now + 10 days)
            long futureSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 864000;
            var futureCandle = new CanonicalCandle
            {
                Symbol = "XAUUSD",
                TimestampUtc = futureSec,
                Open = 2000m,
                High = 2005m,
                Low = 1995m,
                Close = 2001m,
                Volume = 100m,
                Provenance = DataProvenance.BrokerHistorical
            };

            bool valid = CandleQualityValidator.ValidateCandle(futureCandle, out string reason);
            Assert.False(valid);
            Assert.Contains("future beyond permitted clock skew", reason);
        }

        // =========================================================================
        // 6. DYNAMIC SYMBOL DISCOVERY MISSING SPECIFICATION HANDLING
        // =========================================================================

        [Fact]
        public void DynamicSymbolDiscovery_HandlesUnavailableSymbolSpecifications()
        {
            // Specification with missing/null optional fields (tick value, spread)
            var spec = new ProjectAPI.Models.MarketData.InstrumentSpecification
            {
                Symbol = "AUDNZD",
                RawSymbol = "AUDNZD.raw",
                Digits = 5,
                PointSize = 0.00001m,
                TickSize = 0.00001m,
                TickValue = null, // Unavailable
                Spread = null,    // Unavailable
                ContractSize = 100000m,
                TradeMode = 0,    // Trading disabled by broker
                IsTradeEnabled = false,
                HasVerifiedHistoricalBars = false
            };

            var registry = new InstrumentCapabilityRegistry();
            registry.RegisterOrUpdate(spec);

            var retrieved = registry.GetSpecification("AUDNZD");
            Assert.NotNull(retrieved);
            Assert.Equal("AUDNZD", retrieved.Symbol);
            Assert.Null(retrieved.TickValue);
            Assert.Null(retrieved.Spread);

            // Should reject scanning because trade is disabled
            bool canScan = registry.CanScan("AUDNZD", "M15", out string rejectionReason);
            Assert.False(canScan);
            Assert.Contains("trading is disabled", rejectionReason);
        }

        // =========================================================================
        // 7. EXISTING SINGLE-SYMBOL MT5 STREAMING CONTRACT PRESERVATION
        // =========================================================================

        [Fact]
        public void ExistingSingleSymbolMt5Streaming_PayloadContractPreserved()
        {
            // Verifies the exact property names and types expected by MarketDataController.LiveTickDto
            var tick = new MarketDataController.LiveTickDto
            {
                Symbol = "XAUUSD",
                Time = 1768464000,
                Open = 2000.50m,
                High = 2002.00m,
                Low = 2000.10m,
                Close = 2001.80m,
                Volume = 25m,
                Bid = 2001.70m,
                Ask = 2001.90m
            };

            Assert.Equal("XAUUSD", tick.Symbol);
            Assert.True(tick.Time > 0);
            Assert.True(tick.Ask >= tick.Bid);
            Assert.True(tick.High >= tick.Low);
        }

        // =========================================================================
        // 8. MISSING HISTORICAL DATA HONEST REPORTING
        // =========================================================================

        [Fact]
        public void MissingHistoricalData_IsReportedHonestly()
        {
            var registry = InstrumentCapabilityRegistry.Instance;

            // EURUSD is seeded with HasVerifiedHistoricalBars = false until broker bars are loaded
            bool canScan = registry.CanScan("EURUSD", "M15", out string reason);

            Assert.False(canScan);
            Assert.Contains("Historical market data unavailable", reason);
            Assert.Contains("no verified historical candle bars loaded", reason);

            var report = registry.GetCapabilityReport();
            Assert.True(report.MissingDataCount > 0);
            Assert.Contains(report.UnsupportedOrPendingInstruments, s => s.Symbol == "EURUSD");
        }

        // =========================================================================
        // 9. UNSUPPORTED SYMBOL/TIMEFRAME NOT SCANNED
        // =========================================================================

        [Fact]
        public void UnsupportedSymbolTimeframeCombinations_AreNotScanned()
        {
            var registry = InstrumentCapabilityRegistry.Instance;

            // Unknown / Unregistered symbol
            bool canScanUnknown = registry.CanScan("UNKNOWN_COIN_XYZ", "M15", out string reasonUnknown);
            Assert.False(canScanUnknown);
            Assert.Contains("not registered in the verified broker capability catalog", reasonUnknown);

            // Valid symbol (XAUUSD) but unsupported non-standard timeframe (e.g. M2)
            bool canScanUnsupportedTf = registry.CanScan("XAUUSD", "M2", out string reasonTf);
            Assert.False(canScanUnsupportedTf);
            Assert.Contains("Timeframe 'M2' is not supported", reasonTf);
        }

        // =========================================================================
        // 10. EXECUTION GUARD INVARIANT MAINTAINED
        // =========================================================================

        [Fact]
        public void ExecutionGuard_ContinuesToPreventAllLiveTradingOperations()
        {
            Assert.True(ExecutionGuard.IsExecutionProhibited);
            Assert.Throws<NotSupportedException>(() => ExecutionGuard.ThrowIfExecutionAttempted("MarketDataDiscovery"));
        }
    }
}
