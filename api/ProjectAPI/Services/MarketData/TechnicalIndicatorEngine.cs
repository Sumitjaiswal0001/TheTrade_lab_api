using System;
using System.Collections.Generic;
using System.Linq;
using ProjectAPI.Models.MarketData;

namespace ProjectAPI.Services.MarketData
{
    /// <summary>
    /// Represents a single numerical point computed by a technical indicator.
    /// </summary>
    public class IndicatorPoint
    {
        public long TimestampUtc { get; }
        public decimal Value { get; }
        public DateTime DateTimeUtc => DateTimeOffset.FromUnixTimeSeconds(TimestampUtc).UtcDateTime;

        public IndicatorPoint(long timestampUtc, decimal value)
        {
            TimestampUtc = timestampUtc;
            Value = value;
        }

        public override string ToString() => $"{DateTimeUtc:yyyy-MM-dd HH:mm} UTC: {Value:F4}";
    }

    /// <summary>
    /// Represents a point in time for the MACD oscillator (MACD Line, Signal Line, Histogram).
    /// </summary>
    public class MacdPoint
    {
        public long TimestampUtc { get; }
        public decimal MacdLine { get; }
        public decimal SignalLine { get; }
        public decimal Histogram { get; }
        public bool IsBullish => Histogram >= 0;
        public DateTime DateTimeUtc => DateTimeOffset.FromUnixTimeSeconds(TimestampUtc).UtcDateTime;

        public MacdPoint(long timestampUtc, decimal macdLine, decimal signalLine, decimal histogram)
        {
            TimestampUtc = timestampUtc;
            MacdLine = macdLine;
            SignalLine = signalLine;
            Histogram = histogram;
        }

        public override string ToString() => $"{DateTimeUtc:yyyy-MM-dd HH:mm} UTC | MACD: {MacdLine:F4}, Sig: {SignalLine:F4}, Hist: {Histogram:F4}";
    }

    /// <summary>
    /// Encapsulates the complete series result of a MACD calculation.
    /// </summary>
    public class MacdResult
    {
        public IReadOnlyList<MacdPoint> Points { get; }
        public IReadOnlyList<IndicatorPoint> MacdLine { get; }
        public IReadOnlyList<IndicatorPoint> SignalLine { get; }
        public IReadOnlyList<IndicatorPoint> Histogram { get; }

        public MacdResult(IReadOnlyList<MacdPoint> points)
        {
            Points = points ?? new List<MacdPoint>().AsReadOnly();
            MacdLine = Points.Select(p => new IndicatorPoint(p.TimestampUtc, p.MacdLine)).ToList().AsReadOnly();
            SignalLine = Points.Select(p => new IndicatorPoint(p.TimestampUtc, p.SignalLine)).ToList().AsReadOnly();
            Histogram = Points.Select(p => new IndicatorPoint(p.TimestampUtc, p.Histogram)).ToList().AsReadOnly();
        }

        public static MacdResult Empty => new MacdResult(new List<MacdPoint>().AsReadOnly());
    }

    /// <summary>
    /// Represents a point-in-time snapshot of major indicators on the most recent completed candle.
    /// </summary>
    public class IndicatorSnapshot
    {
        public long TimestampUtc { get; set; }
        public DateTime DateTimeUtc => DateTimeOffset.FromUnixTimeSeconds(TimestampUtc).UtcDateTime;
        public decimal? Ema9 { get; set; }
        public decimal? Ema20 { get; set; }
        public decimal? Ema50 { get; set; }
        public decimal? Ema100 { get; set; }
        public decimal? Ema200 { get; set; }
        public decimal? Rsi14 { get; set; }
        public decimal? Atr14 { get; set; }
        public MacdPoint Macd { get; set; }
    }

    /// <summary>
    /// Interface for deterministic, stateless technical indicator calculation.
    /// </summary>
    public interface ITechnicalIndicatorEngine
    {
        IReadOnlyList<IndicatorPoint> ComputeEma(IEnumerable<CanonicalCandle> candles, int period);
        IReadOnlyList<IndicatorPoint> ComputeRsi(IEnumerable<CanonicalCandle> candles, int period = 14);
        MacdResult ComputeMacd(IEnumerable<CanonicalCandle> candles, int fastPeriod = 12, int slowPeriod = 26, int signalPeriod = 9);
        IReadOnlyList<IndicatorPoint> ComputeAtr(IEnumerable<CanonicalCandle> candles, int period = 14);
        IndicatorSnapshot ComputeLatestSnapshot(IEnumerable<CanonicalCandle> candles);
    }

    /// <summary>
    /// Production-grade deterministic C# Technical Indicator Engine for MyTradeLab.
    /// Ported directly from verified mathematical formulations with strict zero-lookahead,
    /// full input validation, and exact numerical reproduction guarantees.
    /// </summary>
    public class TechnicalIndicatorEngine : ITechnicalIndicatorEngine
    {
        private static readonly Lazy<TechnicalIndicatorEngine> _instance =
            new Lazy<TechnicalIndicatorEngine>(() => new TechnicalIndicatorEngine());

        public static TechnicalIndicatorEngine Instance => _instance.Value;

        // =========================================================================
        // 1. CANDLE VALIDATION & SANITIZATION GATE
        // =========================================================================

        /// <summary>
        /// Validates candle sequence for strict chronological ordering, positive prices,
        /// and valid OHLC bounds. Rejects duplicate timestamps and negative volumes.
        /// </summary>
        public static List<CanonicalCandle> ValidateAndOrderCandles(IEnumerable<CanonicalCandle> candles)
        {
            if (candles == null)
            {
                throw new ArgumentNullException(nameof(candles), "Candle sequence cannot be null.");
            }

            var list = candles as List<CanonicalCandle> ?? candles.ToList();
            if (list.Count == 0) return list;

            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                if (c == null)
                {
                    throw new ArgumentException($"Candle at index {i} is null.", nameof(candles));
                }

                if (c.Open <= 0m || c.High <= 0m || c.Low <= 0m || c.Close <= 0m)
                {
                    throw new ArgumentException($"Non-positive price detected at index {i} (Timestamp: {c.TimestampUtc}, O:{c.Open}, H:{c.High}, L:{c.Low}, C:{c.Close}). Prices must be strictly positive.", nameof(candles));
                }

                if (c.Low > c.High)
                {
                    throw new ArgumentException($"Invalid OHLC bounds at index {i} (Timestamp: {c.TimestampUtc}): Low ({c.Low}) > High ({c.High}).", nameof(candles));
                }

                if (c.Open > c.High || c.Close > c.High)
                {
                    throw new ArgumentException($"Invalid OHLC bounds at index {i} (Timestamp: {c.TimestampUtc}): Open/Close exceeds High ({c.High}).", nameof(candles));
                }

                if (c.Open < c.Low || c.Close < c.Low)
                {
                    throw new ArgumentException($"Invalid OHLC bounds at index {i} (Timestamp: {c.TimestampUtc}): Open/Close below Low ({c.Low}).", nameof(candles));
                }

                if (c.Volume < 0m)
                {
                    throw new ArgumentException($"Negative volume detected at index {i} (Timestamp: {c.TimestampUtc}): {c.Volume}.", nameof(candles));
                }

                if (i > 0)
                {
                    var prev = list[i - 1];
                    if (c.TimestampUtc < prev.TimestampUtc)
                    {
                        throw new ArgumentException($"Out-of-order candle sequence detected: Candle at index {i} ({c.TimestampUtc}) is earlier than index {i - 1} ({prev.TimestampUtc}). Candles must be strictly chronological.", nameof(candles));
                    }
                    if (c.TimestampUtc == prev.TimestampUtc)
                    {
                        throw new ArgumentException($"Duplicate candle timestamp detected at index {i} ({c.TimestampUtc}). Duplicate timestamps are prohibited.", nameof(candles));
                    }
                }
            }

            return list;
        }

        // =========================================================================
        // 2. EXPONENTIAL MOVING AVERAGE (EMA)
        // =========================================================================

        /// <summary>
        /// Computes Exponential Moving Average (EMA) over Close prices.
        /// Multiplier: k = 2 / (period + 1)
        /// Initial seed: Simple Moving Average (SMA) of the first 'period' bars.
        /// Iteration: EMA[i] = Close[i] * k + EMA[i-1] * (1 - k)
        /// Returns empty list if history is strictly less than 'period'.
        /// </summary>
        public IReadOnlyList<IndicatorPoint> ComputeEma(IEnumerable<CanonicalCandle> candles, int period)
        {
            if (period < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(period), "EMA period must be at least 1.");
            }

            var validCandles = ValidateAndOrderCandles(candles);
            if (validCandles.Count < period)
            {
                return new List<IndicatorPoint>().AsReadOnly();
            }

            decimal k = 2.0m / (period + 1.0m);
            var results = new List<IndicatorPoint>(validCandles.Count - period + 1);

            // Initial SMA seed
            decimal sum = 0m;
            for (int i = 0; i < period; i++)
            {
                sum += validCandles[i].Close;
            }
            decimal prevEma = sum / period;
            results.Add(new IndicatorPoint(validCandles[period - 1].TimestampUtc, prevEma));

            // Exponential smoothing
            for (int i = period; i < validCandles.Count; i++)
            {
                decimal currentEma = (validCandles[i].Close * k) + (prevEma * (1.0m - k));
                results.Add(new IndicatorPoint(validCandles[i].TimestampUtc, currentEma));
                prevEma = currentEma;
            }

            return results.AsReadOnly();
        }

        /// <summary>
        /// Raw decimal series overload for EMA calculation (e.g. for Signal Line of MACD).
        /// </summary>
        public IReadOnlyList<IndicatorPoint> ComputeEmaRaw(IReadOnlyList<decimal> values, IReadOnlyList<long> timestamps, int period)
        {
            if (period < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(period), "EMA period must be at least 1.");
            }
            if (values == null || timestamps == null || values.Count != timestamps.Count)
            {
                throw new ArgumentException("Values and timestamps must be non-null and of equal length.");
            }
            if (values.Count < period)
            {
                return new List<IndicatorPoint>().AsReadOnly();
            }

            decimal k = 2.0m / (period + 1.0m);
            var results = new List<IndicatorPoint>(values.Count - period + 1);

            decimal sum = 0m;
            for (int i = 0; i < period; i++)
            {
                sum += values[i];
            }
            decimal prevEma = sum / period;
            results.Add(new IndicatorPoint(timestamps[period - 1], prevEma));

            for (int i = period; i < values.Count; i++)
            {
                decimal currentEma = (values[i] * k) + (prevEma * (1.0m - k));
                results.Add(new IndicatorPoint(timestamps[i], currentEma));
                prevEma = currentEma;
            }

            return results.AsReadOnly();
        }

        // =========================================================================
        // 3. RELATIVE STRENGTH INDEX (RSI - WILDER'S SMOOTHING)
        // =========================================================================

        /// <summary>
        /// Computes Relative Strength Index (RSI) using J. Welles Wilder's modified moving average smoothing.
        /// Initial seed (at bar 'period'):
        ///   AvgGain = Sum(Gains, 1..period) / period
        ///   AvgLoss = Sum(Losses, 1..period) / period
        /// Subsequent smoothing:
        ///   AvgGain[i] = (AvgGain[i-1] * (period - 1) + CurrentGain) / period
        ///   AvgLoss[i] = (AvgLoss[i-1] * (period - 1) + CurrentLoss) / period
        /// Flat-price condition (Zero Gain & Zero Loss) yields neutral 50.0m.
        /// Zero Loss with Positive Gain yields 100.0m.
        /// Returns empty list if candles.Count &lt;= period.
        /// </summary>
        public IReadOnlyList<IndicatorPoint> ComputeRsi(IEnumerable<CanonicalCandle> candles, int period = 14)
        {
            if (period < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(period), "RSI period must be at least 1.");
            }

            var validCandles = ValidateAndOrderCandles(candles);
            if (validCandles.Count <= period)
            {
                return new List<IndicatorPoint>().AsReadOnly();
            }

            var results = new List<IndicatorPoint>(validCandles.Count - period);
            decimal gains = 0m;
            decimal losses = 0m;

            // First period changes (bars 1 to period)
            for (int i = 1; i <= period; i++)
            {
                decimal change = validCandles[i].Close - validCandles[i - 1].Close;
                if (change > 0m) gains += change;
                else if (change < 0m) losses += Math.Abs(change);
            }

            decimal avgGain = gains / period;
            decimal avgLoss = losses / period;

            decimal rsi;
            if (avgLoss == 0m)
            {
                rsi = (avgGain == 0m) ? 50.0m : 100.0m;
            }
            else
            {
                decimal rs = avgGain / avgLoss;
                rsi = 100.0m - (100.0m / (1.0m + rs));
            }
            results.Add(new IndicatorPoint(validCandles[period].TimestampUtc, rsi));

            // Subsequent periods via Wilder's Smoothing
            for (int i = period + 1; i < validCandles.Count; i++)
            {
                decimal change = validCandles[i].Close - validCandles[i - 1].Close;
                decimal currentGain = change > 0m ? change : 0m;
                decimal currentLoss = change < 0m ? Math.Abs(change) : 0m;

                avgGain = ((avgGain * (period - 1)) + currentGain) / period;
                avgLoss = ((avgLoss * (period - 1)) + currentLoss) / period;

                if (avgLoss == 0m)
                {
                    rsi = (avgGain == 0m) ? 50.0m : 100.0m;
                }
                else
                {
                    decimal rs = avgGain / avgLoss;
                    rsi = 100.0m - (100.0m / (1.0m + rs));
                }

                results.Add(new IndicatorPoint(validCandles[i].TimestampUtc, rsi));
            }

            return results.AsReadOnly();
        }

        // =========================================================================
        // 4. MOVING AVERAGE CONVERGENCE DIVERGENCE (MACD)
        // =========================================================================

        /// <summary>
        /// Computes Moving Average Convergence Divergence (MACD).
        /// Fast EMA (default 12), Slow EMA (default 26), Signal EMA (default 9).
        /// MACD Line = Fast EMA - Slow EMA
        /// Signal Line = EMA(SignalPeriod) of MACD Line
        /// Histogram = MACD Line - Signal Line
        /// Warm-up requirement: At least slowPeriod + signalPeriod - 1 candles.
        /// </summary>
        public MacdResult ComputeMacd(
            IEnumerable<CanonicalCandle> candles, 
            int fastPeriod = 12, 
            int slowPeriod = 26, 
            int signalPeriod = 9)
        {
            if (fastPeriod < 1) throw new ArgumentOutOfRangeException(nameof(fastPeriod), "Fast period must be at least 1.");
            if (slowPeriod <= fastPeriod) throw new ArgumentOutOfRangeException(nameof(slowPeriod), "Slow period must be greater than fast period.");
            if (signalPeriod < 1) throw new ArgumentOutOfRangeException(nameof(signalPeriod), "Signal period must be at least 1.");

            var validCandles = ValidateAndOrderCandles(candles);
            int minRequired = slowPeriod + signalPeriod - 1;
            if (validCandles.Count < minRequired)
            {
                return MacdResult.Empty;
            }

            var fastEma = ComputeEma(validCandles, fastPeriod);
            var slowEma = ComputeEma(validCandles, slowPeriod);

            // Fast EMA dictionary for fast O(1) alignment
            var fastMap = fastEma.ToDictionary(p => p.TimestampUtc, p => p.Value);

            // Compute MACD Line for timestamps where Slow EMA is defined
            var macdLineValues = new List<decimal>(slowEma.Count);
            var macdTimestamps = new List<long>(slowEma.Count);

            foreach (var s in slowEma)
            {
                if (fastMap.TryGetValue(s.TimestampUtc, out decimal fVal))
                {
                    macdLineValues.Add(fVal - s.Value);
                    macdTimestamps.Add(s.TimestampUtc);
                }
            }

            if (macdLineValues.Count < signalPeriod)
            {
                return MacdResult.Empty;
            }

            // Signal Line is EMA of MACD Line over signalPeriod
            var signalPoints = ComputeEmaRaw(macdLineValues, macdTimestamps, signalPeriod);
            var signalMap = signalPoints.ToDictionary(p => p.TimestampUtc, p => p.Value);

            // Synthesize points where both MACD and Signal are defined
            var points = new List<MacdPoint>(signalPoints.Count);
            for (int i = 0; i < macdTimestamps.Count; i++)
            {
                long ts = macdTimestamps[i];
                if (signalMap.TryGetValue(ts, out decimal sigVal))
                {
                    decimal macdVal = macdLineValues[i];
                    decimal hist = macdVal - sigVal;
                    points.Add(new MacdPoint(ts, macdVal, sigVal, hist));
                }
            }

            return new MacdResult(points.AsReadOnly());
        }

        // =========================================================================
        // 5. AVERAGE TRUE RANGE (ATR - WILDER'S METHOD)
        // =========================================================================

        /// <summary>
        /// Computes Average True Range (ATR) using J. Welles Wilder's smoothing.
        /// True Range (TR):
        ///   TR_0 = High_0 - Low_0
        ///   TR_i = Max(High_i - Low_i, |High_i - Close_(i-1)|, |Low_i - Close_(i-1)|)
        /// Initial seed (at bar 'period - 1'):
        ///   ATR = Sum(TR, 0..period-1) / period
        /// Subsequent smoothing:
        ///   ATR_i = (ATR_(i-1) * (period - 1) + TR_i) / period
        /// Returns empty list if history is strictly less than 'period'.
        /// </summary>
        public IReadOnlyList<IndicatorPoint> ComputeAtr(IEnumerable<CanonicalCandle> candles, int period = 14)
        {
            if (period < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(period), "ATR period must be at least 1.");
            }

            var validCandles = ValidateAndOrderCandles(candles);
            if (validCandles.Count < period)
            {
                return new List<IndicatorPoint>().AsReadOnly();
            }

            // 1. Compute True Range for every bar
            var trValues = new decimal[validCandles.Count];
            trValues[0] = validCandles[0].High - validCandles[0].Low;

            for (int i = 1; i < validCandles.Count; i++)
            {
                decimal hl = validCandles[i].High - validCandles[i].Low;
                decimal hpc = Math.Abs(validCandles[i].High - validCandles[i - 1].Close);
                decimal lpc = Math.Abs(validCandles[i].Low - validCandles[i - 1].Close);
                trValues[i] = Math.Max(hl, Math.Max(hpc, lpc));
            }

            var results = new List<IndicatorPoint>(validCandles.Count - period + 1);

            // 2. Initial seed (SMA of first 'period' TR values)
            decimal sumTr = 0m;
            for (int i = 0; i < period; i++)
            {
                sumTr += trValues[i];
            }
            decimal prevAtr = sumTr / period;
            results.Add(new IndicatorPoint(validCandles[period - 1].TimestampUtc, prevAtr));

            // 3. Wilder's Smoothing
            for (int i = period; i < validCandles.Count; i++)
            {
                decimal currentAtr = ((prevAtr * (period - 1)) + trValues[i]) / period;
                results.Add(new IndicatorPoint(validCandles[i].TimestampUtc, currentAtr));
                prevAtr = currentAtr;
            }

            return results.AsReadOnly();
        }

        // =========================================================================
        // 6. LATEST SNAPSHOT SYNTHESIS
        // =========================================================================

        /// <summary>
        /// Computes a point-in-time snapshot of EMA(9, 20, 50, 100, 200), RSI(14), MACD(12,26,9),
        /// and ATR(14) for the most recent completed bar in the sequence.
        /// Unfulfilled indicators (due to insufficient history) are explicitly set to null.
        /// </summary>
        public IndicatorSnapshot ComputeLatestSnapshot(IEnumerable<CanonicalCandle> candles)
        {
            var validCandles = ValidateAndOrderCandles(candles);
            if (validCandles.Count == 0)
            {
                return new IndicatorSnapshot();
            }

            long latestTs = validCandles.Last().TimestampUtc;

            var ema9 = ComputeEma(validCandles, 9).LastOrDefault();
            var ema20 = ComputeEma(validCandles, 20).LastOrDefault();
            var ema50 = ComputeEma(validCandles, 50).LastOrDefault();
            var ema100 = ComputeEma(validCandles, 100).LastOrDefault();
            var ema200 = ComputeEma(validCandles, 200).LastOrDefault();
            var rsi14 = ComputeRsi(validCandles, 14).LastOrDefault();
            var atr14 = ComputeAtr(validCandles, 14).LastOrDefault();
            var macd = ComputeMacd(validCandles, 12, 26, 9).Points.LastOrDefault();

            return new IndicatorSnapshot
            {
                TimestampUtc = latestTs,
                Ema9 = ema9?.TimestampUtc == latestTs ? (decimal?)ema9.Value : null,
                Ema20 = ema20?.TimestampUtc == latestTs ? (decimal?)ema20.Value : null,
                Ema50 = ema50?.TimestampUtc == latestTs ? (decimal?)ema50.Value : null,
                Ema100 = ema100?.TimestampUtc == latestTs ? (decimal?)ema100.Value : null,
                Ema200 = ema200?.TimestampUtc == latestTs ? (decimal?)ema200.Value : null,
                Rsi14 = rsi14?.TimestampUtc == latestTs ? (decimal?)rsi14.Value : null,
                Atr14 = atr14?.TimestampUtc == latestTs ? (decimal?)atr14.Value : null,
                Macd = macd?.TimestampUtc == latestTs ? macd : null
            };
        }
    }
}
