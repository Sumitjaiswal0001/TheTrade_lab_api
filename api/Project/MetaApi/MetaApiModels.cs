using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Project.MetaApi
{
    // Provisioning API Models
    public class MetaApiCreateAccountRequest
    {
        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("type")]
        public string Type { get; set; } = "cloud-g2";

        [JsonProperty("login")]
        public string Login { get; set; }

        [JsonProperty("password")]
        public string Password { get; set; }

        [JsonProperty("server")]
        public string Server { get; set; }

        [JsonProperty("platform")]
        public string Platform { get; set; } = "mt5";

        [JsonProperty("magic")]
        public int Magic { get; set; } = 0;

        [JsonProperty("region")]
        public string Region { get; set; } = "new-york";
    }

    public class MetaApiAccountResponse
    {
        [JsonProperty("_id")]
        public string Id { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("type")]
        public string Type { get; set; }

        [JsonProperty("login")]
        public string Login { get; set; }

        [JsonProperty("server")]
        public string Server { get; set; }

        [JsonProperty("platform")]
        public string Platform { get; set; }

        [JsonProperty("region")]
        public string Region { get; set; }

        [JsonProperty("state")]
        public string State { get; set; } // DRAFT, DEPLOYING, DEPLOYED, UNDEPLOYED, FAILED

        [JsonProperty("connectionStatus")]
        public string ConnectionStatus { get; set; } // CONNECTED, DISCONNECTED

        [JsonProperty("reliability")]
        public string Reliability { get; set; }
    }

    // Client API Models
    public class MetaApiAccountInformation
    {
        [JsonProperty("broker")]
        public string Broker { get; set; }

        [JsonProperty("currency")]
        public string Currency { get; set; }

        [JsonProperty("server")]
        public string Server { get; set; }

        [JsonProperty("balance")]
        public decimal Balance { get; set; }

        [JsonProperty("equity")]
        public decimal Equity { get; set; }

        [JsonProperty("margin")]
        public decimal Margin { get; set; }

        [JsonProperty("freeMargin")]
        public decimal FreeMargin { get; set; }

        [JsonProperty("leverage")]
        public int Leverage { get; set; }

        [JsonProperty("marginLevel")]
        public decimal? MarginLevel { get; set; }

        [JsonProperty("tradeAllowed")]
        public bool TradeAllowed { get; set; }

        [JsonProperty("investorMode")]
        public bool InvestorMode { get; set; }
    }

    public class MetaApiPositionDto
    {
        [JsonProperty("id")]
        public string Id { get; set; }

        [JsonProperty("type")]
        public string Type { get; set; } // POSITION_TYPE_BUY, POSITION_TYPE_SELL

        [JsonProperty("symbol")]
        public string Symbol { get; set; }

        [JsonProperty("magic")]
        public long? Magic { get; set; }

        [JsonProperty("time")]
        public DateTime Time { get; set; }

        [JsonProperty("updateTime")]
        public DateTime? UpdateTime { get; set; }

        [JsonProperty("openPrice")]
        public decimal OpenPrice { get; set; }

        [JsonProperty("currentPrice")]
        public decimal CurrentPrice { get; set; }

        [JsonProperty("volume")]
        public decimal Volume { get; set; }

        [JsonProperty("swap")]
        public decimal Swap { get; set; }

        [JsonProperty("profit")]
        public decimal Profit { get; set; }

        [JsonProperty("realizedProfit")]
        public decimal? RealizedProfit { get; set; }

        [JsonProperty("stopLoss")]
        public decimal? StopLoss { get; set; }

        [JsonProperty("takeProfit")]
        public decimal? TakeProfit { get; set; }

        [JsonProperty("comment")]
        public string Comment { get; set; }
    }

    public class MetaApiOrderDto
    {
        [JsonProperty("id")]
        public string Id { get; set; }

        [JsonProperty("type")]
        public string Type { get; set; } // ORDER_TYPE_BUY_LIMIT, etc.

        [JsonProperty("state")]
        public string State { get; set; }

        [JsonProperty("symbol")]
        public string Symbol { get; set; }

        [JsonProperty("magic")]
        public long? Magic { get; set; }

        [JsonProperty("time")]
        public DateTime Time { get; set; }

        [JsonProperty("doneTime")]
        public DateTime? DoneTime { get; set; }

        [JsonProperty("expirationTime")]
        public DateTime? ExpirationTime { get; set; }

        [JsonProperty("openPrice")]
        public decimal OpenPrice { get; set; }

        [JsonProperty("currentPrice")]
        public decimal? CurrentPrice { get; set; }

        [JsonProperty("volume")]
        public decimal Volume { get; set; }

        [JsonProperty("currentVolume")]
        public decimal CurrentVolume { get; set; }

        [JsonProperty("positionId")]
        public string PositionId { get; set; }

        [JsonProperty("stopLoss")]
        public decimal? StopLoss { get; set; }

        [JsonProperty("takeProfit")]
        public decimal? TakeProfit { get; set; }

        [JsonProperty("reason")]
        public string Reason { get; set; }

        [JsonProperty("comment")]
        public string Comment { get; set; }
    }

    public class MetaApiDealDto
    {
        [JsonProperty("id")]
        public string Id { get; set; }

        [JsonProperty("type")]
        public string Type { get; set; } // DEAL_TYPE_BUY, DEAL_TYPE_SELL, DEAL_TYPE_BALANCE, etc.

        [JsonProperty("entryType")]
        public string EntryType { get; set; } // DEAL_ENTRY_IN, DEAL_ENTRY_OUT, DEAL_ENTRY_INOUT, DEAL_ENTRY_OUT_BY

        [JsonProperty("symbol")]
        public string Symbol { get; set; }

        [JsonProperty("magic")]
        public long? Magic { get; set; }

        [JsonProperty("time")]
        public DateTime Time { get; set; }

        [JsonProperty("volume")]
        public decimal Volume { get; set; }

        [JsonProperty("price")]
        public decimal Price { get; set; }

        [JsonProperty("commission")]
        public decimal Commission { get; set; }

        [JsonProperty("swap")]
        public decimal Swap { get; set; }

        [JsonProperty("profit")]
        public decimal Profit { get; set; }

        [JsonProperty("fee")]
        public decimal? Fee { get; set; }

        [JsonProperty("positionId")]
        public string PositionId { get; set; }

        [JsonProperty("orderId")]
        public string OrderId { get; set; }

        [JsonProperty("comment")]
        public string Comment { get; set; }

        [JsonProperty("reason")]
        public string Reason { get; set; }
    }
}
