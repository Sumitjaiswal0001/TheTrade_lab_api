using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Project;
using Project.MetaApi;

namespace ProjectAPI.Services.MetaApi
{
    public class SyncResultDto
    {
        public bool Success { get; set; }
        public string SyncType { get; set; } // Initial or Incremental
        public int DealsFetched { get; set; }
        public int OrdersFetched { get; set; }
        public int PositionsFetched { get; set; }
        public int TradesAggregated { get; set; }
        public decimal NewBalance { get; set; }
        public decimal NewEquity { get; set; }
        public decimal FloatingProfit { get; set; }
        public string Message { get; set; }
        public DateTime CompletedAtUtc { get; set; }
    }

    public class MetaApiSyncService
    {
        private static readonly ConcurrentDictionary<int, SemaphoreSlim> AccountSyncLocks = new ConcurrentDictionary<int, SemaphoreSlim>();
        private readonly IMetaApiService _metaApiService;

        public MetaApiSyncService(IMetaApiService metaApiService = null)
        {
            _metaApiService = metaApiService ?? new MetaApiService();
        }

        private static SemaphoreSlim GetAccountLock(int tradingAccountId)
        {
            return AccountSyncLocks.GetOrAdd(tradingAccountId, _ => new SemaphoreSlim(1, 1));
        }

        public async Task<SyncResultDto> SynchronizeAccountAsync(int staffLoginId, int tradingAccountId, bool forceInitial = false, bool isSuperAdmin = false)
        {
            var syncLock = GetAccountLock(tradingAccountId);
            bool lockAcquired = await syncLock.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            if (!lockAcquired)
            {
                throw new InvalidOperationException("A synchronization process is already actively running for this trading account. Please wait for it to complete.");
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
                SyncResultDto result;
                using (var db = new MyTradeLabContext())
                {
                    var account = db.TradingAccounts.FirstOrDefault(a => a.TradingAccountId == tradingAccountId);
                    if (account == null) throw new KeyNotFoundException("Trading account not found.");
                    if (!isSuperAdmin && account.CreatedBy != staffLoginId)
                    {
                        throw new UnauthorizedAccessException("Access denied. You do not own this account.");
                    }

                    var metaAccount = db.MetaApiAccounts.FirstOrDefault(m => m.TradingAccountId == tradingAccountId);
                    if (metaAccount == null || string.IsNullOrWhiteSpace(metaAccount.MetaApiAccountId))
                    {
                        throw new InvalidOperationException("Account is not linked to MetaApi Cloud.");
                    }

                    syncHistory.MetaApiAccountId = metaAccount.MetaApiAccountId;
                    metaAccount.SyncStatus = "SYNCING";
                    metaAccount.SyncMessage = "Synchronizing broker data...";
                    db.SaveChanges();

                    string metaAccountId = metaAccount.MetaApiAccountId;
                    string region = metaAccount.Region ?? "new-york";

                    // 1. Verify account deployment and connection state
                    var metaState = await _metaApiService.GetAccountAsync(metaAccountId).ConfigureAwait(false);
                    if (metaState == null)
                    {
                        throw new InvalidOperationException("MetaApi account status could not be verified with provider.");
                    }

                    metaAccount.State = metaState.State ?? metaAccount.State;
                    metaAccount.ConnectionStatus = metaState.ConnectionStatus ?? metaAccount.ConnectionStatus;
                    account.ConnectionStatus = metaAccount.ConnectionStatus;

                    if (metaAccount.ConnectionStatus != "CONNECTED")
                    {
                        // Trigger deployment if undeployed or draft
                        if (metaAccount.State != "DEPLOYED" && metaAccount.State != "DEPLOYING")
                        {
                            await _metaApiService.DeployAccountAsync(metaAccountId).ConfigureAwait(false);
                            metaAccount.State = "DEPLOYING";
                        }
                        db.SaveChanges();
                        throw new InvalidOperationException($"MetaApi terminal is {metaAccount.ConnectionStatus} ({metaAccount.State}). Terminal is currently connecting to the broker server. Please retry in a few moments.");
                    }

                    // 2. Fetch live account balance, equity, leverage, margin
                    var accInfo = await _metaApiService.GetAccountInformationAsync(metaAccountId, region).ConfigureAwait(false);
                    if (accInfo != null)
                    {
                        account.CurrentBalance = accInfo.Balance;
                        account.CurrentEquity = accInfo.Equity;
                        account.Margin = accInfo.Margin;
                        account.FreeMargin = accInfo.FreeMargin;
                        account.MarginLevel = accInfo.MarginLevel;
                        account.Leverage = accInfo.Leverage;
                        if (!string.IsNullOrWhiteSpace(accInfo.Currency)) account.Currency = accInfo.Currency;
                        if (!string.IsNullOrWhiteSpace(accInfo.Broker)) account.Broker = accInfo.Broker;
                    }

                    // 3. Determine time boundaries for sync
                    DateTime syncEndTime = DateTime.UtcNow;
                    DateTime syncStartTime;

                    if (forceInitial || !metaAccount.LastDealSyncUtc.HasValue)
                    {
                        syncType = "Initial";
                        syncStartTime = DateTime.UtcNow.AddYears(-5); // Inception lookback
                    }
                    else
                    {
                        syncType = "Incremental";
                        // 2-hour bounded overlap to catch late-arriving broker adjustments / settlement deals
                        syncStartTime = metaAccount.LastDealSyncUtc.Value.AddHours(-2);
                    }
                    syncHistory.SyncType = syncType;

                    // 4. Paginated Historical Deals Retrieval
                    int pageSize = MetaApiConfiguration.GetHistoryPageSize();
                    int offset = 0;
                    var allFetchedDeals = new List<MetaApiDealDto>();

                    while (true)
                    {
                        var page = await _metaApiService.GetHistoricalDealsAsync(
                            metaAccountId, region, syncStartTime, syncEndTime, offset, pageSize).ConfigureAwait(false);

                        if (page == null || page.Count == 0) break;
                        allFetchedDeals.AddRange(page);

                        if (page.Count < pageSize) break; // Reached last page
                        offset += page.Count;
                    }

                    // 5. Paginated Historical Orders Retrieval
                    offset = 0;
                    var allFetchedOrders = new List<MetaApiOrderDto>();
                    while (true)
                    {
                        var page = await _metaApiService.GetHistoricalOrdersAsync(
                            metaAccountId, region, syncStartTime, syncEndTime, offset, pageSize).ConfigureAwait(false);

                        if (page == null || page.Count == 0) break;
                        allFetchedOrders.AddRange(page);

                        if (page.Count < pageSize) break;
                        offset += page.Count;
                    }

                    // 6. Current Open Positions & Pending Orders Retrieval
                    var activePositions = await _metaApiService.GetPositionsAsync(metaAccountId, region).ConfigureAwait(false) ?? new List<MetaApiPositionDto>();
                    var pendingOrders = await _metaApiService.GetOrdersAsync(metaAccountId, region).ConfigureAwait(false) ?? new List<MetaApiOrderDto>();

                    // 7. Persist raw Mt5Deal records (idempotent / duplicate-prevented)
                    var existingDealTickets = new HashSet<long>(
                        db.Mt5Deals.Where(d => d.TradingAccountId == tradingAccountId).Select(d => d.DealTicket));

                    int newDealsCount = 0;
                    foreach (var d in allFetchedDeals)
                    {
                        if (long.TryParse(d.Id, out long dealTicket))
                        {
                            if (!existingDealTickets.Contains(dealTicket))
                            {
                                long posTicket = 0;
                                if (!string.IsNullOrWhiteSpace(d.PositionId)) long.TryParse(d.PositionId, out posTicket);
                                long ordTicket = 0;
                                if (!string.IsNullOrWhiteSpace(d.OrderId)) long.TryParse(d.OrderId, out ordTicket);

                                var dealEntity = new Mt5Deal
                                {
                                    DealTicket = dealTicket,
                                    TradingAccountId = tradingAccountId,
                                    MetaApiAccountId = metaAccountId,
                                    PositionTicket = posTicket,
                                    OrderTicket = ordTicket > 0 ? (long?)ordTicket : null,
                                    Symbol = d.Symbol ?? "UNKNOWN",
                                    DealType = d.Type ?? "DEAL_TYPE_BUY",
                                    EntryType = d.EntryType ?? "DEAL_ENTRY_IN",
                                    Volume = d.Volume,
                                    Price = d.Price,
                                    Profit = d.Profit,
                                    Commission = d.Commission,
                                    Swap = d.Swap,
                                    Fee = d.Fee.GetValueOrDefault(0m),
                                    ExecutionTimeUtc = d.Time.ToUniversalTime(),
                                    Magic = d.Magic,
                                    Reason = d.Reason,
                                    Comment = d.Comment,
                                    Source = "MetaApi",
                                    CreatedDateUtc = DateTime.UtcNow
                                };

                                db.Mt5Deals.Add(dealEntity);
                                existingDealTickets.Add(dealTicket);
                                newDealsCount++;
                            }
                        }
                    }

                    // 8. Persist raw Mt5Order records
                    var existingOrderTickets = new HashSet<long>(
                        db.Mt5Orders.Where(o => o.TradingAccountId == tradingAccountId).Select(o => o.OrderTicket));

                    int newOrdersCount = 0;
                    foreach (var o in allFetchedOrders.Concat(pendingOrders))
                    {
                        if (long.TryParse(o.Id, out long ordTicket))
                        {
                            if (!existingOrderTickets.Contains(ordTicket))
                            {
                                long posTicket = 0;
                                if (!string.IsNullOrWhiteSpace(o.PositionId)) long.TryParse(o.PositionId, out posTicket);

                                var orderEntity = new Mt5Order
                                {
                                    OrderTicket = ordTicket,
                                    TradingAccountId = tradingAccountId,
                                    MetaApiAccountId = metaAccountId,
                                    PositionTicket = posTicket > 0 ? (long?)posTicket : null,
                                    Symbol = o.Symbol ?? "UNKNOWN",
                                    OrderType = o.Type ?? "ORDER_TYPE_BUY",
                                    OrderState = o.State ?? "ORDER_STATE_FILLED",
                                    VolumeInitial = o.Volume,
                                    VolumeCurrent = o.CurrentVolume,
                                    OpenPrice = o.OpenPrice,
                                    CurrentPrice = o.CurrentPrice,
                                    StopLoss = o.StopLoss,
                                    TakeProfit = o.TakeProfit,
                                    SetupTimeUtc = o.Time.ToUniversalTime(),
                                    DoneTimeUtc = o.DoneTime?.ToUniversalTime(),
                                    ExpirationTimeUtc = o.ExpirationTime?.ToUniversalTime(),
                                    Reason = o.Reason,
                                    Comment = o.Comment,
                                    Source = "MetaApi",
                                    CreatedDateUtc = DateTime.UtcNow
                                };

                                db.Mt5Orders.Add(orderEntity);
                                existingOrderTickets.Add(ordTicket);
                                newOrdersCount++;
                            }
                        }
                    }

                    // 9. Reconcile Active Positions table
                    var existingPositions = db.Mt5Positions.Where(p => p.TradingAccountId == tradingAccountId).ToList();
                    db.Mt5Positions.RemoveRange(existingPositions); // Refresh active snapshot safely

                    decimal totalFloating = 0m;
                    foreach (var pos in activePositions)
                    {
                        if (long.TryParse(pos.Id, out long posTicket))
                        {
                            totalFloating += pos.Profit;
                            var posEntity = new Mt5Position
                            {
                                PositionTicket = posTicket,
                                TradingAccountId = tradingAccountId,
                                MetaApiAccountId = metaAccountId,
                                Symbol = pos.Symbol ?? "UNKNOWN",
                                PositionType = pos.Type ?? "POSITION_TYPE_BUY",
                                Volume = pos.Volume,
                                OpenPrice = pos.OpenPrice,
                                CurrentPrice = pos.CurrentPrice,
                                StopLoss = pos.StopLoss,
                                TakeProfit = pos.TakeProfit,
                                FloatingProfit = pos.Profit,
                                RealizedProfit = pos.RealizedProfit.GetValueOrDefault(0m),
                                Swap = pos.Swap,
                                OpenTimeUtc = pos.Time.ToUniversalTime(),
                                UpdateTimeUtc = pos.UpdateTime?.ToUniversalTime(),
                                Magic = pos.Magic,
                                Comment = pos.Comment,
                                Source = "MetaApi",
                                UpdatedDateUtc = DateTime.UtcNow
                            };
                            db.Mt5Positions.Add(posEntity);
                        }
                    }

                    account.FloatingProfit = totalFloating;

                    // Save raw records first to ensure consistency
                    db.SaveChanges();

                    // 10. Run Trade Aggregation Engine across all deals and orders for this account
                    var allAccountDeals = db.Mt5Deals
                        .Where(d => d.TradingAccountId == tradingAccountId)
                        .ToList();

                    var allAccountOrders = db.Mt5Orders
                        .Where(o => o.TradingAccountId == tradingAccountId)
                        .ToList();

                    var aggregatedTrades = MetaApiTradeAggregationEngine.AggregateDeals(allAccountDeals, allAccountOrders);

                    // Reconcile aggregated trades into Trade journal table
                    var existingTrades = db.Trades
                        .Where(t => t.TradingAccountId == tradingAccountId && t.Source == "MetaApi")
                        .ToList();

                    var existingTradeByPos = existingTrades
                        .Where(t => t.PositionTicket.HasValue)
                        .ToDictionary(t => t.PositionTicket.Value);

                    int tradesCreatedOrUpdated = 0;
                    foreach (var agg in aggregatedTrades)
                    {
                        if (existingTradeByPos.TryGetValue(agg.PositionTicket, out var existingTrade))
                        {
                            // Update trade with latest aggregated values
                            existingTrade.Symbol = agg.Symbol;
                            existingTrade.TradeType = agg.TradeType;
                            existingTrade.Volume = agg.EntryVolume > 0 ? agg.EntryVolume : agg.ExitVolume;
                            existingTrade.OpenPrice = agg.WeightedAvgOpenPrice;
                            existingTrade.ClosePrice = agg.WeightedAvgClosePrice;
                            existingTrade.StopLoss = agg.StopLoss;
                            existingTrade.TakeProfit = agg.TakeProfit;
                            existingTrade.OpenTime = agg.OpenTimeUtc;
                            existingTrade.CloseTime = agg.CloseTimeUtc;
                            existingTrade.Commission = agg.Commission;
                            existingTrade.Swap = agg.Swap;
                            existingTrade.Fee = agg.Fee;
                            existingTrade.GrossProfit = agg.GrossProfit;
                            existingTrade.NetProfit = agg.NetProfit;
                            existingTrade.RMultiple = agg.RMultiple;
                            existingTrade.TradeDurationSeconds = agg.DurationSeconds;
                            existingTrade.EntryVolume = agg.EntryVolume;
                            existingTrade.ExitVolume = agg.ExitVolume;
                            existingTrade.RemainingVolume = agg.RemainingVolume;
                            existingTrade.IsIncomplete = agg.IsIncomplete;
                            existingTrade.IsAggregated = true;
                            existingTrade.SessionName = agg.SessionName;
                            existingTrade.ExitDetailsJson = agg.ExitDetailsJson;
                            existingTrade.UpdatedBy = staffLoginId;
                            existingTrade.UpdatedDate = DateTime.UtcNow;
                        }
                        else
                        {
                            var newTrade = new Trade
                            {
                                TradingAccountId = tradingAccountId,
                                PositionTicket = agg.PositionTicket,
                                TicketId = agg.PositionTicket,
                                Symbol = agg.Symbol,
                                TradeType = agg.TradeType,
                                Volume = agg.EntryVolume > 0 ? agg.EntryVolume : agg.ExitVolume,
                                OpenPrice = agg.WeightedAvgOpenPrice,
                                ClosePrice = agg.WeightedAvgClosePrice,
                                StopLoss = agg.StopLoss,
                                TakeProfit = agg.TakeProfit,
                                OpenTime = agg.OpenTimeUtc,
                                CloseTime = agg.CloseTimeUtc,
                                Commission = agg.Commission,
                                Swap = agg.Swap,
                                Fee = agg.Fee,
                                GrossProfit = agg.GrossProfit,
                                NetProfit = agg.NetProfit,
                                RMultiple = agg.RMultiple,
                                TradeDurationSeconds = agg.DurationSeconds,
                                EntryVolume = agg.EntryVolume,
                                ExitVolume = agg.ExitVolume,
                                RemainingVolume = agg.RemainingVolume,
                                IsIncomplete = agg.IsIncomplete,
                                IsAggregated = true,
                                Source = "MetaApi",
                                SessionName = agg.SessionName,
                                ExitDetailsJson = agg.ExitDetailsJson,
                                Status = (byte)Project.Status.Active,
                                CreatedBy = staffLoginId,
                                CreatedDate = DateTime.UtcNow,
                                UpdatedBy = staffLoginId,
                                UpdatedDate = DateTime.UtcNow
                            };
                            db.Trades.Add(newTrade);
                        }
                        tradesCreatedOrUpdated++;
                    }

                    // 11. Create Equity / Balance Snapshot
                    var snapshot = new AccountSnapshot
                    {
                        TradingAccountId = tradingAccountId,
                        SnapshotTimeUtc = DateTime.UtcNow,
                        Balance = account.CurrentBalance,
                        Equity = account.CurrentEquity,
                        Margin = account.Margin,
                        FreeMargin = account.FreeMargin,
                        MarginLevel = account.MarginLevel,
                        FloatingProfit = account.FloatingProfit,
                        Source = "MetaApi"
                    };
                    db.AccountSnapshots.Add(snapshot);

                    // 12. Update Checkpoints and Status
                    DateTime? maxDealTime = allAccountDeals.Count > 0 ? allAccountDeals.Max(d => (DateTime?)d.ExecutionTimeUtc) : null;
                    DateTime? maxOrderTime = allAccountOrders.Count > 0 ? allAccountOrders.Max(o => (DateTime?)o.SetupTimeUtc) : null;

                    metaAccount.LastSyncTimeUtc = DateTime.UtcNow;
                    metaAccount.LastDealSyncUtc = maxDealTime ?? syncEndTime;
                    metaAccount.LastOrderSyncUtc = maxOrderTime ?? syncEndTime;
                    metaAccount.SyncStatus = "SUCCESS";
                    metaAccount.SyncMessage = $"Synchronized successfully. {aggregatedTrades.Count} consolidated trades.";
                    metaAccount.UpdatedDateUtc = DateTime.UtcNow;

                    account.LastSyncTimeUtc = DateTime.UtcNow;
                    account.UpdatedDate = DateTime.UtcNow;

                    // Complete sync history record
                    syncHistory.EndTimeUtc = DateTime.UtcNow;
                    syncHistory.Status = "Completed";
                    syncHistory.DealsFetched = allFetchedDeals.Count;
                    syncHistory.OrdersFetched = allFetchedOrders.Count;
                    syncHistory.PositionsFetched = activePositions.Count;
                    syncHistory.TradesAggregated = aggregatedTrades.Count;

                    db.SaveChanges();

                    result = new SyncResultDto
                    {
                        Success = true,
                        SyncType = syncType,
                        DealsFetched = allFetchedDeals.Count,
                        OrdersFetched = allFetchedOrders.Count,
                        PositionsFetched = activePositions.Count,
                        TradesAggregated = aggregatedTrades.Count,
                        NewBalance = account.CurrentBalance,
                        NewEquity = account.CurrentEquity,
                        FloatingProfit = account.FloatingProfit,
                        Message = $"Account #{account.AccountNumber} synchronized. {aggregatedTrades.Count} consolidated trades reconciled.",
                        CompletedAtUtc = DateTime.UtcNow
                    };
                }

                return result;
            }
            catch (Exception ex)
            {
                using (var errDb = new MyTradeLabContext())
                {
                    var meta = errDb.MetaApiAccounts.FirstOrDefault(m => m.TradingAccountId == tradingAccountId);
                    if (meta != null)
                    {
                        meta.SyncStatus = "ERROR";
                        meta.SyncMessage = ex.Message;
                        meta.UpdatedDateUtc = DateTime.UtcNow;
                    }

                    var hist = errDb.SyncHistories.FirstOrDefault(h => h.SyncHistoryId == syncHistory.SyncHistoryId);
                    if (hist != null)
                    {
                        hist.EndTimeUtc = DateTime.UtcNow;
                        hist.Status = "Failed";
                        hist.ErrorMessage = ex.Message;
                    }
                    errDb.SaveChanges();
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
