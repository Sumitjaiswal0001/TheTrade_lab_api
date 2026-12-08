using System;
using System.Collections.Generic;
using System.Linq;
using ProjectAPI.Models.MarketData;
using ProjectAPI.Services.MarketData;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class TechnicalIndicatorEngineTests
    {
        private readonly TechnicalIndicatorEngine _engine = new TechnicalIndicatorEngine();

        private List<CanonicalCandle> GenerateRisingCandles(int count, decimal startPrice = 100m, decimal step = 1m)
        {
            var list = new List<CanonicalCandle>();
            long baseTime = 1700000000;
            for (int i = 0; i < count; i++)
            {
                decimal close = startPrice + (i * step);
                decimal open = close - (step * 0.5m);
                decimal high = close + (step * 0.5m);
                decimal low = open - (step * 0.2m);
                list.Add(new CanonicalCandle
                {
                    Symbol = "TEST",
                    Timeframe = "M15",
                    TimestampUtc = baseTime + (i * 900),
                    Open = open,
                    High = high,
                    Low = low,
                    Close = close,
                    Volume = 1000m,
                    Provenance = DataProvenance.BrokerHistorical
                });
            }
            return list;
        }

        private List<CanonicalCandle> GenerateFallingCandles(int count, decimal startPrice = 100m, decimal step = 1m)
        {
            var list = new List<CanonicalCandle>();
            long baseTime = 1700000000;
            for (int i = 0; i < count; i++)
            {
                decimal close = startPrice - (i * step);
                decimal open = close + (step * 0.5m);
                decimal high = open + (step * 0.2m);
                decimal low = close - (step * 0.5m);
                list.Add(new CanonicalCandle
                {
                    Symbol = "TEST",
                    Timeframe = "M15",
                    TimestampUtc = baseTime + (i * 900),
                    Open = open,
                    High = high,
                    Low = low,
                    Close = close,
                    Volume = 1000m,
                    Provenance = DataProvenance.BrokerHistorical
                });
            }
            return list;
        }

        private List<CanonicalCandle> GenerateFlatCandles(int count, decimal flatPrice = 100m)
        {
            var list = new List<CanonicalCandle>();
            long baseTime = 1700000000;
            for (int i = 0; i < count; i++)
            {
                list.Add(new CanonicalCandle
                {
                    Symbol = "TEST",
                    Timeframe = "M15",
                    TimestampUtc = baseTime + (i * 900),
                    Open = flatPrice,
                    High = flatPrice,
                    Low = flatPrice,
                    Close = flatPrice,
                    Volume = 500m,
                    Provenance = DataProvenance.BrokerHistorical
                });
            }
            return list;
        }

        #region Scenario 1: Normal rising market

        [Fact]
        public void Scenario01_NormalRisingMarket_CalculatesEmaAndRsiCorrectly()
        {
            var candles = GenerateRisingCandles(30, startPrice: 100m, step: 1m);

            var ema9 = _engine.ComputeEma(candles, 9);
            Assert.NotEmpty(ema9);
            Assert.Equal(22, ema9.Count); // 30 - 9 + 1 = 22

            // Rising market: EMA should be strictly increasing
            for (int i = 1; i < ema9.Count; i++)
            {
                Assert.True(ema9[i].Value > ema9[i - 1].Value, $"EMA at {i} ({ema9[i].Value}) should exceed EMA at {i - 1} ({ema9[i - 1].Value})");
            }

            var rsi14 = _engine.ComputeRsi(candles, 14);
            Assert.NotEmpty(rsi14);
            // Because all deltas are purely positive (+1.0m), RSI should be 100.0m
            Assert.All(rsi14, pt => Assert.Equal(100.0m, pt.Value));
        }

        #endregion

        #region Scenario 2: Normal falling market

        [Fact]
        public void Scenario02_NormalFallingMarket_CalculatesEmaAndRsiCorrectly()
        {
            var candles = GenerateFallingCandles(30, startPrice: 200m, step: 1m);

            var ema9 = _engine.ComputeEma(candles, 9);
            Assert.NotEmpty(ema9);
            Assert.Equal(22, ema9.Count);

            // Falling market: EMA should be strictly decreasing
            for (int i = 1; i < ema9.Count; i++)
            {
                Assert.True(ema9[i].Value < ema9[i - 1].Value, $"EMA at {i} ({ema9[i].Value}) should be below EMA at {i - 1} ({ema9[i - 1].Value})");
            }

            var rsi14 = _engine.ComputeRsi(candles, 14);
            Assert.NotEmpty(rsi14);
            // Because all deltas are purely negative (-1.0m), RSI should be 0.0m
            Assert.All(rsi14, pt => Assert.Equal(0.0m, pt.Value));
        }

        #endregion

        #region Scenario 3: Flat market

        [Fact]
        public void Scenario03_FlatMarket_EmaMatchesFlatPriceAndRsiEqualsFifty()
        {
            var candles = GenerateFlatCandles(30, flatPrice: 150m);

            var ema9 = _engine.ComputeEma(candles, 9);
            Assert.NotEmpty(ema9);
            Assert.All(ema9, pt => Assert.Equal(150.0m, pt.Value));

            var rsi14 = _engine.ComputeRsi(candles, 14);
            Assert.NotEmpty(rsi14);
            // Flat market: gain = 0 and loss = 0; RSI = 50.0m (neutral momentum)
            Assert.All(rsi14, pt => Assert.Equal(50.0m, pt.Value));

            var macd = _engine.ComputeMacd(candles, 12, 26, 9);
            // Flat market: MACD line and signal should be 0.0m
            if (candles.Count >= 35)
            {
                Assert.All(macd.MacdLine, pt => Assert.Equal(0.0m, pt.Value));
                Assert.All(macd.SignalLine, pt => Assert.Equal(0.0m, pt.Value));
                Assert.All(macd.Histogram, pt => Assert.Equal(0.0m, pt.Value));
            }

            var atr = _engine.ComputeAtr(candles, 14);
            Assert.NotEmpty(atr);
            Assert.All(atr, pt => Assert.Equal(0.0m, pt.Value));
        }

        #endregion

        #region Scenario 4: Alternating market

        [Fact]
        public void Scenario04_AlternatingMarket_OscillatesAccurately()
        {
            var candles = new List<CanonicalCandle>();
            long baseTime = 1700000000;
            for (int i = 0; i < 40; i++)
            {
                decimal close = (i % 2 == 0) ? 100m : 102m;
                candles.Add(new CanonicalCandle
                {
                    Symbol = "TEST",
                    Timeframe = "M15",
                    TimestampUtc = baseTime + (i * 900),
                    Open = 101m,
                    High = 103m,
                    Low = 99m,
                    Close = close,
                    Volume = 500m
                });
            }

            var rsi = _engine.ComputeRsi(candles, 14);
            Assert.NotEmpty(rsi);
            // In an oscillating symmetrical market, RSI stays balanced around 50
            foreach (var pt in rsi)
            {
                Assert.True(pt.Value >= 40.0m && pt.Value <= 60.0m, $"RSI {pt.Value} expected between 40 and 60 in alternating sequence");
            }
        }

        #endregion

        #region Scenario 5: Insufficient candle history

        [Fact]
        public void Scenario05_InsufficientHistory_ReturnsEmptyCollectionsAndNullSnapshots()
        {
            var candles = GenerateRisingCandles(10);

            // EMA 20 requires 20 candles
            var ema20 = _engine.ComputeEma(candles, 20);
            Assert.Empty(ema20);

            // RSI 14 requires 15 candles (14 + 1)
            var rsi14 = _engine.ComputeRsi(candles, 14);
            Assert.Empty(rsi14);

            // MACD 12/26/9 requires 26 + 9 = 35 candles
            var macd = _engine.ComputeMacd(candles, 12, 26, 9);
            Assert.Empty(macd.MacdLine);
            Assert.Empty(macd.SignalLine);
            Assert.Empty(macd.Histogram);

            // ATR 14 requires 14 candles
            var atr14 = _engine.ComputeAtr(candles, 14);
            Assert.Empty(atr14);

            // Snapshot check with 10 candles: only EMA 9 is available; others are null
            var snapshot = _engine.ComputeLatestSnapshot(candles);
            Assert.NotNull(snapshot);
            Assert.NotNull(snapshot.Ema9);
            Assert.Null(snapshot.Ema20);
            Assert.Null(snapshot.Ema50);
            Assert.Null(snapshot.Ema100);
            Assert.Null(snapshot.Ema200);
            Assert.Null(snapshot.Rsi14);
            Assert.Null(snapshot.Macd);
            Assert.Null(snapshot.Atr14);
        }

        #endregion

        #region Scenario 6: Duplicate candle timestamps

        [Fact]
        public void Scenario06_DuplicateTimestamps_ThrowsArgumentException()
        {
            var candles = GenerateRisingCandles(15);
            // Duplicate timestamp at index 5
            candles[5].TimestampUtc = candles[4].TimestampUtc;

            var ex = Assert.Throws<ArgumentException>(() => _engine.ComputeEma(candles, 9));
            Assert.Contains("Duplicate candle timestamp", ex.Message);
        }

        #endregion

        #region Scenario 7: Out-of-order candle timestamps

        [Fact]
        public void Scenario07_OutOfOrderTimestamps_ThrowsArgumentException()
        {
            var candles = GenerateRisingCandles(15);
            // Reverse chronological order
            candles.Reverse();

            var ex = Assert.Throws<ArgumentException>(() => _engine.ComputeEma(candles, 9));
            Assert.Contains("Out-of-order candle sequence detected", ex.Message);
        }

        #endregion

        #region Scenario 8: Invalid OHLC relationships

        [Fact]
        public void Scenario08_InvalidOhlcRelationships_ThrowsArgumentException()
        {
            // Case 1: High < Low (Low > High)
            var candles1 = GenerateRisingCandles(15);
            candles1[3].High = 90m;
            candles1[3].Low = 110m;
            var ex1 = Assert.Throws<ArgumentException>(() => _engine.ComputeEma(candles1, 9));
            Assert.Contains("Low", ex1.Message);

            // Case 2: Open > High
            var candles2 = GenerateRisingCandles(15);
            candles2[3].Low = 50m;
            candles2[3].High = 100m;
            candles2[3].Open = 150m;
            candles2[3].Close = 75m;
            var ex2 = Assert.Throws<ArgumentException>(() => _engine.ComputeEma(candles2, 9));
            Assert.Contains("Open/Close exceeds High", ex2.Message);

            // Case 3: Close < Low
            var candles3 = GenerateRisingCandles(15);
            candles3[3].High = 100m;
            candles3[3].Open = 80m;
            candles3[3].Low = 60m;
            candles3[3].Close = 40m;
            var ex3 = Assert.Throws<ArgumentException>(() => _engine.ComputeEma(candles3, 9));
            Assert.Contains("Open/Close below Low", ex3.Message);

            // Case 4: Non-positive price
            var candles4 = GenerateRisingCandles(15);
            candles4[3].Close = 0m;
            var ex4 = Assert.Throws<ArgumentException>(() => _engine.ComputeEma(candles4, 9));
            Assert.Contains("Non-positive", ex4.Message);

            // Case 5: Negative volume
            var candles5 = GenerateRisingCandles(15);
            candles5[3].Volume = -5m;
            var ex5 = Assert.Throws<ArgumentException>(() => _engine.ComputeEma(candles5, 9));
            Assert.Contains("Negative volume", ex5.Message);
        }

        #endregion

        #region Scenario 9: Missing candle intervals

        [Fact]
        public void Scenario09_MissingCandleIntervals_ProcessedWithoutSyntheticInterpolation()
        {
            var candles = GenerateRisingCandles(20);
            // Introduce a 2-hour gap between candle 9 and 10 (e.g. weekend or session break)
            for (int i = 10; i < candles.Count; i++)
            {
                candles[i].TimestampUtc += 7200; // +2 hours gap
            }

            // Timestamps are strictly monotonic, so this is valid real-world data with missing intervals
            var ema9 = _engine.ComputeEma(candles, 9);
            Assert.Equal(12, ema9.Count);
            Assert.Equal(candles[8].TimestampUtc, ema9[0].TimestampUtc);
            Assert.Equal(candles[9].TimestampUtc, ema9[1].TimestampUtc);
            Assert.Equal(candles[10].TimestampUtc, ema9[2].TimestampUtc);
        }

        #endregion

        #region Scenario 10: Extremely small price movements (Forex pips)

        [Fact]
        public void Scenario10_ExtremelySmallPriceMovements_CalculatesAccurately()
        {
            var candles = new List<CanonicalCandle>();
            long baseTime = 1700000000;
            decimal basePrice = 1.08500m;

            for (int i = 0; i < 30; i++)
            {
                decimal step = (i % 2 == 0) ? 0.00005m : -0.00002m;
                decimal close = basePrice + (i * 0.00003m) + step;
                decimal open = close - 0.00002m;
                decimal high = close + 0.00004m;
                decimal low = open - 0.00003m;

                candles.Add(new CanonicalCandle
                {
                    Symbol = "EURUSD",
                    Timeframe = "M5",
                    TimestampUtc = baseTime + (i * 300),
                    Open = open,
                    High = high,
                    Low = low,
                    Close = close,
                    Volume = 100m
                });
            }

            var ema9 = _engine.ComputeEma(candles, 9);
            Assert.NotEmpty(ema9);
            Assert.All(ema9, pt => Assert.True(pt.Value > 1.08000m && pt.Value < 1.09000m));

            var rsi14 = _engine.ComputeRsi(candles, 14);
            Assert.NotEmpty(rsi14);
            Assert.All(rsi14, pt => Assert.True(pt.Value >= 0m && pt.Value <= 100m));

            var atr14 = _engine.ComputeAtr(candles, 14);
            Assert.NotEmpty(atr14);
            Assert.All(atr14, pt => Assert.True(pt.Value > 0m && pt.Value < 0.001m));
        }

        #endregion

        #region Scenario 11: Large price values (Crypto BTC levels)

        [Fact]
        public void Scenario11_LargePriceValues_CalculatesWithoutOverflow()
        {
            var candles = GenerateRisingCandles(50, startPrice: 85000m, step: 250m);

            var ema20 = _engine.ComputeEma(candles, 20);
            Assert.NotEmpty(ema20);
            Assert.Equal(31, ema20.Count);
            Assert.True(ema20.Last().Value > 85000m && ema20.Last().Value < 100000m);

            var macd = _engine.ComputeMacd(candles, 12, 26, 9);
            Assert.NotEmpty(macd.MacdLine);
            Assert.NotEmpty(macd.SignalLine);
            Assert.NotEmpty(macd.Histogram);

            var atr = _engine.ComputeAtr(candles, 14);
            Assert.NotEmpty(atr);
            Assert.True(atr.Last().Value > 0m);
        }

        #endregion

        #region Scenario 12: Repeated evaluation determinism

        [Fact]
        public void Scenario12_RepeatedEvaluation_IsPurelyDeterministic()
        {
            var candles = GenerateRisingCandles(50, startPrice: 100m, step: 1.5m);

            var run1_ema = _engine.ComputeEma(candles, 20);
            var run2_ema = _engine.ComputeEma(candles, 20);
            Assert.Equal(run1_ema.Count, run2_ema.Count);
            for (int i = 0; i < run1_ema.Count; i++)
            {
                Assert.Equal(run1_ema[i].TimestampUtc, run2_ema[i].TimestampUtc);
                Assert.Equal(run1_ema[i].Value, run2_ema[i].Value);
            }

            var run1_rsi = _engine.ComputeRsi(candles, 14);
            var run2_rsi = _engine.ComputeRsi(candles, 14);
            Assert.Equal(run1_rsi.Count, run2_rsi.Count);
            for (int i = 0; i < run1_rsi.Count; i++)
            {
                Assert.Equal(run1_rsi[i].Value, run2_rsi[i].Value);
            }

            var run1_macd = _engine.ComputeMacd(candles, 12, 26, 9);
            var run2_macd = _engine.ComputeMacd(candles, 12, 26, 9);
            Assert.Equal(run1_macd.MacdLine.Count, run2_macd.MacdLine.Count);
            for (int i = 0; i < run1_macd.MacdLine.Count; i++)
            {
                Assert.Equal(run1_macd.MacdLine[i].Value, run2_macd.MacdLine[i].Value);
                Assert.Equal(run1_macd.SignalLine[i].Value, run2_macd.SignalLine[i].Value);
                Assert.Equal(run1_macd.Histogram[i].Value, run2_macd.Histogram[i].Value);
            }
        }

        #endregion

        #region Scenario 13: Zero lookahead bias

        [Fact]
        public void Scenario13_ZeroLookaheadBias_HistoricPointsUnchangedByFutureData()
        {
            var allCandles = GenerateRisingCandles(60, startPrice: 50m, step: 0.8m);
            var truncatedCandles = allCandles.Take(40).ToList();

            var fullEma = _engine.ComputeEma(allCandles, 14);
            var truncEma = _engine.ComputeEma(truncatedCandles, 14);

            // Truncated series has 40 - 14 + 1 = 27 points
            Assert.Equal(27, truncEma.Count);

            // Every historic point up to index 26 must be bit-for-bit identical
            for (int i = 0; i < truncEma.Count; i++)
            {
                Assert.Equal(truncEma[i].TimestampUtc, fullEma[i].TimestampUtc);
                Assert.Equal(truncEma[i].Value, fullEma[i].Value);
            }

            var fullRsi = _engine.ComputeRsi(allCandles, 14);
            var truncRsi = _engine.ComputeRsi(truncatedCandles, 14);
            Assert.Equal(26, truncRsi.Count);
            for (int i = 0; i < truncRsi.Count; i++)
            {
                Assert.Equal(truncRsi[i].TimestampUtc, fullRsi[i].TimestampUtc);
                Assert.Equal(truncRsi[i].Value, fullRsi[i].Value);
            }
        }

        #endregion

        #region Scenario 14: Angular Parity Verification

        [Fact]
        public void Scenario14_AngularParity_MatchesFrontendIndicatorEngineFormulas()
        {
            // Exact mock candles from Angular indicator-engine.service.spec.ts:
            // { time: 100, open: 10, high: 12, low: 9, close: 11 }
            // { time: 160, open: 11, high: 14, low: 10, close: 13 }
            // { time: 220, open: 13, high: 15, low: 12, close: 14 }
            // { time: 280, open: 14, high: 16, low: 13, close: 12 }
            // { time: 340, open: 12, high: 17, low: 11, close: 15 }
            var mockCandles = new List<CanonicalCandle>
            {
                new CanonicalCandle { TimestampUtc = 100, Open = 10m, High = 12m, Low = 9m, Close = 11m, Volume = 100m },
                new CanonicalCandle { TimestampUtc = 160, Open = 11m, High = 14m, Low = 10m, Close = 13m, Volume = 100m },
                new CanonicalCandle { TimestampUtc = 220, Open = 13m, High = 15m, Low = 12m, Close = 14m, Volume = 100m },
                new CanonicalCandle { TimestampUtc = 280, Open = 14m, High = 16m, Low = 11m, Close = 12m, Volume = 100m },
                new CanonicalCandle { TimestampUtc = 340, Open = 12m, High = 17m, Low = 11m, Close = 15m, Volume = 100m }
            };

            // Angular spec for EMA(3):
            // k = 2 / (3 + 1) = 0.5
            // Seed SMA at index 2 (time 220) = (11 + 13 + 14) / 3 = 12.66667
            // Index 3 (time 280): close = 12; EMA = 12 * 0.5 + 12.66667 * 0.5 = 12.33333
            // Index 4 (time 340): close = 15; EMA = 15 * 0.5 + 12.33333 * 0.5 = 13.66667
            var emaResult = _engine.ComputeEma(mockCandles, 3);
            Assert.Equal(3, emaResult.Count);

            Assert.Equal(100 + 120, emaResult[0].TimestampUtc); // 220
            Assert.Equal(12.6667m, Math.Round(emaResult[0].Value, 4));

            Assert.Equal(280, emaResult[1].TimestampUtc);
            Assert.Equal(12.3333m, Math.Round(emaResult[1].Value, 4));

            Assert.Equal(340, emaResult[2].TimestampUtc);
            Assert.Equal(13.6667m, Math.Round(emaResult[2].Value, 4));
        }

        #endregion

        #region Scenario 15: MACD Calculation & Alignment

        [Fact]
        public void Scenario15_MacdCalculation_ProperlyAlignsSignalAndHistogram()
        {
            var candles = GenerateRisingCandles(60, startPrice: 100m, step: 0.5m);

            var macd = _engine.ComputeMacd(candles, 12, 26, 9);

            // Fast=12, Slow=26 -> slow starts at index 25 (candle 26).
            // Signal=9 -> requires 9 MACD points -> starts at index 25 + 8 = 33.
            // Total candles = 60.
            Assert.NotEmpty(macd.MacdLine);
            Assert.NotEmpty(macd.SignalLine);
            Assert.NotEmpty(macd.Histogram);

            Assert.Equal(macd.SignalLine.Count, macd.Histogram.Count);

            // Verify Histogram = MacdLine - SignalLine at each point
            var macdMap = macd.MacdLine.ToDictionary(m => m.TimestampUtc, m => m.Value);
            foreach (var h in macd.Histogram)
            {
                var sig = macd.SignalLine.First(s => s.TimestampUtc == h.TimestampUtc).Value;
                var line = macdMap[h.TimestampUtc];
                Assert.Equal(line - sig, h.Value);
            }
        }

        #endregion
    }
}
