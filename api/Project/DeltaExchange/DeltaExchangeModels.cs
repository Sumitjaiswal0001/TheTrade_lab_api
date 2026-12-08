using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Project.DeltaExchange
{
    public class FlexibleStringConverter : JsonConverter
    {
        public override bool CanConvert(Type objectType) => true;

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return null;
            return reader.Value?.ToString();
        }

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            if (value == null)
            {
                writer.WriteNull();
            }
            else
            {
                writer.WriteValue(value.ToString());
            }
        }
    }

    public class FlexibleNullableDecimalConverter : JsonConverter
    {
        public override bool CanConvert(Type objectType) => objectType == typeof(decimal?) || objectType == typeof(decimal);

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return null;
            if (reader.TokenType == JsonToken.Integer || reader.TokenType == JsonToken.Float)
            {
                return Convert.ToDecimal(reader.Value, System.Globalization.CultureInfo.InvariantCulture);
            }
            var str = reader.Value?.ToString();
            if (string.IsNullOrWhiteSpace(str)) return null;
            if (decimal.TryParse(str.Trim(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
            return null;
        }

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            if (value == null) writer.WriteNull();
            else writer.WriteValue((decimal)value);
        }
    }

    public class FlexibleDecimalConverter : JsonConverter
    {
        public override bool CanConvert(Type objectType) => objectType == typeof(decimal);

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return 0m;
            if (reader.TokenType == JsonToken.Integer || reader.TokenType == JsonToken.Float)
            {
                return Convert.ToDecimal(reader.Value, System.Globalization.CultureInfo.InvariantCulture);
            }
            var str = reader.Value?.ToString();
            if (string.IsNullOrWhiteSpace(str)) return 0m;
            if (decimal.TryParse(str.Trim(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
            return 0m;
        }

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            writer.WriteValue(value != null ? (decimal)value : 0m);
        }
    }

    public class DeltaApiResponse<T>
    {
        [JsonProperty("success")]
        public bool Success { get; set; }

        [JsonProperty("result")]
        public T Result { get; set; }

        [JsonProperty("error")]
        public DeltaApiError Error { get; set; }

        [JsonProperty("meta")]
        public DeltaMeta Meta { get; set; }
    }

    public class DeltaMeta
    {
        [JsonProperty("after")]
        public string After { get; set; }

        [JsonProperty("before")]
        public string Before { get; set; }
    }

    public class DeltaApiError
    {
        [JsonProperty("code")]
        public string Code { get; set; }

        [JsonProperty("message")]
        public string Message { get; set; }

        [JsonProperty("context")]
        public object Context { get; set; }
    }

    public class DeltaProfile
    {
        [JsonProperty("id")]
        [JsonConverter(typeof(FlexibleStringConverter))]
        public string Id { get; set; }

        [JsonProperty("email")]
        public string Email { get; set; }

        [JsonProperty("username")]
        public string Username { get; set; }

        [JsonProperty("country")]
        public string Country { get; set; }

        [JsonProperty("maker_fee_rate")]
        public decimal? MakerFeeRate { get; set; }

        [JsonProperty("taker_fee_rate")]
        public decimal? TakerFeeRate { get; set; }
    }

    public class DeltaWalletBalance
    {
        [JsonProperty("asset_id")]
        [JsonConverter(typeof(FlexibleStringConverter))]
        public string AssetId { get; set; }

        [JsonProperty("asset_symbol")]
        public string AssetSymbol { get; set; }

        [JsonProperty("balance")]
        public decimal Balance { get; set; }

        [JsonProperty("available_balance")]
        public decimal AvailableBalance { get; set; }

        [JsonProperty("order_margin")]
        public decimal OrderMargin { get; set; }

        [JsonProperty("position_margin")]
        public decimal PositionMargin { get; set; }

        [JsonProperty("pending_bonus")]
        public decimal? PendingBonus { get; set; }
    }

    public class DeltaPosition
    {
        [JsonProperty("id")]
        [JsonConverter(typeof(FlexibleStringConverter))]
        public string Id { get; set; }

        [JsonProperty("product_id")]
        [JsonConverter(typeof(FlexibleStringConverter))]
        public string ProductId { get; set; }

        [JsonProperty("product_symbol")]
        public string ProductSymbol { get; set; }

        [JsonProperty("symbol")]
        private string SymbolFallback
        {
            set
            {
                if (string.IsNullOrWhiteSpace(ProductSymbol) && !string.IsNullOrWhiteSpace(value))
                {
                    ProductSymbol = value;
                }
            }
        }

        [JsonProperty("size")]
        [JsonConverter(typeof(FlexibleDecimalConverter))]
        public decimal Size { get; set; }

        [JsonProperty("entry_price")]
        [JsonConverter(typeof(FlexibleDecimalConverter))]
        public decimal EntryPrice { get; set; }

        [JsonProperty("mark_price")]
        [JsonConverter(typeof(FlexibleDecimalConverter))]
        public decimal MarkPrice { get; set; }

        [JsonProperty("liquidation_price")]
        [JsonConverter(typeof(FlexibleNullableDecimalConverter))]
        public decimal? LiquidationPrice { get; set; }

        [JsonProperty("margin")]
        [JsonConverter(typeof(FlexibleDecimalConverter))]
        public decimal Margin { get; set; }

        [JsonProperty("unrealized_pnl")]
        [JsonConverter(typeof(FlexibleDecimalConverter))]
        public decimal UnrealizedPnl { get; set; }

        [JsonProperty("realized_pnl")]
        [JsonConverter(typeof(FlexibleDecimalConverter))]
        public decimal RealizedPnl { get; set; }

        [JsonProperty("auto_topup")]
        public bool? AutoTopup { get; set; }

        [JsonProperty("leverage")]
        [JsonConverter(typeof(FlexibleNullableDecimalConverter))]
        public decimal? Leverage { get; set; }
    }

    public class DeltaOrder
    {
        [JsonProperty("id")]
        [JsonConverter(typeof(FlexibleStringConverter))]
        public string Id { get; set; }

        [JsonProperty("product_id")]
        [JsonConverter(typeof(FlexibleStringConverter))]
        public string ProductId { get; set; }

        [JsonProperty("product_symbol")]
        public string ProductSymbol { get; set; }

        [JsonProperty("state")]
        public string State { get; set; } // open, closed, cancelled

        [JsonProperty("order_type")]
        public string OrderType { get; set; } // limit_order, market_order

        [JsonProperty("side")]
        public string Side { get; set; } // buy, sell

        [JsonProperty("size")]
        public decimal Size { get; set; }

        [JsonProperty("limit_price")]
        [JsonConverter(typeof(FlexibleNullableDecimalConverter))]
        public decimal? LimitPrice { get; set; }

        [JsonProperty("stop_price")]
        [JsonConverter(typeof(FlexibleNullableDecimalConverter))]
        public decimal? StopPrice { get; set; }

        [JsonProperty("stop_order_type")]
        public string StopOrderType { get; set; } // stop_loss_order, take_profit_order

        [JsonProperty("reduce_only")]
        public bool? ReduceOnly { get; set; }

        [JsonProperty("bracket_stop_loss_price")]
        [JsonConverter(typeof(FlexibleNullableDecimalConverter))]
        public decimal? BracketStopLossPrice { get; set; }

        [JsonProperty("bracket_stop_loss_limit_price")]
        [JsonConverter(typeof(FlexibleNullableDecimalConverter))]
        public decimal? BracketStopLossLimitPrice { get; set; }

        [JsonProperty("bracket_take_profit_price")]
        [JsonConverter(typeof(FlexibleNullableDecimalConverter))]
        public decimal? BracketTakeProfitPrice { get; set; }

        [JsonProperty("bracket_take_profit_limit_price")]
        [JsonConverter(typeof(FlexibleNullableDecimalConverter))]
        public decimal? BracketTakeProfitLimitPrice { get; set; }

        [JsonProperty("bracket_order")]
        public bool? BracketOrder { get; set; }

        [JsonProperty("paid_commission")]
        [JsonConverter(typeof(FlexibleNullableDecimalConverter))]
        public decimal? PaidCommission { get; set; }

        [JsonProperty("unfilled_size")]
        public decimal UnfilledSize { get; set; }

        [JsonProperty("average_fill_price")]
        [JsonConverter(typeof(FlexibleNullableDecimalConverter))]
        public decimal? AverageFillPrice { get; set; }

        [JsonProperty("created_at")]
        public string CreatedAt { get; set; }

        [JsonProperty("updated_at")]
        public string UpdatedAt { get; set; }
    }

    public class DeltaFill
    {
        [JsonProperty("id")]
        [JsonConverter(typeof(FlexibleStringConverter))]
        public string Id { get; set; }

        [JsonProperty("order_id")]
        [JsonConverter(typeof(FlexibleStringConverter))]
        public string OrderId { get; set; }

        [JsonProperty("product_id")]
        [JsonConverter(typeof(FlexibleStringConverter))]
        public string ProductId { get; set; }

        [JsonProperty("product_symbol")]
        public string ProductSymbol { get; set; }

        [JsonProperty("side")]
        public string Side { get; set; } // buy, sell

        [JsonProperty("size")]
        public decimal Size { get; set; }

        [JsonProperty("price")]
        public decimal Price { get; set; }

        [JsonProperty("fee")]
        public decimal Fee { get; set; }

        [JsonProperty("commission")]
        public decimal? Commission { get; set; }

        [JsonProperty("fee_currency")]
        public string FeeCurrency { get; set; }

        [JsonProperty("realized_pnl")]
        public decimal RealizedPnl { get; set; }

        [JsonProperty("role")]
        public string Role { get; set; } // maker, taker

        [JsonProperty("created_at")]
        public string CreatedAt { get; set; }

        [JsonIgnore]
        public DateTime ExecutionTimeUtc
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(CreatedAt))
                {
                    if (DateTime.TryParse(CreatedAt, System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var dt))
                    {
                        return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
                    }
                    if (long.TryParse(CreatedAt.Trim(), out var epoch) && epoch > 0)
                    {
                        if (epoch > 1000000000000000L) // microseconds
                            return DateTimeOffset.FromUnixTimeMilliseconds(epoch / 1000).UtcDateTime;
                        if (epoch > 100000000000L) // milliseconds
                            return DateTimeOffset.FromUnixTimeMilliseconds(epoch).UtcDateTime;
                        return DateTimeOffset.FromUnixTimeSeconds(epoch).UtcDateTime;
                    }
                }
                return DateTime.UtcNow;
            }
        }
    }

    public class DeltaProduct
    {
        [JsonProperty("id")]
        [JsonConverter(typeof(FlexibleStringConverter))]
        public string Id { get; set; }

        [JsonProperty("symbol")]
        public string Symbol { get; set; }

        [JsonProperty("description")]
        public string Description { get; set; }

        [JsonProperty("contract_type")]
        public string ContractType { get; set; } // perpetual_futures, futures, move_options, options

        [JsonProperty("tick_size")]
        public decimal TickSize { get; set; }

        [JsonProperty("contract_value")]
        public decimal ContractValue { get; set; }

        [JsonProperty("quoting_asset")]
        public DeltaAsset QuotingAsset { get; set; }

        [JsonProperty("settling_asset")]
        public DeltaAsset SettlingAsset { get; set; }
    }

    public class DeltaAsset
    {
        [JsonProperty("id")]
        [JsonConverter(typeof(FlexibleStringConverter))]
        public string Id { get; set; }

        [JsonProperty("symbol")]
        public string Symbol { get; set; }

        [JsonProperty("precision")]
        public int Precision { get; set; }
    }

    public class DeltaTicker
    {
        [JsonProperty("symbol")]
        public string Symbol { get; set; }

        [JsonProperty("mark_price")]
        public decimal? MarkPrice { get; set; }

        [JsonProperty("spot_price")]
        public decimal? SpotPrice { get; set; }

        [JsonProperty("close")]
        public decimal? Close { get; set; }

        [JsonProperty("open")]
        public decimal? Open { get; set; }

        [JsonProperty("high")]
        public decimal? High { get; set; }

        [JsonProperty("low")]
        public decimal? Low { get; set; }

        [JsonProperty("volume")]
        public decimal? Volume { get; set; }

        [JsonProperty("turnover")]
        public decimal? Turnover { get; set; }

        [JsonProperty("funding_rate")]
        public decimal? FundingRate { get; set; }

        [JsonProperty("predicted_funding_rate")]
        public decimal? PredictedFundingRate { get; set; }

        [JsonProperty("timestamp")]
        public long? Timestamp { get; set; }
    }

    public class DeltaL2OrderBook
    {
        [JsonProperty("symbol")]
        public string Symbol { get; set; }

        [JsonProperty("buy")]
        public List<DeltaBookLevel> Bids { get; set; }

        [JsonProperty("sell")]
        public List<DeltaBookLevel> Asks { get; set; }
    }

    public class DeltaBookLevel
    {
        [JsonProperty("price")]
        public decimal Price { get; set; }

        [JsonProperty("size")]
        public decimal Size { get; set; }
    }
}
