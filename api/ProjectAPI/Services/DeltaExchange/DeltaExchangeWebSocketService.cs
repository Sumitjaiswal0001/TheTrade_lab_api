using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using ProjectAPI.Hubs;

namespace ProjectAPI.Services.DeltaExchange
{
    public class DeltaExchangeWebSocketService : IDisposable
    {
        private static readonly Lazy<DeltaExchangeWebSocketService> _instance =
            new Lazy<DeltaExchangeWebSocketService>(() => new DeltaExchangeWebSocketService());

        public static DeltaExchangeWebSocketService Instance => _instance.Value;

        private readonly string _wsUrl;
        private CancellationTokenSource _cts;
        private Task _socketTask;
        private readonly ConcurrentDictionary<string, byte> _activeSymbols = new ConcurrentDictionary<string, byte>();
        private readonly ConcurrentDictionary<string, (decimal Bid, decimal Ask, decimal LastPrice)> _latestQuotes =
            new ConcurrentDictionary<string, (decimal Bid, decimal Ask, decimal LastPrice)>();

        public bool IsConnected { get; private set; }

        public DeltaExchangeWebSocketService(string wsUrl = null)
        {
            _wsUrl = string.IsNullOrWhiteSpace(wsUrl)
                ? DeltaExchangeService.IndiaPublicWsUrl
                : wsUrl.Trim();

            // Default tracked crypto assets
            _activeSymbols.TryAdd("BTCUSD", 0);
            _activeSymbols.TryAdd("ETHUSD", 0);
            _activeSymbols.TryAdd("BTCUSDT", 0);
            _activeSymbols.TryAdd("ETHUSDT", 0);
        }

        public void Start()
        {
            if (_socketTask != null && !_socketTask.IsCompleted) return;

            _cts = new CancellationTokenSource();
            _socketTask = Task.Run(() => SocketLoopAsync(_cts.Token));
        }

        public void Stop()
        {
            if (_cts != null)
            {
                _cts.Cancel();
                _cts.Dispose();
                _cts = null;
            }
        }

        public void SubscribeSymbol(string symbol)
        {
            if (string.IsNullOrWhiteSpace(symbol)) return;
            string clean = symbol.Trim().ToUpperInvariant().Replace("/", "");
            if (_activeSymbols.TryAdd(clean, 0))
            {
                // Subscription will be sent / restored
            }
        }

        public (decimal Bid, decimal Ask, decimal LastPrice)? GetLatestQuote(string symbol)
        {
            if (string.IsNullOrWhiteSpace(symbol)) return null;
            string clean = symbol.Trim().ToUpperInvariant().Replace("/", "");
            if (_latestQuotes.TryGetValue(clean, out var quote))
            {
                return quote;
            }
            return null;
        }

        private static readonly HashSet<string> AllowedWsTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "subscribe",
            "unsubscribe",
            "auth",
            "ping"
        };

        /// <summary>
        /// Strictly enforces read-only invariant on WebSocket messages.
        /// Any message attempting order placement, order cancellation, or fund movement is rejected before sending.
        /// </summary>
        public static void AssertWsMessageAllowed(string jsonPayload)
        {
            if (string.IsNullOrWhiteSpace(jsonPayload)) return;
            try
            {
                var obj = JObject.Parse(jsonPayload);
                string type = obj["type"]?.ToString();
                if (string.IsNullOrEmpty(type) || !AllowedWsTypes.Contains(type))
                {
                    Project.ExecutionGuard.ThrowIfExecutionAttempted($"WebSocket message type '{type}' is not permitted. Zero live execution policy enforced.");
                }
            }
            catch (Newtonsoft.Json.JsonReaderException)
            {
                Project.ExecutionGuard.ThrowIfExecutionAttempted("Malformed WebSocket message payload.");
            }
        }

        private async Task SendWsMessageAsync(ClientWebSocket ws, string jsonPayload, CancellationToken ct)
        {
            AssertWsMessageAllowed(jsonPayload);
            byte[] bytes = Encoding.UTF8.GetBytes(jsonPayload);
            await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
        }

        public DateTime? LastSubscriptionAckUtc { get; private set; }
        public DateTime? LastHeartbeatUtc { get; private set; }

        private async Task SocketLoopAsync(CancellationToken ct)
        {
            int delayMs = 1000;

            while (!ct.IsCancellationRequested)
            {
                ClientWebSocket ws = null;
                CancellationTokenSource heartbeatCts = null;
                try
                {
                    ws = new ClientWebSocket();
                    ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);

                    await ws.ConnectAsync(new Uri(_wsUrl), ct).ConfigureAwait(false);
                    IsConnected = true;
                    delayMs = 1000; // Reset backoff on successful connect

                    // Send official Delta Exchange subscription payload
                    // Official channels: ticker, ob_l2, candlestick_1m (legacy v2/ticker & l2_updates removed)
                    var symbolsList = _activeSymbols.Keys.ToList();
                    string subPayload = $@"{{
                        ""type"": ""subscribe"",
                        ""payload"": {{
                            ""channels"": [
                                {{ ""name"": ""ticker"", ""symbols"": {JArray.FromObject(symbolsList).ToString(Newtonsoft.Json.Formatting.None)} }},
                                {{ ""name"": ""ob_l2"", ""symbols"": {JArray.FromObject(symbolsList).ToString(Newtonsoft.Json.Formatting.None)} }},
                                {{ ""name"": ""candlestick_1m"", ""symbols"": {JArray.FromObject(symbolsList).ToString(Newtonsoft.Json.Formatting.None)} }}
                            ]
                        }}
                    }}";

                    await SendWsMessageAsync(ws, subPayload, ct).ConfigureAwait(false);

                    // Start background heartbeat ping task (Delta server disconnects after 60s inactivity)
                    heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var heartbeatToken = heartbeatCts.Token;
                    var heartbeatTask = Task.Run(async () =>
                    {
                        while (ws.State == WebSocketState.Open && !heartbeatToken.IsCancellationRequested)
                        {
                            try
                            {
                                await Task.Delay(25000, heartbeatToken).ConfigureAwait(false);
                                if (ws.State == WebSocketState.Open)
                                {
                                    await SendWsMessageAsync(ws, "{\"type\":\"ping\"}", heartbeatToken).ConfigureAwait(false);
                                }
                            }
                            catch { break; }
                        }
                    }, heartbeatToken);

                    var buffer = new byte[16384];

                    while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                    {
                        using (var ms = new MemoryStream())
                        {
                            WebSocketReceiveResult result;
                            do
                            {
                                result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
                                if (result.MessageType == WebSocketMessageType.Close)
                                {
                                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", ct).ConfigureAwait(false);
                                    break;
                                }
                                ms.Write(buffer, 0, result.Count);
                            } while (!result.EndOfMessage);

                            if (result.MessageType == WebSocketMessageType.Text)
                            {
                                string msg = Encoding.UTF8.GetString(ms.ToArray());
                                ProcessMessage(msg);
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception)
                {
                    IsConnected = false;
                }
                finally
                {
                    IsConnected = false;
                    if (heartbeatCts != null)
                    {
                        try { heartbeatCts.Cancel(); heartbeatCts.Dispose(); } catch { }
                    }
                    if (ws != null)
                    {
                        try { ws.Dispose(); } catch { }
                    }
                }

                if (!ct.IsCancellationRequested)
                {
                    try { await Task.Delay(delayMs, ct).ConfigureAwait(false); } catch { }
                    delayMs = Math.Min(delayMs * 2, 30000); // Exponential backoff capped at 30 seconds
                }
            }
        }

        private void ProcessMessage(string rawJson)
        {
            if (string.IsNullOrWhiteSpace(rawJson)) return;

            try
            {
                var token = JToken.Parse(rawJson);
                if (token.Type != JTokenType.Object) return;
                var obj = (JObject)token;

                string msgType = obj["type"]?.ToString();

                // 1. Subscription acknowledgement
                if (msgType == "subscriptions")
                {
                    LastSubscriptionAckUtc = DateTime.UtcNow;
                    return;
                }

                // 2. Pong heartbeat response
                if (msgType == "pong")
                {
                    LastHeartbeatUtc = DateTime.UtcNow;
                    return;
                }

                string rawSym = obj["symbol"]?.ToString() ?? obj["sy"]?.ToString() ?? "";
                string canonicalSymbol = TradingHub.NormalizeSymbol(rawSym);

                // 3. Level 2 order book updates (ob_l2 channel)
                if (msgType == "ob_l2" || msgType == "ob_updates")
                {
                    var bids = (obj["b"] ?? obj["bids"]) as JArray;
                    var asks = (obj["a"] ?? obj["asks"]) as JArray;

                    decimal? bidPrice = null;
                    decimal? askPrice = null;

                    if (bids != null && bids.Count > 0 && bids[0].Count() >= 2)
                    {
                        if (decimal.TryParse(bids[0][0]?.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var b))
                            bidPrice = b;
                    }

                    if (asks != null && asks.Count > 0 && asks[0].Count() >= 2)
                    {
                        if (decimal.TryParse(asks[0][0]?.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var a))
                            askPrice = a;
                    }

                    if (bidPrice.HasValue || askPrice.HasValue)
                    {
                        var current = _latestQuotes.GetOrAdd(canonicalSymbol, (bidPrice ?? 0, askPrice ?? 0, 0));
                        _latestQuotes[canonicalSymbol] = (bidPrice ?? current.Bid, askPrice ?? current.Ask, current.LastPrice);

                        TradingHub.BroadcastLiveTick(canonicalSymbol, new TickDto
                        {
                            Symbol = canonicalSymbol,
                            Bid = bidPrice ?? current.Bid,
                            Ask = askPrice ?? current.Ask,
                            Close = (bidPrice ?? current.Bid),
                            Time = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                        });
                    }
                }
                // 4. Live Ticker updates (ticker channel)
                else if (msgType == "ticker")
                {
                    string priceStr = obj["mark_price"]?.ToString() ?? obj["close"]?.ToString() ?? obj["spot_price"]?.ToString();
                    if (!string.IsNullOrEmpty(priceStr) && decimal.TryParse(priceStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var markPrice))
                    {
                        var current = _latestQuotes.GetOrAdd(canonicalSymbol, (markPrice, markPrice, markPrice));
                        _latestQuotes[canonicalSymbol] = (current.Bid, current.Ask, markPrice);
                        TradingHub.BroadcastLiveTick(canonicalSymbol, new TickDto
                        {
                            Symbol = canonicalSymbol,
                            Bid = current.Bid,
                            Ask = current.Ask,
                            Close = markPrice,
                            Time = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                        });
                    }
                }
            }
            catch { }
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
