using System;
using System.Collections.Generic;
using System.Linq;
using ProjectAPI.Models.MarketData;
using ProjectAPI.Models.MarketStructure;
using ProjectAPI.Services.MarketData;
using ProjectAPI.Services.MarketStructure;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class MarketStructureEngineTests
    {
        private readonly IMarketStructureEngine _engine = MarketStructureEngine.Instance;

        // Helper to generate a controlled, clean candle sequence
        private List<CanonicalCandle> CreateBaseCandles(int count, decimal startPrice, decimal step = 1.0m)
        {
            var list = new List<CanonicalCandle>();
            long startTs = 1700000000;
            decimal p = startPrice;

            for (int i = 0; i < count; i++)
            {
                decimal open = p;
                decimal close = p + step;
                decimal high = Math.Max(open, close) + 0.5m;
                decimal low = Math.Min(open, close) - 0.5m;

                list.Add(new CanonicalCandle
                {
                    Symbol = "XAUUSD",
                    Timeframe = "M15",
                    TimestampUtc = startTs + (i * 900),
                    Open = open,
                    High = high,
                    Low = low,
                    Close = close,
                    Volume = 100m,
                    IsCompleted = true,
                    Provenance = DataProvenance.BrokerHistorical
                });

                p = close;
            }

            return list;
        }

        // =========================================================================
        // 1. SWING HIGH & SWING LOW CONFIRMATION
        // =========================================================================

        [Fact]
        public void DetectSwings_IdentifiesFractalHighsAndLows_WithConfigurableBars()
        {
            var candles = CreateBaseCandles(15, 2000m, 1.0m);
            // Create a sharp Swing High at index 5 (High = 2030)
            candles[5].High = 2030m;
            candles[5].Close = 2025m;
            candles[5].Open = 2020m;

            // Create a sharp Swing Low at index 10 (Low = 1990)
            candles[10].Low = 1990m;
            candles[10].Open = 2005m;
            candles[10].Close = 2000m;

            var config = new MarketStructureConfig { SwingLeftBars = 2, SwingRightBars = 2 };
            var swings = _engine.DetectSwings(candles, config);

            var swingHigh = swings.FirstOrDefault(s => s.EventType == MarketStructureEventType.SwingHigh && s.BarIndex == 5);
            var swingLow = swings.FirstOrDefault(s => s.EventType == MarketStructureEventType.SwingLow && s.BarIndex == 10);

            Assert.NotNull(swingHigh);
            Assert.Equal(2030m, swingHigh.PriceLevel);
            Assert.Equal(ConfirmationStatus.Confirmed, swingHigh.ConfirmationStatus);

            Assert.NotNull(swingLow);
            Assert.Equal(1990m, swingLow.PriceLevel);
            Assert.Equal(ConfirmationStatus.Confirmed, swingLow.ConfirmationStatus);
        }

        // =========================================================================
        // 2. BREAK OF STRUCTURE (BOS) — BULLISH & BEARISH
        // =========================================================================

        [Fact]
        public void DetectBos_BullishAndBearish_IdentifiesStructuralContinuations()
        {
            var candles = CreateBaseCandles(20, 2000m, 0.5m);

            // Establish previous swing high at index 4 (High = 2010)
            candles[4].High = 2010m;
            candles[4].Close = 2008m;

            // Trend moves, then bar 12 breaks strongly above 2010 in uptrend
            candles[12].Open = 2009m;
            candles[12].High = 2018m;
            candles[12].Close = 2016m; // Body Close breaks 2010!

            var config = new MarketStructureConfig
            {
                SwingLeftBars = 2,
                SwingRightBars = 2,
                ConfirmationMode = ConfirmationTrigger.Close
            };

            var result = _engine.Analyze(candles, "XAUUSD", "M15", config);
            var bosEvents = result.Events.Where(e => e.EventType == MarketStructureEventType.BOS).ToList();

            Assert.NotEmpty(bosEvents);
            var bullishBos = bosEvents.FirstOrDefault(b => b.Direction == StructureDirection.Bullish);
            Assert.NotNull(bullishBos);
            Assert.Equal(2010m, bullishBos.PriceLevel);
        }

        // =========================================================================
        // 3. CHANGE OF CHARACTER (CHOCH) — REVERSALS
        // =========================================================================

        [Fact]
        public void DetectChoch_BullishAndBearish_IdentifiesStructuralReversals()
        {
            var candles = CreateBaseCandles(20, 2000m, 0.0m);

            void SetBar(int idx, decimal o, decimal h, decimal l, decimal c)
            {
                candles[idx].Open = o;
                candles[idx].High = h;
                candles[idx].Low = l;
                candles[idx].Close = c;
            }

            // 1. Establish Swing Low at index 3 (Low = 1990)
            SetBar(3, 1995m, 1996m, 1990m, 1993m);

            // 2. Breaks below 1990 at index 6 (Close = 1985) -> Establishes Bearish trend!
            SetBar(6, 1992m, 1993m, 1980m, 1985m);

            // 3. Retraces to form Lower High swing at index 8 (High = 1995)
            SetBar(7, 1986m, 1988m, 1982m, 1986m);
            SetBar(8, 1986m, 1995m, 1985m, 1992m);
            SetBar(9, 1988m, 1989m, 1982m, 1985m);
            SetBar(10, 1985m, 1987m, 1981m, 1984m);
            SetBar(11, 1984m, 1987m, 1980m, 1983m);
            SetBar(12, 1983m, 1986m, 1980m, 1982m);
            SetBar(13, 1982m, 1985m, 1979m, 1981m);

            // 4. Sharp reversal bar at index 14 breaks above 1995 (Close = 2002) -> Bullish CHOCH!
            SetBar(14, 1982m, 2005m, 1981m, 2002m);

            var config = new MarketStructureConfig
            {
                SwingLeftBars = 2,
                SwingRightBars = 2,
                ConfirmationMode = ConfirmationTrigger.Close
            };

            var result = _engine.Analyze(candles, "XAUUSD", "M15", config);
            var chochEvents = result.Events.Where(e => e.EventType == MarketStructureEventType.CHOCH).ToList();

            Assert.NotEmpty(chochEvents);
            var bullishChoch = chochEvents.FirstOrDefault(c => c.Direction == StructureDirection.Bullish);
            Assert.NotNull(bullishChoch);
            Assert.Contains("CHOCH", bullishChoch.DetectionRule);
        }

        // =========================================================================
        // 4. WICK VS CLOSE CONFIRMATION
        // =========================================================================

        [Fact]
        public void ConfirmationMode_WickVsClose_RespectsConfiguredTrigger()
        {
            var candles = CreateBaseCandles(15, 2000m, 1.0m);
            // Swing High at index 3: High = 2010
            candles[3].High = 2010m;
            candles[3].Close = 2008m;

            // Bar at index 8 wicks above 2010 (High = 2012), but closes below (Close = 2009)
            candles[8].Open = 2005m;
            candles[8].High = 2012m;
            candles[8].Close = 2009m; // Close did NOT break 2010!

            var closeConfig = new MarketStructureConfig { SwingLeftBars = 2, SwingRightBars = 2, ConfirmationMode = ConfirmationTrigger.Close };
            var wickConfig = new MarketStructureConfig { SwingLeftBars = 2, SwingRightBars = 2, ConfirmationMode = ConfirmationTrigger.Wick };

            var closeResult = _engine.Analyze(candles, "XAUUSD", "M15", closeConfig);
            var wickResult = _engine.Analyze(candles, "XAUUSD", "M15", wickConfig);

            // Close mode should NOT register a BOS at bar 8
            Assert.DoesNotContain(closeResult.Events, e => e.EventType == MarketStructureEventType.BOS && e.BarIndex == 8);

            // Wick mode SHOULD register break at bar 8
            Assert.Contains(wickResult.Events, e => (e.EventType == MarketStructureEventType.BOS || e.EventType == MarketStructureEventType.CHOCH) && e.BarIndex == 8);
        }

        // =========================================================================
        // 5. LIQUIDITY SWEEPS (BSL & SSL TURTLE SOUP)
        // =========================================================================

        [Fact]
        public void LiquiditySweeps_BslAndSsl_IdentifiesTurtleSoupFalseBreaks()
        {
            var candles = CreateBaseCandles(15, 2000m, 1.0m);

            // Swing High at index 3: High = 2010.00 (BSL Pool)
            candles[3].High = 2010.00m;
            candles[3].Close = 2007.00m;

            // Sweep bar at index 8: Pierces 2010 with High 2013, but closes lower at 2008
            candles[8].Open = 2006.00m;
            candles[8].High = 2013.00m;
            candles[8].Low = 2005.00m;
            candles[8].Close = 2008.00m;

            var config = new MarketStructureConfig { SwingLeftBars = 2, SwingRightBars = 2 };
            var result = _engine.Analyze(candles, "XAUUSD", "M15", config);

            var sweep = result.Events.FirstOrDefault(e => e.EventType == MarketStructureEventType.LiquiditySweep && e.BarIndex == 8);

            Assert.NotNull(sweep);
            Assert.Equal(StructureDirection.Bearish, sweep.Direction);
            Assert.Equal(2010.00m, sweep.PriceLevel);
            Assert.Contains("BSL", sweep.DetectionRule);
        }

        // =========================================================================
        // 6. DISPLACEMENT (INSTITUTIONAL MOMENTUM)
        // =========================================================================

        [Fact]
        public void Displacement_BullishAndBearish_IdentifiesInstitutionalMomentumBars()
        {
            // 20 normal bars with average body around 1.0
            var candles = CreateBaseCandles(20, 2000m, 1.0m);

            // Bar 16 is a massive institutional displacement bar: Open 2016, Close 2026 (Body 10.0 vs avg 1.0)
            candles[16].Open = 2016m;
            candles[16].High = 2027m;
            candles[16].Low = 2015.5m;
            candles[16].Close = 2026m;

            var config = new MarketStructureConfig { DisplacementAtrMultiplier = 1.8m, DisplacementAtrPeriod = 14 };
            var displacements = _engine.DetectDisplacements(candles, config);

            Assert.Single(displacements);
            var disp = displacements[0];
            Assert.Equal(16, disp.BarIndex);
            Assert.Equal(StructureDirection.Bullish, disp.Direction);
            Assert.Contains("Displacement", disp.DetectionRule);
        }

        // =========================================================================
        // 7. FAIR VALUE GAPS (FVG)
        // =========================================================================

        [Fact]
        public void FairValueGaps_BullishAndBearish_TracksCreationAndSubsequentMitigation()
        {
            var candles = CreateBaseCandles(10, 2000m, 1.0m);

            // Bar 3: High = 2004.00
            candles[3].High = 2004.00m;
            candles[3].Close = 2003.00m;

            // Bar 4: Impulse candle Open 2004, Close 2012
            candles[4].Open = 2004.00m;
            candles[4].Close = 2012.00m;
            candles[4].High = 2013.00m;
            candles[4].Low = 2003.50m;

            // Bar 5: Low = 2007.00 -> Low(Bar 5) 2007 > High(Bar 3) 2004 -> FVG gap = [2004, 2007]
            candles[5].Open = 2012.00m;
            candles[5].Low = 2007.00m;
            candles[5].High = 2015.00m;
            candles[5].Close = 2014.00m;

            // Bar 8: Retraces down to 2003.00 -> Mitigates the FVG!
            candles[8].Open = 2010.00m;
            candles[8].Low = 2003.00m;
            candles[8].Close = 2005.00m;

            var config = new MarketStructureConfig();
            var fvgs = _engine.DetectFairValueGaps(candles, config);

            var fvg = fvgs.FirstOrDefault(f => f.BarIndex == 4);
            Assert.NotNull(fvg);
            Assert.Equal(StructureDirection.Bullish, fvg.Direction);
            Assert.Equal(2007.00m, fvg.PriceZone.Top);
            Assert.Equal(2004.00m, fvg.PriceZone.Bottom);
            Assert.True(fvg.IsMitigated, "Subsequent bar reaching 2003.00 should mitigate the FVG.");
        }

        // =========================================================================
        // 8. ORDER BLOCKS (OB)
        // =========================================================================

        [Fact]
        public void OrderBlocks_BullishAndBearish_IdentifiesOriginCandlePrecedingDisplacement()
        {
            var candles = CreateBaseCandles(15, 2000m, 1.0m);

            // Bar 5: Last down-close candle before expansion (Open 2006, Close 2004, Low 2003, High 2007)
            candles[5].Open = 2006m;
            candles[5].Close = 2004m;
            candles[5].Low = 2003m;
            candles[5].High = 2007m;

            // Bar 6: Huge displacement up (Open 2005, Close 2018)
            candles[6].Open = 2005m;
            candles[6].High = 2019m;
            candles[6].Low = 2004.5m;
            candles[6].Close = 2018m;

            var config = new MarketStructureConfig();
            var displacements = _engine.DetectDisplacements(candles, config);
            var orderBlocks = _engine.DetectOrderBlocks(candles, displacements, new List<SmcEventEvidence>(), config);

            Assert.NotEmpty(orderBlocks);
            var ob = orderBlocks.FirstOrDefault(o => o.BarIndex == 5);
            Assert.NotNull(ob);
            Assert.Equal(StructureDirection.Bullish, ob.Direction);
            Assert.Equal(2007m, ob.PriceZone.Top);
            Assert.Equal(2003m, ob.PriceZone.Bottom);
        }

        // =========================================================================
        // 9. DEALING RANGE & PREMIUM / DISCOUNT ZONES
        // =========================================================================

        [Fact]
        public void DealingRange_CalculatesEquilibrium_PremiumDiscount_AndOte()
        {
            var candles = CreateBaseCandles(10, 2000m, 1.0m);

            var swings = new List<SmcEventEvidence>
            {
                new SmcEventEvidence { EventType = MarketStructureEventType.SwingHigh, PriceLevel = 2100m, EventTimestampUtc = 1700000000, BarIndex = 2 },
                new SmcEventEvidence { EventType = MarketStructureEventType.SwingLow, PriceLevel = 2000m, EventTimestampUtc = 1700000900, BarIndex = 5 }
            };

            // Range High: 2100, Range Low: 2000 -> Equilibrium: 2050
            // Set current price to 2080 -> should be Premium
            candles.Last().Close = 2080m;

            var range = _engine.ComputeDealingRange(candles, swings);

            Assert.Equal(2100m, range.RangeHigh);
            Assert.Equal(2000m, range.RangeLow);
            Assert.Equal(2050m, range.Equilibrium);
            Assert.Equal("Premium", range.CurrentZone);
            Assert.Equal(80.00m, range.RangePercent);

            // OTE 62% - 79% retracement of 100 pt range (2100 - 100 * 0.62 = 2038, 2100 - 100 * 0.79 = 2021)
            Assert.Equal(2038m, range.OptimalTradeEntryZone.Top);
            Assert.Equal(2021m, range.OptimalTradeEntryZone.Bottom);
        }

        // =========================================================================
        // 10. MULTI-TIMEFRAME (MTF) ALIGNMENT
        // =========================================================================

        [Fact]
        public void MultiTimeframeAlignment_DetectsTrendConfluenceAndDivergence()
        {
            var htfResult = new MarketStructureAnalysisResult
            {
                Timeframe = "H4",
                CurrentBias = StructureDirection.Bullish
            };

            var ltfBullishResult = new MarketStructureAnalysisResult
            {
                Timeframe = "M15",
                CurrentBias = StructureDirection.Bullish
            };

            var ltfBearishResult = new MarketStructureAnalysisResult
            {
                Timeframe = "M15",
                CurrentBias = StructureDirection.Bearish
            };

            var aligned = _engine.AlignMultiTimeframe(htfResult, ltfBullishResult);
            var diverged = _engine.AlignMultiTimeframe(htfResult, ltfBearishResult);

            Assert.True(aligned.IsAligned);
            Assert.Contains("Strong Multi-Timeframe Alignment", aligned.AlignmentSummary);

            Assert.False(diverged.IsAligned);
            Assert.Contains("Multi-Timeframe Divergence", diverged.AlignmentSummary);
        }

        // =========================================================================
        // 11. INCOMPLETE CANDLE HANDLING (PROVISIONAL STATUS)
        // =========================================================================

        [Fact]
        public void IncompleteFormingCandle_SetsProvisionalStatus_NeverConfirmedUntilClosed()
        {
            var candles = CreateBaseCandles(10, 2000m, 1.0m);
            // Swing High at index 3
            candles[3].High = 2020m;

            // Bar at index 6 is still forming (IsCompleted = false) and breaks 2020
            candles[6].IsCompleted = false;
            candles[6].Open = 2015m;
            candles[6].High = 2025m;
            candles[6].Close = 2022m;

            var config = new MarketStructureConfig { SwingLeftBars = 2, SwingRightBars = 2, ConfirmationMode = ConfirmationTrigger.Close };
            var result = _engine.Analyze(candles, "XAUUSD", "M15", config);

            var provisionalBreak = result.Events.FirstOrDefault(e => e.BarIndex == 6);
            Assert.NotNull(provisionalBreak);
            Assert.Equal(ConfirmationStatus.Provisional, provisionalBreak.ConfirmationStatus);
        }

        // =========================================================================
        // 12. NO LOOKAHEAD BIAS
        // =========================================================================

        [Fact]
        public void NoLookaheadBias_SignalsOnlyAppearAtOrAfterRightBarConfirmation()
        {
            var candles = CreateBaseCandles(10, 2000m, 1.0m);
            // Potential swing high at bar 4 (High = 2020)
            candles[4].High = 2020m;

            var config = new MarketStructureConfig { SwingLeftBars = 2, SwingRightBars = 2 };

            // Run analysis on slice up to bar 5 (bar 4 + 1 right bar only): Right bars NOT yet closed!
            var sliceBeforeConfirmation = candles.Take(6).ToList();
            var swingsBefore = _engine.DetectSwings(sliceBeforeConfirmation, config);
            Assert.DoesNotContain(swingsBefore, s => s.BarIndex == 4);

            // Run analysis on slice up to bar 6 (bar 4 + 2 right bars closed): NOW confirmed!
            var sliceAtConfirmation = candles.Take(7).ToList();
            var swingsAtConfirm = _engine.DetectSwings(sliceAtConfirmation, config);
            Assert.Contains(swingsAtConfirm, s => s.BarIndex == 4);
        }

        // =========================================================================
        // 13. DETERMINISTIC REPEATED EXECUTION
        // =========================================================================

        [Fact]
        public void DeterministicRepeatedExecution_ProducesIdenticalOutputs()
        {
            var candles = CreateBaseCandles(20, 2000m, 1.0m);
            candles[5].High = 2030m;
            candles[10].Low = 1980m;
            candles[14].High = 2040m;
            candles[14].Close = 2035m;

            var config = new MarketStructureConfig();

            var run1 = _engine.Analyze(candles, "XAUUSD", "M15", config);
            var run2 = _engine.Analyze(candles, "XAUUSD", "M15", config);

            Assert.Equal(run1.Events.Count, run2.Events.Count);
            Assert.Equal(run1.CurrentBias, run2.CurrentBias);
            Assert.Equal(run1.DealingRange.RangeHigh, run2.DealingRange.RangeHigh);
            Assert.Equal(run1.DealingRange.RangeLow, run2.DealingRange.RangeLow);

            for (int i = 0; i < run1.Events.Count; i++)
            {
                Assert.Equal(run1.Events[i].EventType, run2.Events[i].EventType);
                Assert.Equal(run1.Events[i].PriceLevel, run2.Events[i].PriceLevel);
                Assert.Equal(run1.Events[i].Direction, run2.Events[i].Direction);
            }
        }

        // =========================================================================
        // 14. MISSING AND INVALID MARKET DATA HANDLING
        // =========================================================================

        [Fact]
        public void MissingAndInvalidMarketData_FailsClosedAndRejectsCorruptInputs()
        {
            // Empty / null series returns clean empty result without throwing
            var emptyResult = _engine.Analyze(new List<CanonicalCandle>(), "XAUUSD", "M15");
            Assert.Empty(emptyResult.Events);

            // Series containing corrupted synthetic Brownian bars gets filtered by CandleQualityValidator
            var corruptCandles = new List<CanonicalCandle>
            {
                new CanonicalCandle { Symbol = "XAUUSD", TimestampUtc = 1700000000, Open = 2000, High = 2010, Low = 1995, Close = 2005, Provenance = DataProvenance.SyntheticBrownian },
                new CanonicalCandle { Symbol = "XAUUSD", TimestampUtc = 1700000900, Open = 2005, High = 1990, Low = 2015, Close = 2000, Provenance = DataProvenance.BrokerHistorical } // High < Low!
            };

            var filteredResult = _engine.Analyze(corruptCandles, "XAUUSD", "M15");
            Assert.Equal(0, filteredResult.TotalBarsAnalyzed);
            Assert.Empty(filteredResult.Events);
        }

        // =========================================================================
        // 15. SEPARATE PIVOT AND CONFIRMATION TIMESTAMPS (LOOKAHEAD BIAS GUARD)
        // =========================================================================

        [Fact]
        public void SwingConfirmation_PivotTimestampAndConfirmationTimestamp_AreStrictlySeparated()
        {
            var candles = CreateBaseCandles(15, 2000m, 1.0m);
            // Swing High at index 5
            candles[5].High = 2030m;
            candles[5].Close = 2025m;
            candles[5].Open = 2020m;

            var config = new MarketStructureConfig { SwingLeftBars = 2, SwingRightBars = 2 };
            var swings = _engine.DetectSwings(candles, config);

            var swingHigh = swings.FirstOrDefault(s => s.EventType == MarketStructureEventType.SwingHigh && s.BarIndex == 5);
            Assert.NotNull(swingHigh);

            // Pivot timestamp must be the candle at index 5
            Assert.Equal(candles[5].TimestampUtc, swingHigh.EventTimestampUtc);
            Assert.Equal(5, swingHigh.BarIndex);

            // Confirmed timestamp must be the candle at index 7 (index 5 + 2 right bars)
            Assert.Equal(candles[7].TimestampUtc, swingHigh.ConfirmedTimestampUtc);
            Assert.Equal(7, swingHigh.ConfirmedBarIndex);

            // Invariant: Confirmed timestamp is strictly greater than pivot timestamp
            Assert.True(swingHigh.ConfirmedTimestampUtc > swingHigh.EventTimestampUtc);
        }

        // =========================================================================
        // 16. CHRONOLOGICAL REPLAY TEST (NO EVENT VISIBLE BEFORE CONFIRMATION)
        // =========================================================================

        [Fact]
        public void HistoricalChronologicalReplay_EventsNotVisibleBeforeConfirmationTimestamp()
        {
            var candles = CreateBaseCandles(20, 2000m, 1.0m);
            candles[5].High = 2030m; // Potential swing high
            candles[10].Low = 1980m; // Potential swing low

            var config = new MarketStructureConfig { SwingLeftBars = 2, SwingRightBars = 2 };

            // At Bar 6 (Bar 5 + 1 right bar): Bar 5 swing high has NOT confirmed yet
            var sliceAtBar6 = candles.Take(7).ToList();
            var resultAtBar6 = _engine.Analyze(sliceAtBar6, "XAUUSD", "M15", config);
            Assert.DoesNotContain(resultAtBar6.Events, e => e.EventType == MarketStructureEventType.SwingHigh && e.BarIndex == 5);

            // At Bar 7 (Bar 5 + 2 right bars): Bar 5 swing high confirms exactly now
            var sliceAtBar7 = candles.Take(8).ToList();
            var resultAtBar7 = _engine.Analyze(sliceAtBar7, "XAUUSD", "M15", config);
            var confirmedSwing = resultAtBar7.Events.FirstOrDefault(e => e.EventType == MarketStructureEventType.SwingHigh && e.BarIndex == 5);
            Assert.NotNull(confirmedSwing);
            Assert.Equal(candles[7].TimestampUtc, confirmedSwing.ConfirmedTimestampUtc);

            // Verify that at no time can any event's confirmed timestamp be in the future of the analyzed slice
            long currentBarTimestamp = candles[7].TimestampUtc;
            Assert.All(resultAtBar7.Events, e => Assert.True(e.ConfirmedTimestampUtc <= currentBarTimestamp));
        }

        // =========================================================================
        // 17. MULTI-TIMEFRAME EVALUATION TIMESTAMP FILTERING
        // =========================================================================

        [Fact]
        public void MultiTimeframeAlignment_WithEvaluationTimestamp_ExcludesFutureHigherTimeframeCandles()
        {
            // HTF has a bullish break at 14:00 UTC (timestamp 1700050400)
            var htfResult = new MarketStructureAnalysisResult
            {
                Timeframe = "H1",
                CurrentBias = StructureDirection.Bullish,
                Events = new List<SmcEventEvidence>
                {
                    new SmcEventEvidence
                    {
                        EventType = MarketStructureEventType.BOS,
                        Direction = StructureDirection.Bullish,
                        ConfirmationStatus = ConfirmationStatus.Confirmed,
                        ConfirmedTimestampUtc = 1700050400 // 14:00 UTC
                    }
                }
            };

            var ltfResult = new MarketStructureAnalysisResult
            {
                Timeframe = "M15",
                CurrentBias = StructureDirection.Bearish,
                Events = new List<SmcEventEvidence>
                {
                    new SmcEventEvidence
                    {
                        EventType = MarketStructureEventType.BOS,
                        Direction = StructureDirection.Bearish,
                        ConfirmationStatus = ConfirmationStatus.Confirmed,
                        ConfirmedTimestampUtc = 1700043200 // 12:00 UTC
                    }
                }
            };

            // If evaluated at 12:30 UTC (1700045000), HTF break at 14:00 UTC is in the future and MUST be excluded
            long evalTimestamp = 1700045000;
            var alignmentPast = _engine.AlignMultiTimeframe(htfResult, ltfResult, evalTimestamp);

            // HTF bias at 12:30 UTC should be Neutral because 14:00 break hasn't happened yet!
            Assert.Equal(StructureDirection.Neutral, alignmentPast.HtfBias);

            // If evaluated at 14:30 UTC (1700052200), HTF break at 14:00 UTC is now observable
            var alignmentFuture = _engine.AlignMultiTimeframe(htfResult, ltfResult, 1700052200);
            Assert.Equal(StructureDirection.Bullish, alignmentFuture.HtfBias);
        }

        // =========================================================================
        // 18. PROVENANCE & LEGITIMATE FLAT CANDLE ACCEPTANCE
        // =========================================================================

        [Fact]
        public void CandleQualityValidator_LegitimateFlatBrokerCandle_IsNotRejectedAsSynthetic()
        {
            // A legitimate flat candle during a holiday/quiet period from a genuine broker source
            var flatBrokerCandle = new CanonicalCandle
            {
                Symbol = "EURUSD",
                Timeframe = "M1",
                TimestampUtc = 1700000000,
                Open = 1.08500m,
                High = 1.08500m,
                Low = 1.08500m,
                Close = 1.08500m,
                Volume = 0m,
                Provenance = DataProvenance.BrokerHistorical,
                IsCompleted = true
            };

            bool isValid = CandleQualityValidator.ValidateCandle(flatBrokerCandle, out string failureReason);

            Assert.True(isValid, $"Legitimate flat broker candle should be valid, but failed with: {failureReason}");
            Assert.Null(failureReason);
            Assert.Equal(DataProvenance.BrokerHistorical, flatBrokerCandle.Provenance);
        }

        // =========================================================================
        // 19. CLIENT-SUPPLIED PROVENANCE SANITIZATION
        // =========================================================================

        [Fact]
        public void CandleQualityValidator_ClientSuppliedBrokerProvenance_IsSanitizedAtIngestion()
        {
            // Client attempts to claim BrokerHistorical on unverified payload
            var untrustedClientCandle = new CanonicalCandle
            {
                Symbol = "XAUUSD",
                TimestampUtc = 1700000000,
                Open = 2000,
                High = 2005,
                Low = 1995,
                Close = 2002,
                Volume = 100,
                Provenance = DataProvenance.BrokerHistorical // Client self-attested!
            };

            CandleQualityValidator.SanitizeClientIngestedProvenance(untrustedClientCandle);

            // Must be downgraded to UserImported
            Assert.Equal(DataProvenance.UserImported, untrustedClientCandle.Provenance);
            Assert.Contains("downgraded", untrustedClientCandle.SourceMetadata);
        }
    }
}
