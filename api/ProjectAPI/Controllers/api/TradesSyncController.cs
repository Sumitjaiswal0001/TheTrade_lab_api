using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Web.Http;
using Newtonsoft.Json;
using Project;
using ProjectAPI.Hubs;
using ProjectAPI.Services;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/trades")]
    public class TradesSyncController : ApiController
    {
        public class HeartbeatPositionDto
        {
            [JsonProperty("ticket")]
            public long Ticket { get; set; }

            [JsonProperty("symbol")]
            public string Symbol { get; set; }

            [JsonProperty("type")]
            public string Type { get; set; }

            [JsonProperty("volume")]
            public decimal Volume { get; set; }

            [JsonProperty("open_price")]
            public decimal OpenPrice { get; set; }

            [JsonProperty("current_price")]
            public decimal CurrentPrice { get; set; }

            [JsonProperty("sl")]
            public decimal? Sl { get; set; }

            [JsonProperty("tp")]
            public decimal? Tp { get; set; }

            [JsonProperty("profit")]
            public decimal Profit { get; set; }

            [JsonProperty("comment")]
            public string Comment { get; set; }
        }

        public class HeartbeatDto
        {
            [JsonProperty("login")]
            public long Login { get; set; }

            [JsonProperty("broker")]
            public string Broker { get; set; }

            [JsonProperty("server")]
            public string Server { get; set; }

            [JsonProperty("balance")]
            public decimal Balance { get; set; }

            [JsonProperty("equity")]
            public decimal Equity { get; set; }

            [JsonProperty("margin")]
            public decimal Margin { get; set; }

            [JsonProperty("free_margin")]
            public decimal FreeMargin { get; set; }

            [JsonProperty("floating_profit")]
            public decimal FloatingProfit { get; set; }

            [JsonProperty("margin_level")]
            public decimal? MarginLevel { get; set; }

            [JsonProperty("currency")]
            public string Currency { get; set; }

            [JsonProperty("timestamp")]
            public string Timestamp { get; set; }

            [JsonProperty("open_positions")]
            public List<HeartbeatPositionDto> OpenPositions { get; set; }
        }

        public class DealSyncDto
        {
            [JsonProperty("ticket_id")]
            public long TicketId { get; set; }

            [JsonProperty("order_id")]
            public long? OrderId { get; set; }

            [JsonProperty("position_id")]
            public long? PositionId { get; set; }

            [JsonProperty("symbol")]
            public string Symbol { get; set; }

            [JsonProperty("direction")]
            public string Direction { get; set; } // "BUY" or "SELL"

            [JsonProperty("lot_size")]
            public decimal LotSize { get; set; }

            [JsonProperty("open_price")]
            public decimal? OpenPrice { get; set; }

            [JsonProperty("close_price")]
            public decimal ClosePrice { get; set; }

            [JsonProperty("open_time")]
            public string OpenTime { get; set; }

            [JsonProperty("close_time")]
            public string CloseTime { get; set; }

            [JsonProperty("profit")]
            public decimal Profit { get; set; }

            [JsonProperty("commission")]
            public decimal Commission { get; set; }

            [JsonProperty("swap")]
            public decimal Swap { get; set; }

            [JsonProperty("net_profit")]
            public decimal? NetProfit { get; set; }

            [JsonProperty("stop_loss")]
            public decimal? StopLoss { get; set; }

            [JsonProperty("take_profit")]
            public decimal? TakeProfit { get; set; }

            [JsonProperty("comment")]
            public string Comment { get; set; }
        }

        public class SyncDealsBatchDto
        {
            [JsonProperty("login")]
            public long Login { get; set; }

            [JsonProperty("deals")]
            public List<DealSyncDto> Deals { get; set; }
        }

        public static readonly System.Collections.Concurrent.ConcurrentDictionary<long, HeartbeatDto> LatestHeartbeats = 
            new System.Collections.Concurrent.ConcurrentDictionary<long, HeartbeatDto>();

        /* ------------------------------------------------------------------ */
        /* 1. POST /api/trades/heartbeat                                      */
        /* Broadcasts immediately via SignalR without database locking        */
        /* ------------------------------------------------------------------ */
        [HttpPost]
        [Route("heartbeat")]
        public HttpResponseMessage PostHeartbeat([FromBody] HeartbeatDto heartbeat)
        {
            try
            {
                if (heartbeat == null)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = "Heartbeat body is required." });
                }

                if (string.IsNullOrWhiteSpace(heartbeat.Timestamp))
                {
                    heartbeat.Timestamp = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                }

                // Cache latest heartbeat in memory for IPC synchronization
                LatestHeartbeats[heartbeat.Login] = heartbeat;

                // Sub-second non-blocking SignalR broadcast to all connected Angular clients
                TradingHub.BroadcastAccountState(heartbeat);

                // Persist live balance & equity to SQL Server whenever they change
                try
                {
                    string loginStr = heartbeat.Login.ToString();
                    using (var db = new MyTradeLabContext())
                    {
                        var account = db.TradingAccounts.FirstOrDefault(a => a.AccountNumber == loginStr)
                                   ?? db.TradingAccounts.FirstOrDefault(a => a.Status == (byte)Project.Status.Active);
                        if (account != null)
                        {
                            bool changed = false;
                            if (Math.Abs(account.CurrentBalance - heartbeat.Balance) > 0.001m)
                            {
                                account.CurrentBalance = heartbeat.Balance;
                                changed = true;
                            }
                            if (Math.Abs(account.CurrentEquity - heartbeat.Equity) > 0.001m)
                            {
                                account.CurrentEquity = heartbeat.Equity;
                                changed = true;
                            }
                            if (changed)
                            {
                                account.UpdatedDate = DateTime.UtcNow;
                                db.SaveChanges();
                            }
                        }
                    }
                }
                catch { /* Non-blocking: database update must not fail heartbeat response */ }

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    Success = true,
                    Login = heartbeat.Login,
                    Timestamp = heartbeat.Timestamp
                });
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message });
            }
        }

        /* ------------------------------------------------------------------ */
        /* 2. POST /api/trades/sync-deals                                     */
        /* Validates and deduplicates deals against existing Trades           */
        /* ------------------------------------------------------------------ */
        [HttpPost]
        [Route("sync-deals")]
        public HttpResponseMessage PostSyncDeals([FromBody] SyncDealsBatchDto batch)
        {
            try
            {
                if (batch == null || batch.Deals == null || batch.Deals.Count == 0)
                {
                    return Request.CreateResponse(HttpStatusCode.OK, new { Success = true, Ingested = 0, Message = "No deals in batch." });
                }

                string loginStr = batch.Login.ToString();

                using (var db = new MyTradeLabContext())
                {
                    // Resolve target trading account
                    var account = db.TradingAccounts.FirstOrDefault(a => a.AccountNumber == loginStr)
                               ?? db.TradingAccounts.FirstOrDefault(a => a.Status == (byte)Project.Status.Active);

                    if (account == null)
                    {
                        return Request.CreateResponse(HttpStatusCode.BadRequest, new
                        {
                            Message = $"No configured TradingAccount matching Login #{loginStr} found in database."
                        });
                    }

                    int accId = account.TradingAccountId;

                    // Query existing trades for this account
                    var existingTrades = db.Trades
                        .Where(t => t.TradingAccountId == accId)
                        .ToList();

                    int inserted = 0;
                    var addedDeals = new List<object>();

                    foreach (var d in batch.Deals)
                    {
                        string ticketMarker = $"MT5 Ticket #{d.TicketId}";

                        // Deduplicate by TicketId (indexed column) or matching deal parameters
                        bool isDuplicate = existingTrades.Any(t =>
                            (t.TicketId.HasValue && t.TicketId.Value == d.TicketId) ||
                            (!string.IsNullOrEmpty(t.Notes) && t.Notes.Contains(ticketMarker)) ||
                            (!string.IsNullOrEmpty(t.Notes) && t.Notes.Contains(d.TicketId.ToString())) ||
                            (t.Symbol == d.Symbol &&
                             Math.Abs(t.Volume - d.LotSize) < 0.0001m &&
                             Math.Abs((t.CloseTime.HasValue ? (t.CloseTime.Value - SafeParseDate(d.CloseTime, DateTime.UtcNow)).TotalSeconds : 999)) < 3));

                        if (isDuplicate) continue;

                        byte directionByte = (d.Direction != null && d.Direction.ToUpperInvariant().Contains("SELL"))
                            ? (byte)2
                            : (byte)1;

                        DateTime closeDt = SafeParseDate(d.CloseTime, DateTime.UtcNow);
                        DateTime openDt = SafeParseDate(d.OpenTime, closeDt.AddMinutes(-15));

                        // Calculate net profit: Profit + Commission + Swap (Note: Commission and Swap are typically negative or zero)
                        decimal calculatedNetProfit = d.NetProfit.HasValue
                            ? d.NetProfit.Value
                            : (d.Profit + d.Commission + d.Swap);

                        decimal openPx = d.OpenPrice.HasValue && d.OpenPrice.Value > 0 ? d.OpenPrice.Value : d.ClosePrice;

                        var newTrade = new Trade
                        {
                            TicketId = d.TicketId > 0 ? (long?)d.TicketId : null,
                            TradingAccountId = accId,
                            Symbol = d.Symbol ?? "XAUUSD",
                            TradeType = directionByte,
                            Volume = d.LotSize > 0 ? d.LotSize : 0.01m,
                            OpenPrice = openPx,
                            ClosePrice = d.ClosePrice,
                            StopLoss = d.StopLoss,
                            TakeProfit = d.TakeProfit,
                            OpenTime = openDt,
                            CloseTime = closeDt,
                            Commission = d.Commission,
                            Swap = d.Swap,
                            NetProfit = calculatedNetProfit,
                            RMultiple = null,
                            SetupStrategy = "MT5 Live Pipeline",
                            SessionName = account.Broker,
                            ScreenshotUrl = null,
                            Notes = $"{ticketMarker} | Order #{d.OrderId} | {d.Comment}".Trim(),
                            Status = (byte)Project.Status.Active,
                            CreatedBy = account.CreatedBy ?? 1,
                            CreatedDate = DateTime.UtcNow,
                            UpdatedBy = account.CreatedBy ?? 1,
                            UpdatedDate = DateTime.UtcNow
                        };

                        // Reconcile lifecycle, institutional session tags, R-multiple, and true net PnL
                        TradeReconciliationService.ReconcileDeal(d, newTrade, account.Broker);

                        db.Trades.Add(newTrade);
                        existingTrades.Add(newTrade);
                        inserted++;

                        addedDeals.Add(new
                        {
                            TicketId = d.TicketId,
                            Symbol = d.Symbol,
                            Direction = d.Direction,
                            LotSize = d.LotSize,
                            ClosePrice = d.ClosePrice,
                            NetProfit = calculatedNetProfit,
                            CloseTime = closeDt
                        });

                        // Also broadcast trade execution marker on chart
                        TradingHub.BroadcastTradeMarker(d.Symbol, new
                        {
                            Symbol = d.Symbol,
                            Timestamp = new DateTimeOffset(closeDt, TimeSpan.Zero).ToUnixTimeSeconds(),
                            DealType = directionByte == 1 ? "BUY" : "SELL",
                            FillPrice = d.ClosePrice,
                            Volume = d.LotSize,
                            TicketId = d.TicketId,
                            Text = $"{d.Direction} {d.LotSize}L @ {d.ClosePrice}"
                        });
                    }

                    if (inserted > 0)
                    {
                        db.SaveChanges();

                        // Notify Angular SignalR clients that journal has updated
                        TradingHub.NotifyJournalUpdated(new
                        {
                            TradingAccountId = accId,
                            Login = batch.Login,
                            NewTradesCount = inserted,
                            Deals = addedDeals,
                            Timestamp = DateTime.UtcNow
                        });
                    }

                    return Request.CreateResponse(HttpStatusCode.OK, new
                    {
                        Success = true,
                        Login = batch.Login,
                        NewTradesIngested = inserted,
                        TotalExisting = existingTrades.Count
                    });
                }
            }
            catch (Exception ex)
            {
                return Request.CreateResponse(HttpStatusCode.BadRequest, new { Message = ex.Message });
            }
        }

        private static DateTime SafeParseDate(string dateStr, DateTime fallback)
        {
            if (string.IsNullOrWhiteSpace(dateStr)) return fallback;
            if (DateTime.TryParse(dateStr, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out DateTime res) && res > new DateTime(2000, 1, 1))
            {
                return res;
            }
            if (long.TryParse(dateStr, out long epochSec) && epochSec > 946684800)
            {
                return DateTimeOffset.FromUnixTimeSeconds(epochSec).UtcDateTime;
            }
            return fallback;
        }
    }
}
