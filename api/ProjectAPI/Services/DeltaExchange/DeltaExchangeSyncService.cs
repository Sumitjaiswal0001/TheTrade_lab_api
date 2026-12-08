using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Project;
using Project.DeltaExchange;
using ProjectAPI.Controllers.api;
using ProjectAPI.Hubs;

namespace ProjectAPI.Services.DeltaExchange
{
    public class DeltaSyncResultDto
    {
        public bool Success { get; set; }
        public string SyncType { get; set; } // Initial or Incremental
        public int FillsFetched { get; set; }
        public int OrdersFetched { get; set; }
        public int PositionsFetched { get; set; }
        public int TradesAggregated { get; set; }
        public decimal NewBalance { get; set; }
        public decimal NewEquity { get; set; }
        public decimal FloatingProfit { get; set; }
        public string Message { get; set; }
        public DateTime CompletedAtUtc { get; set; }
    }

    public class DeltaExchangeSyncService
    {
        private static readonly ConcurrentDictionary<int, SemaphoreSlim> AccountSyncLocks = new ConcurrentDictionary<int, SemaphoreSlim>();
        private readonly Func<string, IDeltaExchangeService> _serviceFactory;

        public DeltaExchangeSyncService(Func<string, IDeltaExchangeService> serviceFactory = null)
        {
            ExecutionGuard.AssertExecutionProhibited();
            _serviceFactory = serviceFactory ?? (env => new DeltaExchangeService(env));
        }

        private static SemaphoreSlim GetAccountLock(int tradingAccountId)
        {
            return AccountSyncLocks.GetOrAdd(tradingAccountId, _ => new SemaphoreSlim(1, 1));
        }

        public async Task<DeltaSyncResultDto> SynchronizeAccountAsync(int staffLoginId, int tradingAccountId, bool forceInitial = false, bool isSuperAdmin = false)
        {
            var syncLock = GetAccountLock(tradingAccountId);
            bool lockAcquired = await syncLock.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            if (!lockAcquired)
            {
                throw new InvalidOperationException("A synchronization process is already actively running for this Delta Exchange account. Please wait for it to complete.");
            }

            DateTime startTimeUtc = DateTime.UtcNow;
            string syncType = forceInitial ? "Initial" : "Incremental";

            var syncHistory = new SyncHistory
            {
                TradingAccountId = tradingAccountId,
                StartTimeUtc = startTimeUtc,
                Status = "In_Progress",
                SyncType = syncType
            };

            using (var db = new MyTradeLabContext())
            {
                db.SyncHistories.Add(syncHistory);
                db.SaveChanges();
            }

            try
            {
                DeltaSyncResultDto result;
                using (var db = new MyTradeLabContext())
                {
                    var account = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == tradingAccountId);
                    if (account == null) throw new KeyNotFoundException("Trading account not found.");
                    if (!isSuperAdmin && account.CreatedBy != staffLoginId)
                    {
                        throw new UnauthorizedAccessException("Access denied. You do not own this account.");
                    }

                    var deltaAccount = db.DeltaExchangeAccounts.FirstOrDefault(d => d.TradingAccountId == tradingAccountId);
                    if (deltaAccount == null)
                    {
                        throw new InvalidOperationException("Account is not linked to Delta Exchange.");
                    }

                    deltaAccount.SyncStatus = "SYNCING";
                    deltaAccount.SyncMessage = "Synchronizing exchange data...";
                    db.SaveChanges();

                    string apiKey = deltaAccount.ApiKey;
                    string apiSecret = DeltaExchangeCredentialCrypto.Decrypt(deltaAccount.EncryptedApiSecret);
                    var deltaService = _serviceFactory(deltaAccount.Environment);

                    // 1. Fetch Account Wallet Balances
                    decimal newBalance = account.CurrentBalance;
                    decimal totalMargin = 0m;
                    var balancesResponse = await deltaService.GetBalancesAsync(apiKey, apiSecret).ConfigureAwait(false);
                    if (!balancesResponse.Success)
                    {
                        string errCode = balancesResponse.Error?.Code ?? "";
                        string errMsg = balancesResponse.Error?.Message ?? "Failed to fetch balances from Delta Exchange.";
                        if (errCode.IndexOf("ip_not_whitelisted", StringComparison.OrdinalIgnoreCase) >= 0 || errMsg.IndexOf("ip_not_whitelisted", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            string publicIp = "";
                            try
                            {
                                using (var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(5) })
                                {
                                    publicIp = (await http.GetStringAsync("https://api.ipify.org?format=text").ConfigureAwait(false)).Trim();
                                }
                            }
                            catch { publicIp = "[Unable to fetch public IP automatically]"; }

                            errMsg = $"Delta API Error: Your current public IP ({publicIp}) is not whitelisted for this API key. Please update your IP whitelist on Delta Exchange to include this IP or disable IP restriction for testing.";
                        }
                        deltaAccount.SyncStatus = "FAILED";
                        deltaAccount.SyncMessage = errMsg;
                        db.SaveChanges();
                        throw new InvalidOperationException(errMsg);
                    }

                    if (balancesResponse.Result != null && balancesResponse.Result.Count > 0)
                    {
                        var inrAsset = balancesResponse.Result.FirstOrDefault(b => string.Equals(b.AssetSymbol, "INR", StringComparison.OrdinalIgnoreCase));
                        var usdAsset = balancesResponse.Result.FirstOrDefault(b => string.Equals(b.AssetSymbol, "USD", StringComparison.OrdinalIgnoreCase) || string.Equals(b.AssetSymbol, "USDT", StringComparison.OrdinalIgnoreCase));

                        decimal inrBal = inrAsset?.Balance ?? 0m;
                        decimal usdBal = usdAsset?.Balance ?? 0m;

                        decimal inrMargin = (inrAsset?.PositionMargin ?? 0m) + (inrAsset?.OrderMargin ?? 0m);
                        decimal usdMargin = (usdAsset?.PositionMargin ?? 0m) + (usdAsset?.OrderMargin ?? 0m);

                        decimal inrAvail = inrAsset?.AvailableBalance ?? 0m;
                        decimal usdAvail = usdAsset?.AvailableBalance ?? 0m;

                        if (string.Equals(account.Currency, "INR", StringComparison.OrdinalIgnoreCase))
                        {
                            // In Delta India, funds may be held in USD or INR. If held in USD, convert to INR at standard 85.0 exchange rate
                            if (inrBal > 0m)
                            {
                                newBalance = inrBal;
                                totalMargin = inrMargin;
                                account.FreeMargin = inrAvail;
                            }
                            else if (usdBal > 0m)
                            {
                                newBalance = Math.Round(usdBal * 85.0m, 2);
                                totalMargin = Math.Round(usdMargin * 85.0m, 2);
                                account.FreeMargin = Math.Round(usdAvail * 85.0m, 2);
                            }
                            else
                            {
                                newBalance = 0m;
                                totalMargin = 0m;
                                account.FreeMargin = 0m;
                            }
                        }
                        else
                        {
                            var target = usdAsset ?? balancesResponse.Result.FirstOrDefault(b => b.Balance > 0) ?? balancesResponse.Result[0];
                            newBalance = target.Balance;
                            totalMargin = target.PositionMargin + target.OrderMargin;
                            account.FreeMargin = target.AvailableBalance;
                        }

                        account.CurrentBalance = newBalance;
                        account.Margin = totalMargin;
                    }

                    // 2. Fetch Open Margined Positions (scale USD PnL & Margin into account currency)
                    decimal exchangeRate = string.Equals(account.Currency, "INR", StringComparison.OrdinalIgnoreCase) ? 85.0m : 1.0m;
                    var positionsResponse = await deltaService.GetPositionsAsync(apiKey, apiSecret).ConfigureAwait(false);
                    int positionsFetched = 0;
                    decimal totalUnrealizedPnl = 0m;

                    // Clear previous snapshot of positions for this account
                    var existingDbPositions = db.DeltaExchangePositions.Where(p => p.TradingAccountId == tradingAccountId).ToList();
                    db.DeltaExchangePositions.RemoveRange(existingDbPositions);

                    if (positionsResponse.Success && positionsResponse.Result != null)
                    {
                        var activePositions = positionsResponse.Result.Where(p => p.Size != 0).ToList();
                        positionsFetched = activePositions.Count;
                        foreach (var pos in activePositions)
                        {
                            decimal scaledMargin = Math.Round(pos.Margin * exchangeRate, 4);
                            decimal scaledUnrealizedPnl = Math.Round(pos.UnrealizedPnl * exchangeRate, 4);
                            decimal scaledRealizedPnl = Math.Round(pos.RealizedPnl * exchangeRate, 4);

                            totalUnrealizedPnl += scaledUnrealizedPnl;
                            var dbPos = new DeltaExchangePosition
                            {
                                TradingAccountId = tradingAccountId,
                                ProductSymbol = pos.ProductSymbol ?? "UNKNOWN",
                                Size = pos.Size,
                                EntryPrice = pos.EntryPrice,
                                MarkPrice = pos.MarkPrice,
                                LiquidationPrice = pos.LiquidationPrice,
                                Margin = scaledMargin,
                                UnrealizedPnl = scaledUnrealizedPnl,
                                RealizedPnl = scaledRealizedPnl,
                                UpdatedTimeUtc = DateTime.UtcNow
                            };
                            db.DeltaExchangePositions.Add(dbPos);
                        }
                    }

                    account.FloatingProfit = Math.Round(totalUnrealizedPnl, 2);
                    account.CurrentEquity = Math.Round(account.CurrentBalance + totalUnrealizedPnl, 2);

                    // 3. Fetch All Historical Orders (closed + cancelled SL/TP orders) + Active Open Orders
                    var ordersList = new List<DeltaOrder>();
                    string orderCursor = null;
                    var visitedOrderCursors = new HashSet<string>(StringComparer.Ordinal);
                    for (int ordPage = 0; ordPage < 10; ordPage++)
                    {
                        var ordersResponse = await deltaService.GetOrdersAsync(apiKey, apiSecret, "all", 50, orderCursor, null).ConfigureAwait(false);
                        if (!ordersResponse.Success || ordersResponse.Result == null || ordersResponse.Result.Count == 0)
                            break;
                        ordersList.AddRange(ordersResponse.Result);

                        string nextOrdCursor = ordersResponse.Meta?.After;
                        if (string.IsNullOrWhiteSpace(nextOrdCursor) || !visitedOrderCursors.Add(nextOrdCursor))
                            break;
                        orderCursor = nextOrdCursor;
                    }

                    var openOrdersResponse = await deltaService.GetActiveOrdersAsync(apiKey, apiSecret).ConfigureAwait(false);
                    if (openOrdersResponse != null && openOrdersResponse.Success && openOrdersResponse.Result != null)
                    {
                        ordersList.AddRange(openOrdersResponse.Result);
                    }
                    int ordersFetched = ordersList.Count;

                    // 4. Fetch Trade Executions (Fills) using Cursor Pagination (max 50 per page)
                    string currentCursor = null;
                    if (!forceInitial && !string.IsNullOrWhiteSpace(deltaAccount.LastSyncCursor))
                    {
                        currentCursor = deltaAccount.LastSyncCursor;
                    }

                    int fillsFetched = 0;
                    var existingFillIds = new HashSet<string>(
                        db.DeltaExchangeFills.Where(f => f.TradingAccountId == tradingAccountId).Select(f => f.ExchangeFillId)
                    );

                    var visitedCursors = new HashSet<string>(StringComparer.Ordinal);
                    int pageCount = 0;
                    const int maxPagesPerSync = 20; // 20 pages * 50 = 1,000 fills per run to prevent timeout while keeping incremental sync responsive

                    while (pageCount < maxPagesPerSync)
                    {
                        pageCount++;
                        var fillsResponse = await deltaService.GetFillsAsync(apiKey, apiSecret, null, currentCursor, null, 50).ConfigureAwait(false);
                        if (!fillsResponse.Success)
                        {
                            if (pageCount == 1)
                            {
                                string errMsg = fillsResponse.Error?.Message ?? "Failed to fetch fills from Delta Exchange.";
                                deltaAccount.SyncStatus = "FAILED";
                                deltaAccount.SyncMessage = errMsg;
                                db.SaveChanges();
                                throw new InvalidOperationException(errMsg);
                            }
                            break;
                        }
                        if (fillsResponse.Result == null || fillsResponse.Result.Count == 0)
                        {
                            break;
                        }

                        foreach (var fill in fillsResponse.Result)
                        {
                            string fillIdStr = fill.Id.ToString();
                            if (!existingFillIds.Contains(fillIdStr))
                            {
                                var fillEntity = new DeltaExchangeFill
                                {
                                    TradingAccountId = tradingAccountId,
                                    ExchangeFillId = fillIdStr,
                                    OrderId = fill.OrderId?.ToString(),
                                    ProductSymbol = fill.ProductSymbol ?? "UNKNOWN",
                                    Side = fill.Side ?? "buy",
                                    Size = fill.Size,
                                    Price = fill.Price,
                                    Fee = fill.Fee != 0m ? fill.Fee : (fill.Commission ?? 0m),
                                    FeeCurrency = fill.FeeCurrency,
                                    RealizedPnl = fill.RealizedPnl,
                                    ExecutionTimeUtc = fill.ExecutionTimeUtc,
                                    Role = fill.Role,
                                    RawPayloadJson = JsonConvert.SerializeObject(fill),
                                    CreatedDateUtc = DateTime.UtcNow
                                };
                                db.DeltaExchangeFills.Add(fillEntity);
                                existingFillIds.Add(fillIdStr);
                                fillsFetched++;
                            }
                        }

                        // Persist after each page so sync can resume cleanly if interrupted
                        db.SaveChanges();

                        string nextCursor = fillsResponse.Meta?.After;
                        if (string.IsNullOrWhiteSpace(nextCursor) || !visitedCursors.Add(nextCursor))
                        {
                            // Reached last page or detected cyclical cursor
                            break;
                        }

                        currentCursor = nextCursor;
                        deltaAccount.LastSyncCursor = !string.IsNullOrWhiteSpace(currentCursor) && currentCursor.Length > 500
                            ? currentCursor.Substring(0, 500)
                            : currentCursor;
                    }

                    // 5. Reconcile All Fills into Consolidated Journal Trades
                    var allAccountFills = db.DeltaExchangeFills
                        .Where(f => f.TradingAccountId == tradingAccountId)
                        .OrderBy(f => f.ExecutionTimeUtc)
                        .ToList()
                        .Select(f => new DeltaFill
                        {
                            Id = !string.IsNullOrEmpty(f.ExchangeFillId) ? f.ExchangeFillId : f.DeltaFillId.ToString(),
                            OrderId = f.OrderId,
                            ProductSymbol = f.ProductSymbol,
                            Side = f.Side,
                            Size = f.Size,
                            Price = f.Price,
                            Fee = f.Fee,
                            FeeCurrency = f.FeeCurrency,
                            RealizedPnl = f.RealizedPnl,
                            Role = f.Role,
                            CreatedAt = DateTime.SpecifyKind(f.ExecutionTimeUtc, DateTimeKind.Utc).ToString("o")
                        })
                        .ToList();

                    var reconciledTrades = DeltaExchangeReconciliationEngine.ReconcileFills(
                        allAccountFills,
                        ordersList,
                        DeltaExchangeReconciliationEngine.DefaultContractValues,
                        exchangeRate);

                    // Map to Trade table without deleting existing database records
                    var existingTrades = db.Trades
                        .Where(t => t.TradingAccountId == tradingAccountId && t.Source == "DeltaExchange")
                        .ToList();

                    var tradeLookup = new Dictionary<string, Trade>(StringComparer.OrdinalIgnoreCase);
                    foreach (var t in existingTrades.OrderByDescending(x => x.NetProfit != 0 ? 1 : 0).ThenByDescending(x => x.TradeId))
                    {
                        if (!string.IsNullOrEmpty(t.ProviderPositionId) && !tradeLookup.ContainsKey(t.ProviderPositionId))
                        {
                            tradeLookup[t.ProviderPositionId] = t;
                        }
                    }

                    var legacyFillIdLookup = new Dictionary<string, Trade>(StringComparer.OrdinalIgnoreCase);
                    foreach (var trade in existingTrades)
                    {
                        if (!string.IsNullOrEmpty(trade.ProviderPositionId))
                        {
                            int lastUnderscore = trade.ProviderPositionId.LastIndexOf('_');
                            if (lastUnderscore >= 0 && lastUnderscore < trade.ProviderPositionId.Length - 1)
                            {
                                string fillId = trade.ProviderPositionId.Substring(lastUnderscore + 1);
                                if (!legacyFillIdLookup.ContainsKey(fillId))
                                {
                                    legacyFillIdLookup[fillId] = trade;
                                }
                            }
                        }
                    }

                    int tradesAggregated = 0;
                    DateTime maxFillTime = deltaAccount.LastFillSyncUtc ?? DateTime.MinValue;

                    foreach (var rec in reconciledTrades)
                    {
                        if (rec.OpenTimeUtc > maxFillTime) maxFillTime = rec.OpenTimeUtc;
                        if (rec.CloseTimeUtc.HasValue && rec.CloseTimeUtc.Value > maxFillTime) maxFillTime = rec.CloseTimeUtc.Value;

                        Trade existingTrade = null;
                        if (!tradeLookup.TryGetValue(rec.PositionKey, out existingTrade))
                        {
                            string openingFillId = rec.AssociatedFills?.FirstOrDefault()?.Id?.ToString();
                            if (!string.IsNullOrEmpty(openingFillId) && legacyFillIdLookup.TryGetValue(openingFillId, out var legacyTrade))
                            {
                                existingTrade = legacyTrade;
                                existingTrade.ProviderPositionId = rec.PositionKey; // Upgrade to stable key
                            }
                        }

                        if (existingTrade != null)
                        {
                            // Update trade preserving user manual notes and tags
                            existingTrade.Symbol = rec.ProductSymbol;
                            existingTrade.TradeType = rec.TradeType;
                            existingTrade.Volume = rec.EntryVolume > 0 ? rec.EntryVolume : rec.ExitVolume;
                            existingTrade.OpenPrice = rec.WeightedAvgOpenPrice;
                            existingTrade.ClosePrice = rec.WeightedAvgClosePrice;
                            existingTrade.StopLoss = (rec.StopLoss.HasValue && rec.StopLoss.Value > 0m) ? rec.StopLoss : existingTrade.StopLoss;
                            existingTrade.TakeProfit = (rec.TakeProfit.HasValue && rec.TakeProfit.Value > 0m) ? rec.TakeProfit : existingTrade.TakeProfit;
                            existingTrade.OpenTime = rec.OpenTimeUtc;
                            existingTrade.CloseTime = rec.CloseTimeUtc;
                            existingTrade.GrossProfit = rec.GrossProfit;
                            existingTrade.Fee = rec.Fee;
                            existingTrade.Commission = 0m; // Avoid double-counting Fee in Commission
                            existingTrade.NetProfit = rec.NetProfit;
                            existingTrade.RMultiple = rec.RMultiple ?? existingTrade.RMultiple;
                            existingTrade.TradeDurationSeconds = rec.DurationSeconds;
                            existingTrade.EntryVolume = rec.EntryVolume;
                            existingTrade.ExitVolume = rec.ExitVolume;
                            existingTrade.RemainingVolume = rec.RemainingVolume;
                            existingTrade.IsIncomplete = rec.IsIncomplete;
                            existingTrade.IsAggregated = true;
                            existingTrade.SessionName = rec.SessionName;
                            existingTrade.ExitDetailsJson = rec.ExitDetailsJson;
                            existingTrade.UpdatedBy = staffLoginId;
                            existingTrade.UpdatedDate = DateTime.UtcNow;
                        }
                        else
                        {
                            var newTrade = new Trade
                            {
                                TradingAccountId = tradingAccountId,
                                Symbol = rec.ProductSymbol,
                                TradeType = rec.TradeType,
                                Volume = rec.EntryVolume > 0 ? rec.EntryVolume : rec.ExitVolume,
                                OpenPrice = rec.WeightedAvgOpenPrice,
                                ClosePrice = rec.WeightedAvgClosePrice,
                                StopLoss = rec.StopLoss,
                                TakeProfit = rec.TakeProfit,
                                OpenTime = rec.OpenTimeUtc,
                                CloseTime = rec.CloseTimeUtc,
                                GrossProfit = rec.GrossProfit,
                                Fee = rec.Fee,
                                Commission = 0m, // Avoid double-counting Fee in Commission
                                Swap = 0m,
                                NetProfit = rec.NetProfit,
                                RMultiple = rec.RMultiple,
                                TradeDurationSeconds = rec.DurationSeconds,
                                EntryVolume = rec.EntryVolume,
                                ExitVolume = rec.ExitVolume,
                                RemainingVolume = rec.RemainingVolume,
                                IsIncomplete = rec.IsIncomplete,
                                IsAggregated = true,
                                Source = "DeltaExchange",
                                ProviderPositionId = rec.PositionKey,
                                SessionName = rec.SessionName,
                                ExitDetailsJson = rec.ExitDetailsJson,
                                Status = (byte)Status.Active,
                                CreatedBy = staffLoginId,
                                CreatedDate = DateTime.UtcNow,
                                UpdatedBy = staffLoginId,
                                UpdatedDate = DateTime.UtcNow
                            };
                            db.Trades.Add(newTrade);
                        }
                        tradesAggregated++;
                    }

                    // Update sync timestamps
                    deltaAccount.LastSyncTimeUtc = DateTime.UtcNow;
                    if (maxFillTime > DateTime.MinValue) deltaAccount.LastFillSyncUtc = maxFillTime;
                    deltaAccount.SyncStatus = "SUCCESS";
                    deltaAccount.SyncMessage = $"Synchronized successfully: {tradesAggregated} trades, {positionsFetched} active positions.";
                    deltaAccount.ConnectionStatus = "CONNECTED";
                    deltaAccount.UpdatedDateUtc = DateTime.UtcNow;

                    account.LastSyncTimeUtc = DateTime.UtcNow;
                    account.ConnectionStatus = "CONNECTED";
                    account.UpdatedDate = DateTime.UtcNow;

                    db.SaveChanges();

                    // Broadcast via SignalR to all Angular clients
                    try
                    {
                        TradingHub.BroadcastAccountState(new TradesSyncController.HeartbeatDto
                        {
                            Login = account.TradingAccountId,
                            Broker = account.Broker,
                            Server = deltaAccount.Environment,
                            Balance = account.CurrentBalance,
                            Equity = account.CurrentEquity,
                            Margin = account.Margin,
                            FreeMargin = account.FreeMargin,
                            FloatingProfit = account.FloatingProfit,
                            Currency = account.Currency,
                            Timestamp = DateTime.UtcNow.ToString("o")
                        });
                    }
                    catch { }

                    result = new DeltaSyncResultDto
                    {
                        Success = true,
                        SyncType = syncType,
                        FillsFetched = fillsFetched,
                        OrdersFetched = ordersFetched,
                        PositionsFetched = positionsFetched,
                        TradesAggregated = tradesAggregated,
                        NewBalance = account.CurrentBalance,
                        NewEquity = account.CurrentEquity,
                        FloatingProfit = account.FloatingProfit,
                        Message = deltaAccount.SyncMessage,
                        CompletedAtUtc = DateTime.UtcNow
                    };
                }

                // Update SyncHistory record
                using (var db = new MyTradeLabContext())
                {
                    var hist = db.SyncHistories.FirstOrDefault(h => h.SyncHistoryId == syncHistory.SyncHistoryId);
                    if (hist != null)
                    {
                        hist.Status = "Completed";
                        hist.EndTimeUtc = DateTime.UtcNow;
                        hist.DealsFetched = result.FillsFetched;
                        hist.OrdersFetched = result.OrdersFetched;
                        hist.PositionsFetched = result.PositionsFetched;
                        hist.TradesAggregated = result.TradesAggregated;
                        db.SaveChanges();
                    }
                }

                return result;
            }
            catch (System.Data.Entity.Validation.DbEntityValidationException dbEx)
            {
                var errors = dbEx.EntityValidationErrors
                    .SelectMany(eve => eve.ValidationErrors.Select(ve => $"{eve.Entry.Entity.GetType().Name}.{ve.PropertyName}: {ve.ErrorMessage}"));
                string combinedMsg = "Validation failed: " + string.Join(" | ", errors);

                using (var db = new MyTradeLabContext())
                {
                    var hist = db.SyncHistories.FirstOrDefault(h => h.SyncHistoryId == syncHistory.SyncHistoryId);
                    if (hist != null)
                    {
                        hist.Status = "Failed";
                        hist.EndTimeUtc = DateTime.UtcNow;
                        hist.ErrorMessage = combinedMsg;
                        try { db.SaveChanges(); } catch { }
                    }

                    var deltaAcc = db.DeltaExchangeAccounts.FirstOrDefault(d => d.TradingAccountId == tradingAccountId);
                    if (deltaAcc != null)
                    {
                        deltaAcc.SyncStatus = "FAILED";
                        deltaAcc.SyncMessage = combinedMsg;
                        deltaAcc.UpdatedDateUtc = DateTime.UtcNow;
                        try { db.SaveChanges(); } catch { }
                    }
                }
                throw new InvalidOperationException(combinedMsg, dbEx);
            }
            catch (Exception ex)
            {
                using (var db = new MyTradeLabContext())
                {
                    var hist = db.SyncHistories.FirstOrDefault(h => h.SyncHistoryId == syncHistory.SyncHistoryId);
                    if (hist != null)
                    {
                        hist.Status = "Failed";
                        hist.EndTimeUtc = DateTime.UtcNow;
                        hist.ErrorMessage = ex.Message;
                        db.SaveChanges();
                    }

                    var deltaAcc = db.DeltaExchangeAccounts.FirstOrDefault(d => d.TradingAccountId == tradingAccountId);
                    if (deltaAcc != null)
                    {
                        deltaAcc.SyncStatus = "FAILED";
                        deltaAcc.SyncMessage = ex.Message;
                        deltaAcc.UpdatedDateUtc = DateTime.UtcNow;
                        db.SaveChanges();
                    }
                }
                throw;
            }
            finally
            {
                syncLock.Release();
            }
        }
    }
}
