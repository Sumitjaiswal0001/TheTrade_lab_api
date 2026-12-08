using System;
using System.Threading.Tasks;
using Microsoft.AspNet.SignalR;
using Microsoft.AspNet.SignalR.Hubs;
using Newtonsoft.Json;

namespace ProjectAPI.Hubs
{
    public class CandleDto
    {
        [JsonProperty("symbol")]
        public string Symbol { get; set; }

        [JsonProperty("time")]
        public long Time { get; set; }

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
    }

    public class TickDto
    {
        [JsonProperty("symbol")]
        public string Symbol { get; set; }

        [JsonProperty("time")]
        public long Time { get; set; }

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

        [JsonProperty("bid")]
        public decimal Bid { get; set; }

        [JsonProperty("ask")]
        public decimal Ask { get; set; }
    }

    public class TradeMarkerDto
    {
        [JsonProperty("symbol")]
        public string Symbol { get; set; }

        [JsonProperty("timestamp")]
        public long Timestamp { get; set; }

        [JsonProperty("dealType")]
        public string DealType { get; set; }

        [JsonProperty("fillPrice")]
        public decimal FillPrice { get; set; }

        [JsonProperty("volume")]
        public decimal? Volume { get; set; }

        [JsonProperty("ticketId")]
        public long? TicketId { get; set; }

        [JsonProperty("text")]
        public string Text { get; set; }
    }

    public interface ITradingClient
    {
        void ReceiveLiveCandle(object candle);
        void ReceiveLiveTick(object tick);
        void ReceiveTradeMarker(object marker);
        void broadcastAccountState(object accountState);
        void notifyJournalUpdated(object payload);
    }

    [HubName("tradingHub")]
    public class TradingHub : Hub<ITradingClient>
    {
        public static string NormalizeSymbol(string symbol)
        {
            if (string.IsNullOrWhiteSpace(symbol)) return "XAUUSD";
            string s = symbol.Trim().ToUpperInvariant();
            if (s.Contains("/")) s = s.Replace("/", "");
            // Broker suffix cleaner: strip .r, .m, .raw, .pro, #, etc.
            int dotIdx = s.IndexOf('.');
            if (dotIdx > 0) s = s.Substring(0, dotIdx);
            int hashIdx = s.IndexOf('#');
            if (hashIdx > 0) s = s.Substring(0, hashIdx);
            string[] suffixes = { "_SB", "_RAW", "RAW", "_ECN", "ECN", "_I", "_PRO", "PRO", "_M", "M", "_R", "R" };
            foreach (var suffix in suffixes)
            {
                if (s.EndsWith(suffix) && s.Length > suffix.Length + 3)
                {
                    s = s.Substring(0, s.Length - suffix.Length);
                    break;
                }
            }
            return s;
        }

        public async Task SubscribeToSymbol(string symbol)
        {
            string clean = NormalizeSymbol(symbol);
            await Groups.Add(Context.ConnectionId, clean);
        }

        public async Task UnsubscribeFromSymbol(string symbol)
        {
            string clean = NormalizeSymbol(symbol);
            await Groups.Remove(Context.ConnectionId, clean);
        }

        public static void BroadcastLiveCandle(string symbol, object candle)
        {
            string clean = NormalizeSymbol(symbol);
            var hubContext = GlobalHost.ConnectionManager.GetHubContext<TradingHub, ITradingClient>();
            hubContext.Clients.Group(clean).ReceiveLiveCandle(candle);
            hubContext.Clients.All.ReceiveLiveCandle(candle);
        }

        public static void BroadcastLiveTick(string symbol, object tickData)
        {
            string clean = NormalizeSymbol(symbol);
            var hubContext = GlobalHost.ConnectionManager.GetHubContext<TradingHub, ITradingClient>();
            hubContext.Clients.Group(clean).ReceiveLiveTick(tickData);
            hubContext.Clients.All.ReceiveLiveTick(tickData);
        }

        public static void BroadcastTradeMarker(string symbol, object markerData)
        {
            string clean = NormalizeSymbol(symbol);
            var hubContext = GlobalHost.ConnectionManager.GetHubContext<TradingHub, ITradingClient>();
            hubContext.Clients.Group(clean).ReceiveTradeMarker(markerData);
            hubContext.Clients.All.ReceiveTradeMarker(markerData);
        }

        public static void BroadcastAccountState(object accountState)
        {
            var hubContext = GlobalHost.ConnectionManager.GetHubContext<TradingHub, ITradingClient>();
            hubContext.Clients.All.broadcastAccountState(accountState);
        }

        public static void NotifyJournalUpdated(object payload)
        {
            var hubContext = GlobalHost.ConnectionManager.GetHubContext<TradingHub, ITradingClient>();
            hubContext.Clients.All.notifyJournalUpdated(payload);
        }
    }
}
