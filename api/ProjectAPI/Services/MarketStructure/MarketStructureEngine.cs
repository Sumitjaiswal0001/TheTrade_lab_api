using System;
using System.Collections.Generic;
using System.Linq;
using ProjectAPI.Models.MarketData;
using ProjectAPI.Models.MarketStructure;
using ProjectAPI.Services.MarketData;

namespace ProjectAPI.Services.MarketStructure
{
    public class MarketStructureEngine : IMarketStructureEngine
    {
        private static readonly Lazy<MarketStructureEngine> _instance =
            new Lazy<MarketStructureEngine>(() => new MarketStructureEngine());

        public static MarketStructureEngine Instance => _instance.Value;

        /// <summary>
        /// Main deterministic analytical orchestrator.
        /// Reuses CanonicalCandle and CandleQualityValidator.
        /// Ensures zero-lookahead bias, verified provenance, and pure deterministic execution.
        /// </summary>
        public MarketStructureAnalysisResult Analyze(
            IEnumerable<CanonicalCandle> candles, 
            string symbol, 
            string timeframe, 
            MarketStructureConfig config = null)
        {
            config = config ?? new MarketStructureConfig();
            symbol = (symbol ?? "XAUUSD").Trim().ToUpperInvariant();
            timeframe = (timeframe ?? "M15").Trim().ToUpperInvariant();

            var result = new MarketStructureAnalysisResult
            {
                Symbol = symbol,
                Timeframe = timeframe
            };

            if (candles == null) return result;

            // 1. Data Quality & Provenance Gatekeeper
            var validCandles = CandleQualityValidator.ValidateAndSanitizeSeries(candles, out var qualityReport);
            result.TotalBarsAnalyzed = validCandles.Count;

            if (validCandles.Count < (config.SwingLeftBars + config.SwingRightBars + 1))
            {
                return result; // Insufficient bar count for structural confirmation
            }

            // 2. Detect Swing Highs and Swing Lows (Deterministic, Zero-Lookahead)
            var swings = DetectSwings(validCandles, config);
            result.Events.AddRange(swings);

            // 3. Compute Active Dealing Range & Premium/Discount State
            var dealingRange = ComputeDealingRange(validCandles, swings);
            result.DealingRange = dealingRange;

            // 4. Detect Breaks of Structure (BOS) & Changes of Character (CHOCH)
            var breaks = DetectBosAndChoch(validCandles, swings, config);
            result.Events.AddRange(breaks);

            // Establish current bias based on most recent confirmed structural break
            var lastBreak = breaks
                .Where(b => b.ConfirmationStatus == ConfirmationStatus.Confirmed)
                .OrderByDescending(b => b.EventTimestampUtc)
                .FirstOrDefault();

            if (lastBreak != null)
            {
                result.CurrentBias = lastBreak.Direction;
            }

            // 5. Detect Displacements
            var displacements = DetectDisplacements(validCandles, config);
            result.Events.AddRange(displacements);

            // 6. Detect Fair Value Gaps (FVGs)
            var fvgs = DetectFairValueGaps(validCandles, config);
            result.Events.AddRange(fvgs);
            result.ActiveFairValueGaps = fvgs.Where(f => !f.IsMitigated).ToList();

            // 7. Detect Order Blocks (OBs)
            var orderBlocks = DetectOrderBlocks(validCandles, displacements, breaks, config);
            result.Events.AddRange(orderBlocks);
            result.ActiveOrderBlocks = orderBlocks.Where(ob => !ob.IsMitigated).ToList();

            // 8. Detect Liquidity Pools & Sweeps
            var liquidityEvents = DetectLiquidityPoolsAndSweeps(validCandles, swings, config);
            result.Events.AddRange(liquidityEvents);
            result.LiquidityPools = liquidityEvents
                .Where(e => e.EventType == MarketStructureEventType.BuySideLiquidity || e.EventType == MarketStructureEventType.SellSideLiquidity)
                .Where(e => !e.IsMitigated)
                .ToList();

            // Sort all events chronologically: primarily by confirmed availability timestamp, then by event timestamp
            result.Events = result.Events.OrderBy(e => e.ConfirmedTimestampUtc).ThenBy(e => e.EventTimestampUtc).ThenBy(e => e.BarIndex).ToList();

            return result;
        }

        // =========================================================================
        // DETECTOR 1: SWING HIGHS & SWING LOWS
        // =========================================================================
        public List<SmcEventEvidence> DetectSwings(List<CanonicalCandle> candles, MarketStructureConfig config)
        {
            var swings = new List<SmcEventEvidence>();
            int left = config.SwingLeftBars;
            int right = config.SwingRightBars;

            for (int i = left; i < candles.Count - right; i++)
            {
                var current = candles[i];
                bool isSwingHigh = true;
                bool isSwingLow = true;

                // Check left bars
                for (int k = 1; k <= left; k++)
                {
                    if (candles[i - k].High >= current.High) isSwingHigh = false;
                    if (candles[i - k].Low <= current.Low) isSwingLow = false;
                }

                // Check right bars
                for (int k = 1; k <= right; k++)
                {
                    if (candles[i + k].High > current.High) isSwingHigh = false;
                    if (candles[i + k].Low < current.Low) isSwingLow = false;
                }

                // Bar index where confirmation is finalized
                int confirmIndex = i + right;
                var confirmCandle = candles[confirmIndex];
                
                // Pattern confirmation status: if any candle in the swing formation window is incomplete, mark Provisional
                bool anyIncomplete = false;
                for (int k = i - left; k <= i + right; k++)
                {
                    if (!candles[k].IsCompleted) { anyIncomplete = true; break; }
                }
                var status = anyIncomplete ? ConfirmationStatus.Provisional : ConfirmationStatus.Confirmed;

                if (isSwingHigh)
                {
                    var supportTimestamps = new List<long>();
                    for (int k = i - left; k <= i + right; k++) supportTimestamps.Add(candles[k].TimestampUtc);

                    swings.Add(new SmcEventEvidence
                    {
                        Symbol = current.Symbol,
                        Timeframe = current.Timeframe,
                        EventType = MarketStructureEventType.SwingHigh,
                        Direction = StructureDirection.Bearish, // Highs represent upper supply/resistance
                        ConfirmationStatus = status,
                        EventTimestampUtc = current.TimestampUtc,
                        ConfirmedTimestampUtc = confirmCandle.TimestampUtc,
                        BarIndex = i,
                        ConfirmedBarIndex = confirmIndex,
                        PriceLevel = current.High,
                        PriceZone = new PriceZone(current.High, current.High),
                        DetectionRule = $"N-Bar Fractal Swing High ({left}L, {right}R)",
                        SupportingEvidence = $"Algorithmic local high ({current.High}) confirmed at bar {confirmIndex} ({confirmCandle.TimestampUtc}) by {right} subsequent non-exceeding candles. Retail nomenclature: Swing High.",
                        SupportingCandleTimestamps = supportTimestamps
                    });
                }

                if (isSwingLow)
                {
                    var supportTimestamps = new List<long>();
                    for (int k = i - left; k <= i + right; k++) supportTimestamps.Add(candles[k].TimestampUtc);

                    swings.Add(new SmcEventEvidence
                    {
                        Symbol = current.Symbol,
                        Timeframe = current.Timeframe,
                        EventType = MarketStructureEventType.SwingLow,
                        Direction = StructureDirection.Bullish, // Lows represent lower demand/support
                        ConfirmationStatus = status,
                        EventTimestampUtc = current.TimestampUtc,
                        ConfirmedTimestampUtc = confirmCandle.TimestampUtc,
                        BarIndex = i,
                        ConfirmedBarIndex = confirmIndex,
                        PriceLevel = current.Low,
                        PriceZone = new PriceZone(current.Low, current.Low),
                        DetectionRule = $"N-Bar Fractal Swing Low ({left}L, {right}R)",
                        SupportingEvidence = $"Algorithmic local low ({current.Low}) confirmed at bar {confirmIndex} ({confirmCandle.TimestampUtc}) by {right} subsequent non-subordinate candles. Retail nomenclature: Swing Low.",
                        SupportingCandleTimestamps = supportTimestamps
                    });
                }
            }

            return swings;
        }

        // =========================================================================
        // DETECTOR 2 & 3: BREAK OF STRUCTURE (BOS) & CHANGE OF CHARACTER (CHOCH)
        // =========================================================================
        public List<SmcEventEvidence> DetectBosAndChoch(
            List<CanonicalCandle> candles, 
            List<SmcEventEvidence> swings, 
            MarketStructureConfig config)
        {
            var breaks = new List<SmcEventEvidence>();
            if (swings.Count == 0 || candles.Count == 0) return breaks;

            // Track active swings chronologically
            StructureDirection currentTrend = StructureDirection.Neutral;
            SmcEventEvidence lastSwingHigh = null;
            SmcEventEvidence lastSwingLow = null;

            int right = config.SwingRightBars;

            for (int i = 0; i < candles.Count; i++)
            {
                var bar = candles[i];

                // Check if any swing was confirmed AT this bar index (strictly non-future)
                var newlyConfirmedSwings = swings.Where(s => s.ConfirmedBarIndex == i).ToList();
                foreach (var s in newlyConfirmedSwings)
                {
                    if (s.EventType == MarketStructureEventType.SwingHigh)
                    {
                        if (lastSwingHigh != null && currentTrend == StructureDirection.Neutral)
                        {
                            currentTrend = s.PriceLevel > lastSwingHigh.PriceLevel ? StructureDirection.Bullish : StructureDirection.Bearish;
                        }
                        lastSwingHigh = s;
                    }
                    else if (s.EventType == MarketStructureEventType.SwingLow)
                    {
                        if (lastSwingLow != null && currentTrend == StructureDirection.Neutral)
                        {
                            currentTrend = s.PriceLevel > lastSwingLow.PriceLevel ? StructureDirection.Bullish : StructureDirection.Bearish;
                        }
                        lastSwingLow = s;
                    }
                }

                // Check for Bullish Break of lastSwingHigh (strictly using swings confirmed at or before bar i)
                if (lastSwingHigh != null && !lastSwingHigh.IsMitigated && i > lastSwingHigh.ConfirmedBarIndex)
                {
                    decimal breakPrice = config.ConfirmationMode == ConfirmationTrigger.Close ? bar.Close : bar.High;
                    if (breakPrice > lastSwingHigh.PriceLevel)
                    {
                        // Bullish break of swing high:
                        // If trend is Bearish -> CHOCH (reversal from downtrend to uptrend)
                        // If trend is Bullish or Neutral -> BOS (continuation or initial structural break)
                        bool isReversal = currentTrend == StructureDirection.Bearish;
                        var eventType = isReversal ? MarketStructureEventType.CHOCH : MarketStructureEventType.BOS;
                        string ruleName = isReversal ? "Bullish CHOCH (Trend Reversal)" : "Bullish BOS (Continuation)";

                        breaks.Add(new SmcEventEvidence
                        {
                            Symbol = bar.Symbol,
                            Timeframe = bar.Timeframe,
                            EventType = eventType,
                            Direction = StructureDirection.Bullish,
                            ConfirmationStatus = bar.IsCompleted ? ConfirmationStatus.Confirmed : ConfirmationStatus.Provisional,
                            EventTimestampUtc = bar.TimestampUtc,
                            ConfirmedTimestampUtc = bar.TimestampUtc,
                            BarIndex = i,
                            ConfirmedBarIndex = i,
                            PriceLevel = lastSwingHigh.PriceLevel,
                            PriceZone = new PriceZone(bar.High, lastSwingHigh.PriceLevel),
                            DetectionRule = $"{ruleName} ({config.ConfirmationMode} trigger)",
                            SupportingEvidence = $"Price {config.ConfirmationMode} ({breakPrice}) broke previous confirmed high ({lastSwingHigh.PriceLevel}) at bar {i} ({bar.TimestampUtc}). Retail nomenclature: {ruleName}.",
                            SupportingCandleTimestamps = new List<long> { lastSwingHigh.EventTimestampUtc, bar.TimestampUtc }
                        });

                        lastSwingHigh.IsMitigated = true;
                        lastSwingHigh.MitigatedTimestampUtc = bar.TimestampUtc;
                        currentTrend = StructureDirection.Bullish;
                    }
                }

                // Check for Bearish Break of lastSwingLow (strictly using swings confirmed at or before bar i)
                if (lastSwingLow != null && !lastSwingLow.IsMitigated && i > lastSwingLow.ConfirmedBarIndex)
                {
                    decimal breakPrice = config.ConfirmationMode == ConfirmationTrigger.Close ? bar.Close : bar.Low;
                    if (breakPrice < lastSwingLow.PriceLevel)
                    {
                        // Bearish break of swing low:
                        // If trend is Bullish -> CHOCH (reversal from uptrend to downtrend)
                        // If trend is Bearish or Neutral -> BOS (continuation or initial structural break)
                        bool isReversal = currentTrend == StructureDirection.Bullish;
                        var eventType = isReversal ? MarketStructureEventType.CHOCH : MarketStructureEventType.BOS;
                        string ruleName = isReversal ? "Bearish CHOCH (Trend Reversal)" : "Bearish BOS (Continuation)";

                        breaks.Add(new SmcEventEvidence
                        {
                            Symbol = bar.Symbol,
                            Timeframe = bar.Timeframe,
                            EventType = eventType,
                            Direction = StructureDirection.Bearish,
                            ConfirmationStatus = bar.IsCompleted ? ConfirmationStatus.Confirmed : ConfirmationStatus.Provisional,
                            EventTimestampUtc = bar.TimestampUtc,
                            ConfirmedTimestampUtc = bar.TimestampUtc,
                            BarIndex = i,
                            ConfirmedBarIndex = i,
                            PriceLevel = lastSwingLow.PriceLevel,
                            PriceZone = new PriceZone(lastSwingLow.PriceLevel, bar.Low),
                            DetectionRule = $"{ruleName} ({config.ConfirmationMode} trigger)",
                            SupportingEvidence = $"Price {config.ConfirmationMode} ({breakPrice}) broke previous confirmed low ({lastSwingLow.PriceLevel}) at bar {i} ({bar.TimestampUtc}). Retail nomenclature: {ruleName}.",
                            SupportingCandleTimestamps = new List<long> { lastSwingLow.EventTimestampUtc, bar.TimestampUtc }
                        });

                        lastSwingLow.IsMitigated = true;
                        lastSwingLow.MitigatedTimestampUtc = bar.TimestampUtc;
                        currentTrend = StructureDirection.Bearish;
                    }
                }
            }

            return breaks;
        }

        // =========================================================================
        // DETECTOR 7: DISPLACEMENT (INSTITUTIONAL MOMENTUM)
        // =========================================================================
        public List<SmcEventEvidence> DetectDisplacements(List<CanonicalCandle> candles, MarketStructureConfig config)
        {
            var displacements = new List<SmcEventEvidence>();
            int period = config.DisplacementAtrPeriod;
            int minLookback = 3;
            if (candles.Count <= minLookback) return displacements;

            // Rolling average body computation using available history up to configured period
            for (int i = minLookback; i < candles.Count; i++)
            {
                int lookback = Math.Min(period, i);
                decimal sumBody = 0m;
                for (int k = i - lookback; k < i; k++)
                {
                    sumBody += Math.Abs(candles[k].Close - candles[k].Open);
                }
                decimal avgBody = sumBody / lookback;
                if (avgBody <= 0m) continue;

                var bar = candles[i];
                decimal currentBody = Math.Abs(bar.Close - bar.Open);
                decimal fullRange = bar.High - bar.Low;

                if (fullRange <= 0m) continue;

                // Displacement criteria: Body >= multiplier * AvgBody AND Body comprises >= configurable body ratio (default 60%) of total range
                decimal minBodyRatio = config.DisplacementBodyRatio > 0m ? config.DisplacementBodyRatio : 0.60m;
                if (currentBody >= (config.DisplacementAtrMultiplier * avgBody) && (currentBody / fullRange) >= minBodyRatio)
                {
                    bool isBullish = bar.Close > bar.Open;
                    displacements.Add(new SmcEventEvidence
                    {
                        Symbol = bar.Symbol,
                        Timeframe = bar.Timeframe,
                        EventType = MarketStructureEventType.Displacement,
                        Direction = isBullish ? StructureDirection.Bullish : StructureDirection.Bearish,
                        ConfirmationStatus = bar.IsCompleted ? ConfirmationStatus.Confirmed : ConfirmationStatus.Provisional,
                        EventTimestampUtc = bar.TimestampUtc,
                        ConfirmedTimestampUtc = bar.TimestampUtc,
                        BarIndex = i,
                        ConfirmedBarIndex = i,
                        PriceLevel = isBullish ? bar.High : bar.Low,
                        PriceZone = new PriceZone(bar.High, bar.Low),
                        DetectionRule = $"Displacement / Expanded Range Bar ({currentBody:F2} vs {avgBody:F2} avg body, {currentBody / fullRange:P0} body ratio)",
                        SupportingEvidence = $"Algorithmic expanded range candle ({currentBody / avgBody:F1}x average body over {lookback} bars). Retail nomenclature: Institutional Displacement.",
                        SupportingCandleTimestamps = new List<long> { bar.TimestampUtc }
                    });
                }
            }

            return displacements;
        }

        // =========================================================================
        // DETECTOR 8: FAIR VALUE GAPS (FVG)
        // =========================================================================
        public List<SmcEventEvidence> DetectFairValueGaps(List<CanonicalCandle> candles, MarketStructureConfig config)
        {
            var fvgs = new List<SmcEventEvidence>();
            if (candles.Count < 3) return fvgs;

            for (int i = 2; i < candles.Count; i++)
            {
                var bar1 = candles[i - 2];
                var bar2 = candles[i - 1]; // Middle impulse candle
                var bar3 = candles[i];

                // Bullish FVG: Low of bar 3 is strictly greater than High of bar 1
                if (bar3.Low > bar1.High && bar2.Close > bar2.Open)
                {
                    decimal gapTop = bar3.Low;
                    decimal gapBottom = bar1.High;
                    var fvgZone = new PriceZone(gapTop, gapBottom);

                    var fvg = new SmcEventEvidence
                    {
                        Symbol = bar2.Symbol,
                        Timeframe = bar2.Timeframe,
                        EventType = MarketStructureEventType.FairValueGap,
                        Direction = StructureDirection.Bullish,
                        ConfirmationStatus = bar3.IsCompleted ? ConfirmationStatus.Confirmed : ConfirmationStatus.Provisional,
                        EventTimestampUtc = bar2.TimestampUtc,
                        ConfirmedTimestampUtc = bar3.TimestampUtc,
                        BarIndex = i - 1,
                        ConfirmedBarIndex = i,
                        PriceLevel = fvgZone.Midpoint, // Consequent Encroachment (50%)
                        PriceZone = fvgZone,
                        DetectionRule = "3-Bar Price Imbalance (Bullish FVG)",
                        SupportingEvidence = $"Algorithmic price gap of {gapTop - gapBottom:F4} between bar {i-2} High ({bar1.High}) and bar {i} Low ({bar3.Low}) confirmed at bar {i}. Retail nomenclature: Fair Value Gap.",
                        SupportingCandleTimestamps = new List<long> { bar1.TimestampUtc, bar2.TimestampUtc, bar3.TimestampUtc }
                    };

                    // Check mitigation in subsequent candles
                    for (int j = i + 1; j < candles.Count; j++)
                    {
                        if (candles[j].Low <= gapBottom)
                        {
                            fvg.IsMitigated = true;
                            fvg.MitigatedTimestampUtc = candles[j].TimestampUtc;
                            break;
                        }
                    }

                    fvgs.Add(fvg);
                }

                // Bearish FVG: High of bar 3 is strictly less than Low of bar 1
                if (bar3.High < bar1.Low && bar2.Close < bar2.Open)
                {
                    decimal gapTop = bar1.Low;
                    decimal gapBottom = bar3.High;
                    var fvgZone = new PriceZone(gapTop, gapBottom);

                    var fvg = new SmcEventEvidence
                    {
                        Symbol = bar2.Symbol,
                        Timeframe = bar2.Timeframe,
                        EventType = MarketStructureEventType.FairValueGap,
                        Direction = StructureDirection.Bearish,
                        ConfirmationStatus = bar3.IsCompleted ? ConfirmationStatus.Confirmed : ConfirmationStatus.Provisional,
                        EventTimestampUtc = bar2.TimestampUtc,
                        ConfirmedTimestampUtc = bar3.TimestampUtc,
                        BarIndex = i - 1,
                        ConfirmedBarIndex = i,
                        PriceLevel = fvgZone.Midpoint,
                        PriceZone = fvgZone,
                        DetectionRule = "3-Bar Price Imbalance (Bearish FVG)",
                        SupportingEvidence = $"Algorithmic price gap of {gapTop - gapBottom:F4} between bar {i-2} Low ({bar1.Low}) and bar {i} High ({bar3.High}) confirmed at bar {i}. Retail nomenclature: Fair Value Gap.",
                        SupportingCandleTimestamps = new List<long> { bar1.TimestampUtc, bar2.TimestampUtc, bar3.TimestampUtc }
                    };

                    for (int j = i + 1; j < candles.Count; j++)
                    {
                        if (candles[j].High >= gapTop)
                        {
                            fvg.IsMitigated = true;
                            fvg.MitigatedTimestampUtc = candles[j].TimestampUtc;
                            break;
                        }
                    }

                    fvgs.Add(fvg);
                }
            }

            return fvgs;
        }

        // =========================================================================
        // DETECTOR 9: ORDER BLOCKS (OB)
        // =========================================================================
        public List<SmcEventEvidence> DetectOrderBlocks(
            List<CanonicalCandle> candles, 
            List<SmcEventEvidence> displacements, 
            List<SmcEventEvidence> breaks, 
            MarketStructureConfig config)
        {
            var orderBlocks = new List<SmcEventEvidence>();
            var triggerIndices = displacements.Select(d => d.BarIndex)
                .Concat(breaks.Select(b => b.BarIndex))
                .Distinct()
                .OrderBy(idx => idx)
                .ToList();

            foreach (var triggerIdx in triggerIndices)
            {
                if (triggerIdx <= 0 || triggerIdx >= candles.Count) continue;
                var triggerBar = candles[triggerIdx];
                bool isBullishTrigger = triggerBar.Close > triggerBar.Open;

                // Look back up to configurable bars before the trigger move to locate the origin order block candle
                int maxLookback = config?.OrderBlockLookbackBars > 0 ? config.OrderBlockLookbackBars : 3;
                int obIdx = -1;
                for (int k = triggerIdx - 1; k >= Math.Max(0, triggerIdx - maxLookback); k--)
                {
                    if (isBullishTrigger && candles[k].Close < candles[k].Open) // Last down-close candle
                    {
                        obIdx = k;
                        break;
                    }
                    if (!isBullishTrigger && candles[k].Close > candles[k].Open) // Last up-close candle
                    {
                        obIdx = k;
                        break;
                    }
                }

                if (obIdx < 0) obIdx = triggerIdx - 1; // Fallback to immediate prior candle
                if (obIdx < 0) continue;

                var obCandle = candles[obIdx];
                var obZone = new PriceZone(obCandle.High, obCandle.Low);

                var ob = new SmcEventEvidence
                {
                    Symbol = obCandle.Symbol,
                    Timeframe = obCandle.Timeframe,
                    EventType = MarketStructureEventType.OrderBlock,
                    Direction = isBullishTrigger ? StructureDirection.Bullish : StructureDirection.Bearish,
                    ConfirmationStatus = triggerBar.IsCompleted ? ConfirmationStatus.Confirmed : ConfirmationStatus.Provisional,
                    EventTimestampUtc = obCandle.TimestampUtc,
                    ConfirmedTimestampUtc = triggerBar.TimestampUtc,
                    BarIndex = obIdx,
                    ConfirmedBarIndex = triggerIdx,
                    PriceLevel = obZone.Midpoint,
                    PriceZone = obZone,
                    DetectionRule = isBullishTrigger ? "Pre-Expansion Down-Close Origin Candle" : "Pre-Expansion Up-Close Origin Candle",
                    SupportingEvidence = $"Algorithmic origin zone ({obZone.Bottom} - {obZone.Top}) at bar {obIdx} preceding volatility expansion at bar {triggerIdx} ({triggerBar.TimestampUtc}). Retail nomenclature: Order Block (OB).",
                    SupportingCandleTimestamps = new List<long> { obCandle.TimestampUtc, triggerBar.TimestampUtc }
                };

                // Check subsequent mitigation
                for (int j = triggerIdx + 1; j < candles.Count; j++)
                {
                    if (isBullishTrigger && candles[j].Low <= obZone.Bottom)
                    {
                        ob.IsMitigated = true;
                        ob.MitigatedTimestampUtc = candles[j].TimestampUtc;
                        break;
                    }
                    if (!isBullishTrigger && candles[j].High >= obZone.Top)
                    {
                        ob.IsMitigated = true;
                        ob.MitigatedTimestampUtc = candles[j].TimestampUtc;
                        break;
                    }
                }

                orderBlocks.Add(ob);
            }

            return orderBlocks;
        }

        // =========================================================================
        // DETECTOR 4, 5 & 6: LIQUIDITY POOLS (BSL/SSL) & LIQUIDITY SWEEPS
        // =========================================================================
        public List<SmcEventEvidence> DetectLiquidityPoolsAndSweeps(
            List<CanonicalCandle> candles, 
            List<SmcEventEvidence> swings, 
            MarketStructureConfig config)
        {
            var events = new List<SmcEventEvidence>();
            int right = config.SwingRightBars;

            foreach (var swing in swings)
            {
                // Register Buy-side / Sell-side liquidity pool above/below swing extremes
                bool isBsl = swing.EventType == MarketStructureEventType.SwingHigh;
                var poolType = isBsl ? MarketStructureEventType.BuySideLiquidity : MarketStructureEventType.SellSideLiquidity;
                string poolName = isBsl ? "Buy-side Liquidity Pool (BSL)" : "Sell-side Liquidity Pool (SSL)";

                var pool = new SmcEventEvidence
                {
                    Symbol = swing.Symbol,
                    Timeframe = swing.Timeframe,
                    EventType = poolType,
                    Direction = isBsl ? StructureDirection.Bearish : StructureDirection.Bullish,
                    ConfirmationStatus = swing.ConfirmationStatus,
                    EventTimestampUtc = swing.EventTimestampUtc,
                    ConfirmedTimestampUtc = swing.ConfirmedTimestampUtc,
                    BarIndex = swing.BarIndex,
                    ConfirmedBarIndex = swing.ConfirmedBarIndex,
                    PriceLevel = swing.PriceLevel,
                    PriceZone = swing.PriceZone,
                    DetectionRule = poolName,
                    SupportingEvidence = $"Resting {poolName} at price {swing.PriceLevel} from confirmed fractal swing at bar {swing.BarIndex}.",
                    SupportingCandleTimestamps = new List<long> { swing.EventTimestampUtc }
                };
                events.Add(pool);

                // Detect Liquidity Sweeps on subsequent bars
                int startSearch = swing.ConfirmedBarIndex + 1;
                for (int j = startSearch; j < candles.Count; j++)
                {
                    var bar = candles[j];

                    if (isBsl)
                    {
                        // Bearish BSL Sweep: High pierces swing level, but Close closes back inside (below level)
                        if (bar.High > swing.PriceLevel && bar.Close <= swing.PriceLevel)
                        {
                            events.Add(new SmcEventEvidence
                            {
                                Symbol = bar.Symbol,
                                Timeframe = bar.Timeframe,
                                EventType = MarketStructureEventType.LiquiditySweep,
                                Direction = StructureDirection.Bearish,
                                ConfirmationStatus = bar.IsCompleted ? ConfirmationStatus.Confirmed : ConfirmationStatus.Provisional,
                                EventTimestampUtc = bar.TimestampUtc,
                                ConfirmedTimestampUtc = bar.TimestampUtc,
                                BarIndex = j,
                                ConfirmedBarIndex = j,
                                PriceLevel = swing.PriceLevel,
                                PriceZone = new PriceZone(bar.High, swing.PriceLevel),
                                DetectionRule = "Extreme High False Breakout (BSL Sweep)",
                                SupportingEvidence = $"Price pierced confirmed swing high ({swing.PriceLevel}) with High of {bar.High}, but closed back inside ({bar.Close}) at bar {j} ({bar.TimestampUtc}). Retail nomenclature: Liquidity Sweep / Turtle Soup.",
                                SupportingCandleTimestamps = new List<long> { swing.EventTimestampUtc, bar.TimestampUtc }
                            });
                            pool.IsMitigated = true;
                            pool.MitigatedTimestampUtc = bar.TimestampUtc;
                            break;
                        }
                    }
                    else
                    {
                        // Bullish SSL Sweep: Low pierces swing level, but Close closes back inside (above level)
                        if (bar.Low < swing.PriceLevel && bar.Close >= swing.PriceLevel)
                        {
                            events.Add(new SmcEventEvidence
                            {
                                Symbol = bar.Symbol,
                                Timeframe = bar.Timeframe,
                                EventType = MarketStructureEventType.LiquiditySweep,
                                Direction = StructureDirection.Bullish,
                                ConfirmationStatus = bar.IsCompleted ? ConfirmationStatus.Confirmed : ConfirmationStatus.Provisional,
                                EventTimestampUtc = bar.TimestampUtc,
                                ConfirmedTimestampUtc = bar.TimestampUtc,
                                BarIndex = j,
                                ConfirmedBarIndex = j,
                                PriceLevel = swing.PriceLevel,
                                PriceZone = new PriceZone(swing.PriceLevel, bar.Low),
                                DetectionRule = "Extreme Low False Breakout (SSL Sweep)",
                                SupportingEvidence = $"Price pierced confirmed swing low ({swing.PriceLevel}) with Low of {bar.Low}, but closed back inside ({bar.Close}) at bar {j} ({bar.TimestampUtc}). Retail nomenclature: Liquidity Sweep / Turtle Soup.",
                                SupportingCandleTimestamps = new List<long> { swing.EventTimestampUtc, bar.TimestampUtc }
                            });
                            pool.IsMitigated = true;
                            pool.MitigatedTimestampUtc = bar.TimestampUtc;
                            break;
                        }
                    }
                }
            }

            return events;
        }

        // =========================================================================
        // DETECTOR 10 & 11: DEALING RANGE & PREMIUM / DISCOUNT ZONES
        // =========================================================================
        public DealingRangeState ComputeDealingRange(List<CanonicalCandle> candles, List<SmcEventEvidence> swings)
        {
            var range = new DealingRangeState
            {
                Symbol = candles.Count > 0 ? candles[0].Symbol : "UNKNOWN",
                CurrentPrice = candles.Count > 0 ? candles.Last().Close : 0m
            };

            var lastHigh = swings.Where(s => s.EventType == MarketStructureEventType.SwingHigh)
                .OrderByDescending(s => s.BarIndex)
                .FirstOrDefault();

            var lastLow = swings.Where(s => s.EventType == MarketStructureEventType.SwingLow)
                .OrderByDescending(s => s.BarIndex)
                .FirstOrDefault();

            if (lastHigh != null && lastLow != null)
            {
                range.RangeHigh = lastHigh.PriceLevel;
                range.RangeHighTimestampUtc = lastHigh.EventTimestampUtc;
                range.RangeLow = lastLow.PriceLevel;
                range.RangeLowTimestampUtc = lastLow.EventTimestampUtc;
            }
            else if (candles.Count > 0)
            {
                // Fallback to series absolute extremes
                range.RangeHigh = candles.Max(c => c.High);
                range.RangeLow = candles.Min(c => c.Low);
                range.RangeHighTimestampUtc = candles.First(c => c.High == range.RangeHigh).TimestampUtc;
                range.RangeLowTimestampUtc = candles.First(c => c.Low == range.RangeLow).TimestampUtc;
            }

            return range;
        }

        // =========================================================================
        // DETECTOR 12: MULTI-TIMEFRAME (MTF) STRUCTURE ALIGNMENT
        // =========================================================================
        public MultiTimeframeAlignment AlignMultiTimeframe(
            MarketStructureAnalysisResult htfResult, 
            MarketStructureAnalysisResult ltfResult,
            long? evaluationTimestampUtc = null)
        {
            StructureDirection htfBias = htfResult?.CurrentBias ?? StructureDirection.Neutral;
            StructureDirection ltfTrend = ltfResult?.CurrentBias ?? StructureDirection.Neutral;

            // Zero-Lookahead Guard: If evaluation timestamp is specified, strictly filter out events confirmed after that timestamp
            if (evaluationTimestampUtc.HasValue)
            {
                long evalTs = evaluationTimestampUtc.Value;

                var validHtfBreaks = htfResult?.Events?
                    .Where(e => (e.EventType == MarketStructureEventType.BOS || e.EventType == MarketStructureEventType.CHOCH)
                                && e.ConfirmationStatus == ConfirmationStatus.Confirmed
                                && e.ConfirmedTimestampUtc <= evalTs)
                    .OrderByDescending(e => e.ConfirmedTimestampUtc)
                    .ToList();

                htfBias = validHtfBreaks != null && validHtfBreaks.Count > 0 
                    ? validHtfBreaks[0].Direction 
                    : StructureDirection.Neutral;

                var validLtfBreaks = ltfResult?.Events?
                    .Where(e => (e.EventType == MarketStructureEventType.BOS || e.EventType == MarketStructureEventType.CHOCH)
                                && e.ConfirmationStatus == ConfirmationStatus.Confirmed
                                && e.ConfirmedTimestampUtc <= evalTs)
                    .OrderByDescending(e => e.ConfirmedTimestampUtc)
                    .ToList();

                ltfTrend = validLtfBreaks != null && validLtfBreaks.Count > 0 
                    ? validLtfBreaks[0].Direction 
                    : StructureDirection.Neutral;
            }

            var alignment = new MultiTimeframeAlignment
            {
                HtfTimeframe = htfResult?.Timeframe ?? "HTF",
                HtfBias = htfBias,
                LtfTimeframe = ltfResult?.Timeframe ?? "LTF",
                LtfTrend = ltfTrend
            };

            if (alignment.HtfBias == StructureDirection.Neutral)
            {
                alignment.AlignmentSummary = $"Higher Timeframe ({alignment.HtfTimeframe}) structure is currently Neutral/Ranging. Exercise caution.";
            }
            else if (alignment.IsAligned)
            {
                alignment.AlignmentSummary = $"Strong Multi-Timeframe Alignment: HTF ({alignment.HtfTimeframe}) and LTF ({alignment.LtfTimeframe}) are mutually aligned {alignment.HtfBias.ToString().ToUpperInvariant()}.";
            }
            else
            {
                alignment.AlignmentSummary = $"Multi-Timeframe Divergence: HTF is {alignment.HtfBias} while LTF is {alignment.LtfTrend}. Waiting for lower timeframe alignment confluence.";
            }

            return alignment;
        }
    }
}
