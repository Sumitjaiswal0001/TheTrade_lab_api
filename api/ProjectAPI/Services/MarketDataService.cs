using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Configuration;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Project.Security;
using ProjectAPI.Hubs;
using static ProjectAPI.Controllers.api.MarketDataController;

namespace ProjectAPI.Services
{
    public class MarketDataService
    {
        private static readonly HttpClient HttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

        // Background Delta Exchange WebSocket streaming state
        private static CancellationTokenSource _deltaCts;
        private static Task _deltaTask;
        private static readonly ConcurrentDictionary<string, (decimal Bid, decimal Ask)> _latestQuotes =
            new ConcurrentDictionary<string, (decimal Bid, decimal Ask)>();

        public static string ResolveApiKey()
        {
            return SecretConfigurationResolver.GetTwelveDataApiKey();
        }

        public static string MapSymbolToTwelveData(string rawSymbol)
        {
            if (string.IsNullOrWhiteSpace(rawSymbol)) return "XAU/USD";
            string s = rawSymbol.Trim().ToUpperInvariant().Replace("/", "");
            int dot = s.IndexOf('.');
            if (dot > 0) s = s.Substring(0, dot);
            int hash = s.IndexOf('#');
            if (hash > 0) s = s.Substring(0, hash);
            if (s.EndsWith("M") && s.Length == 7) s = s.Substring(0, 6);

            if (s == "XAUUSD" || s == "GOLD") return "XAU/USD";
            if (s == "BTCUSD" || s == "BTCUSDT") return "BTC/USD";
            if (s == "ETHUSD" || s == "ETHUSDT") return "ETH/USD";
            if (s == "EURUSD") return "EUR/USD";
            if (s == "GBPUSD") return "GBP/USD";
            if (s == "USDJPY") return "USD/JPY";
            if (s == "AUDUSD") return "AUD/USD";
            if (s == "USDCAD") return "USD/CAD";

            if (s.Length == 6)
            {
                return $"{s.Substring(0, 3)}/{s.Substring(3, 3)}";
            }
            return rawSymbol.Contains("/") ? rawSymbol : s;
        }

        public static string MapIntervalToTwelveData(string interval)
        {
            if (string.IsNullOrWhiteSpace(interval)) return "15min";
            string norm = interval.Trim().ToUpperInvariant();
            switch (norm)
            {
                case "1M":
                case "M1":
                case "1MIN":
                    return "1min";
                case "5M":
                case "M5":
                case "5MIN":
                    return "5min";
                case "15M":
                case "M15":
                case "15MIN":
                    return "15min";
                case "30M":
                case "M30":
                case "30MIN":
                    return "30min";
                case "1H":
                case "H1":
                    return "1h";
                case "4H":
                case "H4":
                    return "4h";
                case "1D":
                case "D1":
                    return "1day";
                case "1W":
                case "W1":
                    return "1week";
                default:
                    return interval.ToLowerInvariant();
            }
        }

        /// <summary>
        /// Ingests Twelve Data historical bars for Gold (XAU/USD) mapped to CandleDto array sorted ascending.
        /// </summary>
        public async Task<List<CandleDto>> GetGoldCandlesAsync(string timeframe = "15m", int outputSize = 500)
        {
            var bars = await GetTwelveDataCandlesAsync("XAU/USD", timeframe, outputSize);
            return bars.Select(b => new CandleDto
            {
                Symbol = "XAUUSD",
                Time = b.time,
                Open = b.open,
                High = b.high,
                Low = b.low,
                Close = b.close,
                Volume = b.volume ?? 100m
            }).OrderBy(c => c.Time).ToList();
        }

        /// <summary>
        /// General Twelve Data cloud candle ingest using SecretConfigurationResolver (TWELVE_DATA_API_KEY / TwelveDataApiKey).
        /// </summary>
        public async Task<List<CandleBarDto>> GetTwelveDataCandlesAsync(string symbol = "XAUUSD", string interval = "15min", int count = 500)
        {
            try
            {
                string tdSymbol = MapSymbolToTwelveData(symbol);
                string tdInterval = MapIntervalToTwelveData(interval);
                int limit = count > 0 && count <= 5000 ? count : 500;
                string apiKey = ResolveApiKey();
                if (string.IsNullOrWhiteSpace(apiKey))
                {
                    System.Diagnostics.Debug.WriteLine("[MarketDataService] Twelve Data API key is not configured.");
                    return new List<CandleBarDto>();
                }

                string url = $"https://api.twelvedata.com/time_series?symbol={Uri.EscapeDataString(tdSymbol)}&interval={Uri.EscapeDataString(tdInterval)}&outputsize={limit}&apikey={Uri.EscapeDataString(apiKey)}";

                var response = await HttpClient.GetAsync(url);
                if (!response.IsSuccessStatusCode)
                {
                    return new List<CandleBarDto>();
                }

                string json = await response.Content.ReadAsStringAsync();
                var root = JObject.Parse(json);

                if (root["status"]?.ToString() != "ok" || root["values"] == null)
                {
                    return new List<CandleBarDto>();
                }

                var valuesArray = root["values"] as JArray;
                if (valuesArray == null || valuesArray.Count == 0)
                {
                    return new List<CandleBarDto>();
                }

                var bars = new List<CandleBarDto>();
                foreach (var item in valuesArray)
                {
                    string dtStr = item["datetime"]?.ToString();
                    if (string.IsNullOrWhiteSpace(dtStr)) continue;

                    DateTime dtUtc;
                    if (!DateTime.TryParseExact(dtStr, new[] { "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out dtUtc))
                    {
                        if (!DateTime.TryParse(dtStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out dtUtc))
                        {
                            continue;
                        }
                    }

                    long unixSeconds = new DateTimeOffset(dtUtc, TimeSpan.Zero).ToUnixTimeSeconds();
                    decimal open = decimal.TryParse(item["open"]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var o) ? o : 0;
                    decimal high = decimal.TryParse(item["high"]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var h) ? h : 0;
                    decimal low = decimal.TryParse(item["low"]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var l) ? l : 0;
                    decimal close = decimal.TryParse(item["close"]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var c) ? c : 0;
                    decimal vol = decimal.TryParse(item["volume"]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : 100m;

                    bars.Add(new CandleBarDto
                    {
                        time = unixSeconds,
                        open = Math.Round(open, 2),
                        high = Math.Round(high, 2),
                        low = Math.Round(low, 2),
                        close = Math.Round(close, 2),
                        volume = vol > 0 ? vol : 100m
                    });
                }

                return bars.OrderBy(b => b.time).ToList();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MarketDataService] Error fetching Twelve Data candles: {ex.Message}");
                return new List<CandleBarDto>();
            }
        }

        /// <summary>
        /// Connects to Delta Exchange public WebSocket (wss://socket.delta.exchange),
        /// subscribes to candlestick_15m and l2_updates for BTCUSD and ETHUSD,
        /// and broadcasts live forming ticks in real-time via SignalR TradingHub.
        /// </summary>
        public static void StartDeltaWebSocketStream()
        {
            if (_deltaTask != null && !_deltaTask.IsCompleted)
            {
                return; // Already streaming
            }

            _deltaCts = new CancellationTokenSource();
            _deltaTask = Task.Run(() => RunDeltaWebSocketLoopAsync(_deltaCts.Token));
        }

        public static void StopDeltaWebSocketStream()
        {
            if (_deltaCts != null)
            {
                _deltaCts.Cancel();
                _deltaCts.Dispose();
                _deltaCts = null;
            }
        }

        private static async Task RunDeltaWebSocketLoopAsync(CancellationToken ct)
        {
            const string wsUri = "wss://socket.delta.exchange";

            while (!ct.IsCancellationRequested)
            {
                ClientWebSocket ws = null;
                try
                {
                    ws = new ClientWebSocket();
                    ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);

                    await ws.ConnectAsync(new Uri(wsUri), ct);
                    System.Diagnostics.Debug.WriteLine("[DeltaWS] Connected to wss://socket.delta.exchange");

                    // Subscribe to candlestick_15m and l2_updates for BTC and ETH
                    string subPayload = @"{
                        ""type"": ""subscribe"",
                        ""payload"": {
                            ""channels"": [
                                { ""name"": ""candlestick_15m"", ""symbols"": [""BTCUSDT"", ""ETHUSDT"", ""BTCUSD"", ""ETHUSD""] },
                                { ""name"": ""l2_updates"", ""symbols"": [""BTCUSDT"", ""ETHUSDT"", ""BTCUSD"", ""ETHUSD""] }
                            ]
                        }
                    }";

                    byte[] subBytes = Encoding.UTF8.GetBytes(subPayload);
                    await ws.SendAsync(new ArraySegment<byte>(subBytes), WebSocketMessageType.Text, true, ct);
                    System.Diagnostics.Debug.WriteLine("[DeltaWS] Subscribed to candlestick_15m & l2_updates for BTC/ETH");

                    var buffer = new byte[16384];

                    while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                    {
                        using (var ms = new MemoryStream())
                        {
                            WebSocketReceiveResult result;
                            do
                            {
                                result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                                if (result.MessageType == WebSocketMessageType.Close)
                                {
                                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", ct);
                                    break;
                                }
                                ms.Write(buffer, 0, result.Count);
                            } while (!result.EndOfMessage);

                            if (result.MessageType == WebSocketMessageType.Text)
                            {
                                string msg = Encoding.UTF8.GetString(ms.ToArray());
                                ProcessDeltaMessage(msg);
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[DeltaWS] Socket error: {ex.Message}. Reconnecting in 3 seconds...");
                }
                finally
                {
                    if (ws != null)
                    {
                        try { ws.Dispose(); } catch { }
                    }
                }

                if (!ct.IsCancellationRequested)
                {
                    try { await Task.Delay(3000, ct); } catch { }
                }
            }
        }

        private static void ProcessDeltaMessage(string rawJson)
        {
            if (string.IsNullOrWhiteSpace(rawJson)) return;

            try
            {
                var token = JToken.Parse(rawJson);
                if (token.Type != JTokenType.Object) return;
                var obj = (JObject)token;

                string msgType = obj["type"]?.ToString();
                string rawSym = obj["symbol"]?.ToString() ?? "";

                string canonicalSymbol = "BTCUSD";
                if (rawSym.IndexOf("ETH", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    canonicalSymbol = "ETHUSD";
                }
                else if (rawSym.IndexOf("BTC", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    canonicalSymbol = "BTCUSD";
                }
                else
                {
                    canonicalSymbol = TradingHub.NormalizeSymbol(rawSym);
                }

                // 1. Handle L2 Order Book Updates for Top Bid / Ask Quotes
                if (msgType == "l2_updates")
                {
                    var bids = obj["bids"] as JArray;
                    var asks = obj["asks"] as JArray;

                    decimal? bidPrice = null;
                    decimal? askPrice = null;

                    if (bids != null && bids.Count > 0 && bids[0].Count() >= 2)
                    {
                        if (decimal.TryParse(bids[0][0]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var b))
                        {
                            bidPrice = b;
                        }
                    }

                    if (asks != null && asks.Count > 0 && asks[0].Count() >= 2)
                    {
                        if (decimal.TryParse(asks[0][0]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var a))
                        {
                            askPrice = a;
                        }
                    }

                    if (bidPrice.HasValue || askPrice.HasValue)
                    {
                        var current = _latestQuotes.GetOrAdd(canonicalSymbol, (bidPrice ?? 0, askPrice ?? 0));
                        decimal finalBid = bidPrice ?? current.Bid;
                        decimal finalAsk = askPrice ?? current.Ask;
                        _latestQuotes[canonicalSymbol] = (finalBid, finalAsk);

                        long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        decimal mid = (finalBid > 0 && finalAsk > 0) ? Math.Round((finalBid + finalAsk) / 2m, 2) : Math.Max(finalBid, finalAsk);

                        var tick = new TickDto
                        {
                            Symbol = canonicalSymbol,
                            Time = nowSec,
                            Open = mid,
                            High = Math.Max(mid, finalAsk),
                            Low = Math.Min(mid, finalBid),
                            Close = mid,
                            Volume = 1m,
                            Bid = finalBid,
                            Ask = finalAsk
                        };

                        TradingHub.BroadcastLiveTick(canonicalSymbol, tick);
                    }
                }
                // 2. Handle 15-Minute Candlestick Bar Forming
                else if (msgType == "candlestick_15m")
                {
                    decimal open = decimal.TryParse(obj["open"]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var o) ? o : 0;
                    decimal high = decimal.TryParse(obj["high"]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var h) ? h : 0;
                    decimal low = decimal.TryParse(obj["low"]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var l) ? l : 0;
                    decimal close = decimal.TryParse(obj["close"]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var c) ? c : 0;
                    decimal volume = decimal.TryParse(obj["volume"]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : 1m;

                    long candleTime = 0;
                    if (long.TryParse(obj["candle_start_time"]?.ToString(), out var cst))
                    {
                        candleTime = cst > 1000000000000L ? cst / 1000000L : cst;
                    }
                    else if (long.TryParse(obj["timestamp"]?.ToString(), out var ts))
                    {
                        candleTime = ts > 1000000000000L ? ts / 1000000L : ts;
                    }

                    if (candleTime <= 0)
                    {
                        long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        candleTime = (nowSec / 900) * 900;
                    }

                    var quotes = _latestQuotes.GetOrAdd(canonicalSymbol, (close, Math.Round(close + 0.50m, 2)));
                    decimal bid = quotes.Bid > 0 ? quotes.Bid : close;
                    decimal ask = quotes.Ask > 0 ? quotes.Ask : Math.Round(close + 0.50m, 2);

                    var tick = new TickDto
                    {
                        Symbol = canonicalSymbol,
                        Time = candleTime,
                        Open = open > 0 ? open : close,
                        High = high > 0 ? high : close,
                        Low = low > 0 ? low : close,
                        Close = close,
                        Volume = volume > 0 ? volume : 1m,
                        Bid = bid,
                        Ask = ask
                    };

                    TradingHub.BroadcastLiveTick(canonicalSymbol, tick);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[DeltaWS] Error parsing message: {ex.Message}");
            }
        }
    }
}
