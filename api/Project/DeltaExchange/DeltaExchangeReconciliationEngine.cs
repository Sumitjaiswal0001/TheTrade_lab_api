using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Project.DeltaExchange
{
    public class ReconciledDeltaTrade
    {
        public string PositionKey { get; set; }
        public string ProductSymbol { get; set; }
        public byte TradeType { get; set; } // 1=Buy/Long, 2=Sell/Short
        public decimal EntryVolume { get; set; }
        public decimal ExitVolume { get; set; }
        public decimal RemainingVolume { get; set; }
        public decimal WeightedAvgOpenPrice { get; set; }
        public decimal? WeightedAvgClosePrice { get; set; }
        public decimal? StopLoss { get; set; }
        public decimal? TakeProfit { get; set; }
        public DateTime OpenTimeUtc { get; set; }
        public DateTime? CloseTimeUtc { get; set; }
        public decimal GrossProfit { get; set; }
        public decimal Fee { get; set; }
        public decimal NetProfit { get; set; }
        public decimal? RMultiple { get; set; }
        public long? DurationSeconds { get; set; }
        public string SessionName { get; set; }
        public bool IsIncomplete { get; set; }
        public bool IsClosed { get; set; }
        public string ProviderPositionId { get; set; }
        public string ExitDetailsJson { get; set; }
        public List<DeltaFill> AssociatedFills { get; set; } = new List<DeltaFill>();
    }

    /// <summary>
    /// Delta Exchange Trade Reconciliation Engine.
    /// Ingests raw exchange fills, correlates partial executions by OrderId / ProductSymbol lifecycle,
    /// computes true Net PnL (Realized PnL - Total Fees), evaluates R-Multiples,
    /// and tags institutional trading sessions.
    /// </summary>
    public static class DeltaExchangeReconciliationEngine
    {
        public static readonly Dictionary<string, decimal> DefaultContractValues = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            { "XAUTUSD", 0.001m },
            { "PAXGUSD", 0.001m },
            { "BTCUSD", 0.001m },
            { "ETHUSD", 0.01m },
            { "SOLUSD", 0.1m },
            { "XRPUSD", 10.0m }
        };

        public static readonly Dictionary<string, decimal> DefaultFeeRates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            { "XAUTUSD", 0.0001m },
            { "PAXGUSD", 0.0001m },
            { "BTCUSD", 0.0005m },
            { "ETHUSD", 0.0005m },
            { "SOLUSD", 0.0005m }
        };

        public static List<ReconciledDeltaTrade> ReconcileFills(
            IEnumerable<DeltaFill> fills,
            IEnumerable<DeltaOrder> orders = null,
            Dictionary<string, decimal> productContractValues = null,
            decimal exchangeRate = 1.0m)
        {
            if (fills == null) return new List<ReconciledDeltaTrade>();

            var orderedFills = fills
                .OrderBy(f => f.ExecutionTimeUtc)
                .ThenBy(f => f.Id)
                .ToList();

            var orderLookup = new Dictionary<string, DeltaOrder>(StringComparer.OrdinalIgnoreCase);
            var ordersBySymbol = new Dictionary<string, List<DeltaOrder>>(StringComparer.OrdinalIgnoreCase);
            if (orders != null)
            {
                foreach (var ord in orders)
                {
                    if (!string.IsNullOrEmpty(ord.Id))
                    {
                        orderLookup[ord.Id] = ord;
                    }
                    if (!string.IsNullOrEmpty(ord.ProductSymbol))
                    {
                        if (!ordersBySymbol.TryGetValue(ord.ProductSymbol, out var symOrders))
                        {
                            symOrders = new List<DeltaOrder>();
                            ordersBySymbol[ord.ProductSymbol] = symOrders;
                        }
                        symOrders.Add(ord);
                    }
                }
            }

            // Group fills by ProductSymbol and construct position lifecycles using sequential netting
            var results = new List<ReconciledDeltaTrade>();
            var symbolGroups = orderedFills.GroupBy(f => f.ProductSymbol);

            foreach (var group in symbolGroups)
            {
                string symbol = group.Key;
                ReconciledDeltaTrade currentTrade = null;
                decimal currentPosition = 0m; // positive = long, negative = short
                decimal totalCost = 0m;
                decimal totalExitCost = 0m;

                foreach (var fill in group)
                {
                    decimal fillSize = fill.Size;
                    decimal fillPrice = fill.Price;
                    decimal fillFee = fill.Fee != 0m ? fill.Fee : (fill.Commission ?? 0m);
                    if (fillFee == 0m && !string.IsNullOrEmpty(fill.OrderId) && orderLookup.TryGetValue(fill.OrderId, out var ordForFee) && ordForFee.PaidCommission.HasValue && ordForFee.PaidCommission.Value > 0m)
                    {
                        fillFee = ordForFee.PaidCommission.Value;
                    }
                    if (fillFee == 0m && fillPrice > 0m && fillSize > 0m && productContractValues != null)
                    {
                        decimal contractVal = 1.0m;
                        if (productContractValues.TryGetValue(symbol, out decimal cv) && cv > 0m)
                        {
                            contractVal = cv;
                        }
                        decimal feeRate = 0.0001m;
                        if (DefaultFeeRates.TryGetValue(symbol, out decimal rate))
                        {
                            feeRate = rate;
                        }
                        decimal gstMultiplier = exchangeRate > 1.0m ? 1.18m : 1.0m;
                        fillFee = fillPrice * fillSize * contractVal * feeRate * gstMultiplier;
                    }
                    bool isBuy = string.Equals(fill.Side, "buy", StringComparison.OrdinalIgnoreCase);
                    decimal signedFill = isBuy ? fillSize : -fillSize;

                    // If position is flat, start a new trade lifecycle
                    if (currentPosition == 0m)
                    {
                        currentTrade = new ReconciledDeltaTrade
                        {
                            PositionKey = $"DELTA_{symbol}_{fill.Id}",
                            ProductSymbol = symbol,
                            TradeType = isBuy ? (byte)1 : (byte)2,
                            EntryVolume = fillSize,
                            WeightedAvgOpenPrice = fillPrice,
                            OpenTimeUtc = fill.ExecutionTimeUtc,
                            Fee = fillFee * exchangeRate,
                            GrossProfit = fill.RealizedPnl * exchangeRate,
                            AssociatedFills = new List<DeltaFill> { fill },
                            ProviderPositionId = fill.OrderId?.ToString() ?? fill.Id.ToString()
                        };

                        if (!string.IsNullOrEmpty(fill.OrderId) && orderLookup.TryGetValue(fill.OrderId, out var matchedOrder))
                        {
                            ApplyOrderSlTp(currentTrade, matchedOrder);
                        }

                        currentPosition = signedFill;
                        totalCost = fillSize * fillPrice;
                        totalExitCost = 0m;
                        continue;
                    }

                    // Check if fill is adding to the existing position (scaling in)
                    bool isSameDirection = (currentPosition > 0 && isBuy) || (currentPosition < 0 && !isBuy);
                    if (isSameDirection)
                    {
                        currentTrade.EntryVolume += fillSize;
                        totalCost += fillSize * fillPrice;
                        if (currentTrade.EntryVolume > 0)
                        {
                            currentTrade.WeightedAvgOpenPrice = Math.Round(totalCost / currentTrade.EntryVolume, 4);
                        }
                        currentTrade.Fee += fillFee * exchangeRate;
                        currentTrade.GrossProfit += fill.RealizedPnl * exchangeRate;
                        currentTrade.AssociatedFills.Add(fill);
                        currentPosition += signedFill;
                        continue;
                    }

                    // Fill is reducing or closing existing position (scaling out / exit)
                    decimal closingSize = Math.Min(Math.Abs(currentPosition), fillSize);
                    decimal closeFeeShare = (fillSize > 0m && closingSize < fillSize)
                        ? Math.Round(fillFee * (closingSize / fillSize), 6)
                        : fillFee;
                    decimal openFeeShare = fillFee - closeFeeShare;

                    currentTrade.ExitVolume += closingSize;
                    currentTrade.Fee += closeFeeShare * exchangeRate;
                    totalExitCost += closingSize * fillPrice;

                    decimal exitPnl = fill.RealizedPnl * exchangeRate;
                    if (exitPnl == 0m && currentTrade.WeightedAvgOpenPrice > 0m)
                    {
                        decimal contractVal = 1.0m;
                        if (productContractValues != null && productContractValues.TryGetValue(symbol, out decimal cv) && cv > 0m)
                        {
                            contractVal = cv;
                        }

                        bool isLongTrade = currentTrade.TradeType == 1;
                        decimal pnlInQuotedCurrency = isLongTrade
                            ? (fillPrice - currentTrade.WeightedAvgOpenPrice) * closingSize * contractVal
                            : (currentTrade.WeightedAvgOpenPrice - fillPrice) * closingSize * contractVal;

                        exitPnl = pnlInQuotedCurrency * exchangeRate;
                    }
                    currentTrade.GrossProfit += exitPnl;
                    currentTrade.AssociatedFills.Add(fill);
                    if (!string.IsNullOrEmpty(fill.OrderId) && orderLookup.TryGetValue(fill.OrderId, out var exitOrder))
                    {
                        ApplyOrderSlTp(currentTrade, exitOrder);
                    }

                    if (currentTrade.ExitVolume > 0)
                    {
                        currentTrade.WeightedAvgClosePrice = Math.Round(totalExitCost / currentTrade.ExitVolume, 4);
                    }

                    currentTrade.CloseTimeUtc = fill.ExecutionTimeUtc;
                    decimal prevPosition = currentPosition;
                    currentPosition += signedFill;

                    // If position is now flat or flipped (sign changed), close the current trade lifecycle.
                    // Partial exits retain the same position sign and continue accumulating into currentTrade.
                    if (Math.Abs(currentPosition) < 0.000001m)
                    {
                        EnrichSlTpFromOrders(currentTrade, ordersBySymbol);
                        FinalizeTradeLifecycle(currentTrade);
                        results.Add(currentTrade);
                        currentTrade = null;
                        currentPosition = 0m;
                        totalCost = 0m;
                        totalExitCost = 0m;
                    }
                    else if ((prevPosition > 0m && currentPosition < 0m) || (prevPosition < 0m && currentPosition > 0m))
                    {
                        // Position flipped - close existing trade and open new one with remaining size
                        EnrichSlTpFromOrders(currentTrade, ordersBySymbol);
                        FinalizeTradeLifecycle(currentTrade);
                        results.Add(currentTrade);

                        decimal leftoverSize = Math.Abs(currentPosition);
                        currentTrade = new ReconciledDeltaTrade
                        {
                            PositionKey = $"DELTA_{symbol}_{fill.Id}",
                            ProductSymbol = symbol,
                            TradeType = isBuy ? (byte)1 : (byte)2,
                            EntryVolume = leftoverSize,
                            WeightedAvgOpenPrice = fillPrice,
                            OpenTimeUtc = fill.ExecutionTimeUtc,
                            Fee = openFeeShare * exchangeRate,
                            GrossProfit = 0m,
                            AssociatedFills = new List<DeltaFill> { fill },
                            ProviderPositionId = fill.OrderId?.ToString() ?? fill.Id.ToString()
                        };
                        totalCost = leftoverSize * fillPrice;
                        totalExitCost = 0m;
                    }
                }

                // If still open at the end, finalize open/partially-closed trade
                if (currentTrade != null)
                {
                    currentTrade.RemainingVolume = Math.Abs(currentPosition);
                    currentTrade.IsIncomplete = currentTrade.ExitVolume <= 0m;
                    currentTrade.IsClosed = false;
                    EnrichSlTpFromOrders(currentTrade, ordersBySymbol);
                    FinalizeTradeLifecycle(currentTrade);
                    results.Add(currentTrade);
                }
            }

            return results;
        }

        private static void ApplyOrderSlTp(ReconciledDeltaTrade trade, DeltaOrder order)
        {
            if (trade == null || order == null) return;

            bool isLong = trade.TradeType == 1;

            if (!trade.StopLoss.HasValue || trade.StopLoss.Value <= 0m)
            {
                if (order.BracketStopLossPrice.HasValue && order.BracketStopLossPrice.Value > 0m)
                    trade.StopLoss = order.BracketStopLossPrice.Value;
                else if (order.BracketStopLossLimitPrice.HasValue && order.BracketStopLossLimitPrice.Value > 0m)
                    trade.StopLoss = order.BracketStopLossLimitPrice.Value;
                else if (string.Equals(order.StopOrderType, "stop_loss_order", StringComparison.OrdinalIgnoreCase) && order.StopPrice.HasValue && order.StopPrice.Value > 0m)
                    trade.StopLoss = order.StopPrice.Value;
                else if (string.IsNullOrWhiteSpace(order.StopOrderType) && order.StopPrice.HasValue && order.StopPrice.Value > 0m && trade.WeightedAvgOpenPrice > 0m)
                {
                    bool looksLikeSl = isLong ? order.StopPrice.Value < trade.WeightedAvgOpenPrice : order.StopPrice.Value > trade.WeightedAvgOpenPrice;
                    if (looksLikeSl) trade.StopLoss = order.StopPrice.Value;
                }
            }

            if (!trade.TakeProfit.HasValue || trade.TakeProfit.Value <= 0m)
            {
                if (order.BracketTakeProfitPrice.HasValue && order.BracketTakeProfitPrice.Value > 0m)
                    trade.TakeProfit = order.BracketTakeProfitPrice.Value;
                else if (order.BracketTakeProfitLimitPrice.HasValue && order.BracketTakeProfitLimitPrice.Value > 0m)
                    trade.TakeProfit = order.BracketTakeProfitLimitPrice.Value;
                else if (string.Equals(order.StopOrderType, "take_profit_order", StringComparison.OrdinalIgnoreCase) && (order.StopPrice.HasValue || order.LimitPrice.HasValue))
                    trade.TakeProfit = order.StopPrice ?? order.LimitPrice;
                else if (string.IsNullOrWhiteSpace(order.StopOrderType) && order.StopPrice.HasValue && order.StopPrice.Value > 0m && trade.WeightedAvgOpenPrice > 0m)
                {
                    bool looksLikeTp = isLong ? order.StopPrice.Value > trade.WeightedAvgOpenPrice : order.StopPrice.Value < trade.WeightedAvgOpenPrice;
                    if (looksLikeTp) trade.TakeProfit = order.StopPrice.Value;
                }
            }
        }

        private static void EnrichSlTpFromOrders(ReconciledDeltaTrade trade, Dictionary<string, List<DeltaOrder>> ordersBySymbol)
        {
            if (trade == null || ordersBySymbol == null || string.IsNullOrEmpty(trade.ProductSymbol)) return;
            if (!ordersBySymbol.TryGetValue(trade.ProductSymbol, out var symOrders) || symOrders.Count == 0) return;

            DateTime windowStart = trade.OpenTimeUtc.AddMinutes(-5);
            DateTime windowEnd = (trade.CloseTimeUtc ?? DateTime.UtcNow).AddMinutes(5);
            bool isLong = trade.TradeType == 1;

            foreach (var ord in symOrders)
            {
                if (!DateTime.TryParse(ord.CreatedAt, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var ordTime))
                    continue;
                var ordUtc = DateTime.SpecifyKind(ordTime, DateTimeKind.Utc);
                if (ordUtc < windowStart || ordUtc > windowEnd) continue;

                ApplyOrderSlTp(trade, ord);

                decimal? triggerPrice = (ord.StopPrice.HasValue && ord.StopPrice.Value > 0m)
                    ? ord.StopPrice.Value
                    : (ord.ReduceOnly == true && ord.LimitPrice.HasValue && ord.LimitPrice.Value > 0m ? ord.LimitPrice.Value : (decimal?)null);

                // Fallback for protective orders missing stop_order_type label: classify by side & trigger relative to entry
                if (triggerPrice.HasValue && triggerPrice.Value > 0m)
                {
                    bool isClosingSide = isLong
                        ? string.Equals(ord.Side, "sell", StringComparison.OrdinalIgnoreCase)
                        : string.Equals(ord.Side, "buy", StringComparison.OrdinalIgnoreCase);

                    if (isClosingSide)
                    {
                        bool looksLikeSl = isLong ? triggerPrice.Value < trade.WeightedAvgOpenPrice : triggerPrice.Value > trade.WeightedAvgOpenPrice;
                        if (looksLikeSl && (!trade.StopLoss.HasValue || trade.StopLoss.Value <= 0m))
                            trade.StopLoss = triggerPrice.Value;
                        else if (!looksLikeSl && (!trade.TakeProfit.HasValue || trade.TakeProfit.Value <= 0m))
                            trade.TakeProfit = triggerPrice.Value;
                    }
                }
            }
        }

        private static void FinalizeTradeLifecycle(ReconciledDeltaTrade trade)
        {
            trade.Fee = Math.Round(trade.Fee, 2);
            if (trade.ExitVolume <= 0m && !trade.IsClosed)
            {
                // Open trade with zero realized exits: keep realized PnL strictly at 0
                trade.GrossProfit = 0m;
                trade.NetProfit = 0m;
            }
            else
            {
                trade.GrossProfit = Math.Round(trade.GrossProfit, 2);
                trade.NetProfit = Math.Round(trade.GrossProfit - trade.Fee, 2);
            }

            if (trade.CloseTimeUtc.HasValue && trade.RemainingVolume <= 0.000001m && trade.ExitVolume > 0m)
            {
                trade.DurationSeconds = (long)Math.Max(0, (trade.CloseTimeUtc.Value - trade.OpenTimeUtc).TotalSeconds);
                trade.IsClosed = true;
            }

            trade.SessionName = TradeReconciliationEngine.DetermineTradingSession(trade.OpenTimeUtc);

            if (trade.StopLoss.HasValue && trade.WeightedAvgClosePrice.HasValue)
            {
                trade.RMultiple = TradeReconciliationEngine.CalculateRMultiple(
                    trade.TradeType,
                    trade.WeightedAvgOpenPrice,
                    trade.WeightedAvgClosePrice.Value,
                    trade.StopLoss.Value
                );
            }

            var exitSummaries = trade.AssociatedFills.Select(f => new
            {
                f.Id,
                f.OrderId,
                f.Side,
                f.Size,
                f.Price,
                f.Fee,
                f.RealizedPnl,
                f.Role,
                ExecutionTimeUtc = f.ExecutionTimeUtc.ToString("o")
            });
            trade.ExitDetailsJson = JsonConvert.SerializeObject(exitSummaries);
        }
    }
}
