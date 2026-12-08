using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace ProjectAPI.Models.MarketData
{
    public class InstrumentSpecification
    {
        [JsonProperty("symbol")]
        public string Symbol { get; set; }

        [JsonProperty("rawSymbol")]
        public string RawSymbol { get; set; }

        [JsonProperty("digits")]
        public int Digits { get; set; }

        [JsonProperty("pointSize")]
        public decimal PointSize { get; set; }

        [JsonProperty("tickSize")]
        public decimal TickSize { get; set; }

        [JsonProperty("tickValue")]
        public decimal? TickValue { get; set; }

        [JsonProperty("contractSize")]
        public decimal ContractSize { get; set; }

        [JsonProperty("spread")]
        public decimal? Spread { get; set; }

        [JsonProperty("isTradeEnabled")]
        public bool IsTradeEnabled { get; set; } = true;

        [JsonProperty("tradeMode")]
        public int TradeMode { get; set; } = 4; // 0=disabled, 1=long only, 2=short only, 3=close only, 4=full

        [JsonProperty("volumeMin")]
        public decimal VolumeMin { get; set; } = 0.01m;

        [JsonProperty("volumeMax")]
        public decimal VolumeMax { get; set; } = 100.0m;

        [JsonProperty("volumeStep")]
        public decimal VolumeStep { get; set; } = 0.01m;

        [JsonProperty("supportedTimeframes")]
        public List<string> SupportedTimeframes { get; set; } = new List<string> { "M1", "M5", "M15", "M30", "H1", "H4", "D1", "W1" };

        [JsonProperty("hasVerifiedHistoricalBars")]
        public bool HasVerifiedHistoricalBars { get; set; }

        [JsonProperty("verifiedBarCount")]
        public int VerifiedBarCount { get; set; }

        [JsonProperty("firstBarUtc")]
        public long? FirstBarUtc { get; set; }

        [JsonProperty("lastBarUtc")]
        public long? LastBarUtc { get; set; }

        [JsonProperty("provenance")]
        public DataProvenance Provenance { get; set; } = DataProvenance.BrokerHistorical;

        [JsonProperty("lastUpdatedUtc")]
        public DateTime LastUpdatedUtc { get; set; } = DateTime.UtcNow;
    }
}
