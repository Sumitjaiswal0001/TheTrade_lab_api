using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using ProjectAPI.Models.MarketData;

namespace ProjectAPI.Services.MarketData
{
    public class CandleQualityReport
    {
        [JsonProperty("totalAnalyzed")]
        public int TotalAnalyzed { get; set; }

        [JsonProperty("validBarsCount")]
        public int ValidBarsCount { get; set; }

        [JsonProperty("rejectedSyntheticCount")]
        public int RejectedSyntheticCount { get; set; }

        [JsonProperty("rejectedUnknownCount")]
        public int RejectedUnknownCount { get; set; }

        [JsonProperty("rejectedInvalidOhlcCount")]
        public int RejectedInvalidOhlcCount { get; set; }

        [JsonProperty("duplicateBarsCount")]
        public int DuplicateBarsCount { get; set; }

        [JsonProperty("outOfOrderCount")]
        public int OutOfOrderCount { get; set; }

        [JsonProperty("hasChronologicalInversion")]
        public bool HasChronologicalInversion { get; set; }

        [JsonProperty("isValidSeries")]
        public bool IsValidSeries => ValidBarsCount > 0 && RejectedSyntheticCount == 0 && RejectedUnknownCount == 0 && RejectedInvalidOhlcCount == 0;

        [JsonProperty("errorDetails")]
        public List<string> ErrorDetails { get; set; } = new List<string>();
    }

    public static class CandleQualityValidator
    {
        /// <summary>
        /// Maximum permitted clock skew (in seconds) into the future for incoming live bars.
        /// </summary>
        public const long MaxClockSkewSeconds = 300;

        /// <summary>
        /// Determines whether a candle's provenance is permitted into quantitative & AI analytical pipelines.
        /// Strict Invariant: SyntheticBrownian and Unknown data MUST be excluded.
        /// </summary>
        public static bool IsPermittedForAnalysis(DataProvenance provenance)
        {
            switch (provenance)
            {
                case DataProvenance.BrokerHistorical:
                case DataProvenance.BrokerLive:
                case DataProvenance.UserImported:
                    return true;

                case DataProvenance.SyntheticBrownian:
                case DataProvenance.Unknown:
                default:
                    return false;
            }
        }

        /// <summary>
        /// Sanitizes provenance at untrusted ingress boundaries (e.g. client HTTP payloads).
        /// External clients cannot self-certify candles as BrokerHistorical or BrokerLive;
        /// such unverified client payloads are sanitized to UserImported.
        /// SyntheticBrownian remains SyntheticBrownian so it gets rejected by analytical pipelines.
        /// </summary>
        public static void SanitizeClientIngestedProvenance(CanonicalCandle candle)
        {
            if (candle == null) return;
            if (candle.Provenance == DataProvenance.BrokerHistorical || candle.Provenance == DataProvenance.BrokerLive)
            {
                candle.Provenance = DataProvenance.UserImported;
                candle.SourceMetadata = string.IsNullOrWhiteSpace(candle.SourceMetadata) 
                    ? "Client-supplied (downgraded from unverified broker claim)" 
                    : candle.SourceMetadata + " [Client-supplied; downgraded from unverified broker claim]";
            }
        }

        /// <summary>
        /// Validates an individual candle for data integrity, provenance security, and OHLC bounds.
        /// </summary>
        public static bool ValidateCandle(CanonicalCandle candle, out string failureReason)
        {
            failureReason = null;

            if (candle == null)
            {
                failureReason = "Candle reference is null.";
                return false;
            }

            // 1. Data Provenance Verification (Security & Integrity Gate)
            // Supplementary check: If source metadata flags synthetic origin, force SyntheticBrownian
            if (!string.IsNullOrWhiteSpace(candle.SourceMetadata))
            {
                string metaLower = candle.SourceMetadata.ToLowerInvariant();
                if (metaLower.Contains("brownian") || metaLower.Contains("synthetic") || 
                    metaLower.Contains("random") || metaLower.Contains("mock") || metaLower.Contains("demo_fake"))
                {
                    candle.Provenance = DataProvenance.SyntheticBrownian;
                }
            }

            if (candle.Provenance == DataProvenance.SyntheticBrownian)
            {
                failureReason = "Synthetic Brownian candles are strictly prohibited from analytical, backtesting, and pattern discovery pipelines.";
                return false;
            }

            if (candle.Provenance == DataProvenance.Unknown)
            {
                failureReason = "Candle rejected: unknown or unverified data provenance.";
                return false;
            }

            // Note: Legitimate flat-price (zero-range) candles with zero or low volume during off-session 
            // or illiquid periods from genuine broker sources are permitted as valid OHLC, provided 
            // mathematical consistency holds (High >= Open/Close >= Low).

            // 2. Strict Positive Price Checks
            if (candle.Open <= 0m || candle.High <= 0m || candle.Low <= 0m || candle.Close <= 0m)
            {
                failureReason = $"Invalid non-positive OHLC prices (O:{candle.Open}, H:{candle.High}, L:{candle.Low}, C:{candle.Close}).";
                return false;
            }

            // 3. Mathematical OHLC Consistency Checks
            if (candle.High < candle.Low)
            {
                failureReason = $"High price ({candle.High}) cannot be strictly less than Low price ({candle.Low}).";
                return false;
            }

            if (candle.High < candle.Open || candle.High < candle.Close)
            {
                failureReason = $"High price ({candle.High}) must be greater than or equal to both Open ({candle.Open}) and Close ({candle.Close}).";
                return false;
            }

            if (candle.Low > candle.Open || candle.Low > candle.Close)
            {
                failureReason = $"Low price ({candle.Low}) must be less than or equal to both Open ({candle.Open}) and Close ({candle.Close}).";
                return false;
            }

            // 4. Timestamp Validation (UTC Epoch Seconds)
            if (candle.TimestampUtc <= 0)
            {
                failureReason = $"Invalid non-positive UTC epoch timestamp ({candle.TimestampUtc}).";
                return false;
            }

            long currentUtcSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (candle.TimestampUtc > currentUtcSec + MaxClockSkewSeconds)
            {
                failureReason = $"Timestamp ({candle.TimestampUtc}) is in the future beyond permitted clock skew ({MaxClockSkewSeconds}s). Current UTC: {currentUtcSec}.";
                return false;
            }

            // 5. Volume Validation
            if (candle.Volume < 0m)
            {
                failureReason = $"Volume cannot be negative ({candle.Volume}).";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Validates an entire candle series, checking for individual candle integrity,
        /// chronological ordering, duplicate timestamps, and data provenance.
        /// Returns a sanitized, deduplicated, chronologically sorted list of valid candles.
        /// </summary>
        public static List<CanonicalCandle> ValidateAndSanitizeSeries(
            IEnumerable<CanonicalCandle> series, 
            out CandleQualityReport report)
        {
            report = new CandleQualityReport();

            if (series == null)
            {
                report.ErrorDetails.Add("Input series is null.");
                return new List<CanonicalCandle>();
            }

            var inputList = series.ToList();
            report.TotalAnalyzed = inputList.Count;

            var validCandles = new List<CanonicalCandle>();
            var seenTimestamps = new Dictionary<long, CanonicalCandle>();
            long previousTimestamp = -1;

            foreach (var candle in inputList)
            {
                if (candle == null)
                {
                    report.RejectedInvalidOhlcCount++;
                    report.ErrorDetails.Add("Null candle item in series.");
                    continue;
                }

                // Check Provenance
                if (candle.Provenance == DataProvenance.SyntheticBrownian)
                {
                    report.RejectedSyntheticCount++;
                    report.ErrorDetails.Add($"Synthetic Brownian candle at {candle.TimestampUtc} rejected.");
                    continue;
                }

                if (candle.Provenance == DataProvenance.Unknown)
                {
                    report.RejectedUnknownCount++;
                    report.ErrorDetails.Add($"Unknown provenance candle at {candle.TimestampUtc} rejected.");
                    continue;
                }

                // Check Individual OHLC Integrity
                if (!ValidateCandle(candle, out string reason))
                {
                    report.RejectedInvalidOhlcCount++;
                    report.ErrorDetails.Add($"Bar at {candle.TimestampUtc} invalid: {reason}");
                    continue;
                }

                // Check Chronological Inversion
                if (previousTimestamp > 0 && candle.TimestampUtc < previousTimestamp)
                {
                    report.OutOfOrderCount++;
                    report.HasChronologicalInversion = true;
                }

                // Check Duplicate Timestamps
                if (seenTimestamps.ContainsKey(candle.TimestampUtc))
                {
                    report.DuplicateBarsCount++;
                    // If the existing bar was forming/provisional and the new bar is completed, upgrade to completed
                    var existing = seenTimestamps[candle.TimestampUtc];
                    if (!existing.IsCompleted && candle.IsCompleted)
                    {
                        validCandles.Remove(existing);
                        validCandles.Add(candle);
                        seenTimestamps[candle.TimestampUtc] = candle;
                    }
                    continue;
                }

                seenTimestamps.Add(candle.TimestampUtc, candle);
                previousTimestamp = candle.TimestampUtc;
                validCandles.Add(candle);
            }

            // Sort chronologically ascending
            validCandles = validCandles.OrderBy(c => c.TimestampUtc).ToList();
            report.ValidBarsCount = validCandles.Count;

            return validCandles;
        }
    }
}
