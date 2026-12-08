using System;
using Newtonsoft.Json;

namespace ProjectAPI.Models.MarketData
{
    public class CanonicalCandle
    {
        [JsonProperty("symbol")]
        public string Symbol { get; set; }

        [JsonProperty("timeframe")]
        public string Timeframe { get; set; }

        [JsonProperty("timestampUtc")]
        public long TimestampUtc { get; set; }

        [JsonProperty("isoTimestampUtc")]
        public DateTime IsoTimestampUtc => DateTimeOffset.FromUnixTimeSeconds(TimestampUtc).UtcDateTime;

        [JsonProperty("open")]
        public decimal Open { get; set; }

        [JsonProperty("high")]
        public decimal High { get; set; }

        [JsonProperty("low")]
        public decimal Low { get; set; }

        [JsonProperty("close")]
        public decimal Close { get; set; }

        [JsonProperty("volume")]
        public decimal Volume { get; set; }

        [JsonProperty("spread")]
        public decimal? Spread { get; set; }

        [JsonProperty("isCompleted")]
        public bool IsCompleted { get; set; } = true;

        [JsonProperty("provenance")]
        public DataProvenance Provenance { get; set; } = DataProvenance.Unknown;

        [JsonProperty("sourceMetadata")]
        public string SourceMetadata { get; set; }
    }
}
