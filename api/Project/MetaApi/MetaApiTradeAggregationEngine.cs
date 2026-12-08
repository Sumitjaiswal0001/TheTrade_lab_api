using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Project.MetaApi
{
    public class AggregatedDealDetail
    {
        public long DealTicket { get; set; }
        public string EntryType { get; set; } // DEAL_ENTRY_IN, DEAL_ENTRY_OUT, etc.
        public string DealType { get; set; }
        public decimal Volume { get; set; }
        public decimal Price { get; set; }
        public decimal Profit { get; set; }
        public decimal Commission { get; set; }
        public decimal Swap { get; set; }
        public decimal Fee { get; set; }
        public DateTime ExecutionTimeUtc { get; set; }
        public string Comment { get; set; }
    }

    public class AggregatedTradeResult
    {
        public long PositionTicket { get; set; }
        public string Symbol { get; set; }
        public byte TradeType { get; set; } // 1=Buy, 2=Sell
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
        public decimal Commission { get; set; }
        public decimal Swap { get; set; }
        public decimal Fee { get; set; }
        public decimal NetProfit { get; set; }
        public decimal? RMultiple { get; set; }
        public long? DurationSeconds { get; set; }
        public string SessionName { get; set; }
        public bool IsIncomplete { get; set; }
        public bool IsClosed { get; set; }
        public List<AggregatedDealDetail> DealDetails { get; set; } = new List<AggregatedDealDetail>();
        public string ExitDetailsJson { get; set; }
    }

    /// <summary>
    /// Institutional MT5 Trade Aggregation Engine.
    /// Aggregates raw MT5 broker deals into consolidated economic trades.
    /// Handles scale-in, partial close scale-out, netting, hedging, and reversals.
    /// Non-trading transactions (deposits/withdrawals) are strictly separated.
    /// </summary>
    public static class MetaApiTradeAggregationEngine
    {
        public static bool IsTradingDeal(string dealType)
        {
            if (string.IsNullOrWhiteSpace(dealType)) return false;
            string dt = dealType.Trim().ToUpperInvariant();
            return dt == "DEAL_TYPE_BUY" || dt == "DEAL_TYPE_SELL" || dt == "0" || dt == "1";
        }

        public static List<AggregatedTradeResult> AggregateDeals(
            IEnumerable<Mt5Deal> rawDeals,
            IEnumerable<Mt5Order> relatedOrders = null)
        {
            if (rawDeals == null) return new List<AggregatedTradeResult>();

            // 1. Filter out balance, credit, and charge deals (separate non-trading transactions)
            var tradingDeals = rawDeals
                .Where(d => IsTradingDeal(d.DealType) && d.PositionTicket > 0)
                .OrderBy(d => d.ExecutionTimeUtc)
                .ThenBy(d => d.DealTicket)
                .ToList();

            // Index orders by PositionTicket for StopLoss and TakeProfit extraction
            var orderLookup = new Dictionary<long, List<Mt5Order>>();
            if (relatedOrders != null)
            {
                foreach (var ord in relatedOrders.Where(o => o.PositionTicket.HasValue && o.PositionTicket.Value > 0))
                {
                    long posId = ord.PositionTicket.Value;
                    if (!orderLookup.TryGetValue(posId, out var ordList))
                    {
                        ordList = new List<Mt5Order>();
                        orderLookup[posId] = ordList;
                    }
                    ordList.Add(ord);
                }
            }

            // 2. Group deals by PositionTicket (stable MT5 position identifier)
            var positionGroups = tradingDeals.GroupBy(d => d.PositionTicket);
            var results = new List<AggregatedTradeResult>();

            foreach (var group in positionGroups)
            {
                long positionTicket = group.Key;
                var deals = group.ToList();

                var inDeals = new List<Mt5Deal>();
                var outDeals = new List<Mt5Deal>();

                foreach (var deal in deals)
                {
                    string entryType = (deal.EntryType ?? string.Empty).ToUpperInvariant();

                    if (entryType.Contains("IN") && !entryType.Contains("OUT"))
                    {
                        inDeals.Add(deal);
                    }
                    else if (entryType.Contains("OUT") || entryType.Contains("OUT_BY"))
                    {
                        outDeals.Add(deal);
                    }
                    else if (entryType.Contains("INOUT"))
                    {
                        // MT5 Position Reversal: inout deal acts as exit for previous position
                        // and entry for reversed position. We log as out deal for current position lifecycle.
                        outDeals.Add(deal);
                    }
                    else
                    {
                        // Fallback: If profit != 0 or exit reason present, classify as out deal
                        if (deal.Profit != 0 || !string.IsNullOrEmpty(deal.Reason))
                        {
                            outDeals.Add(deal);
                        }
                        else
                        {
                            inDeals.Add(deal);
                        }
                    }
                }

                // Incomplete trade scenario: Exit deals exist without corresponding entry deal
                bool isIncomplete = inDeals.Count == 0;

                string symbol = deals.First().Symbol;
                byte tradeType = 1; // Default Buy

                decimal totalEntryVolume = inDeals.Sum(d => d.Volume);
                decimal totalExitVolume = outDeals.Sum(d => d.Volume);
                decimal remainingVolume = Math.Max(0m, totalEntryVolume - totalExitVolume);

                decimal weightedAvgOpenPrice = 0m;
                if (totalEntryVolume > 0)
                {
                    decimal totalEntryNotional = inDeals.Sum(d => d.Volume * d.Price);
                    weightedAvgOpenPrice = Math.Round(totalEntryNotional / totalEntryVolume, 5);

                    // Determine TradeType from entry deals: Buy = 1, Sell = 2
                    string firstEntryType = inDeals.First().DealType.ToUpperInvariant();
                    tradeType = (firstEntryType == "DEAL_TYPE_BUY" || firstEntryType == "0") ? (byte)1 : (byte)2;
                }
                else if (outDeals.Count > 0)
                {
                    // Orphan exit: determine from opposite of out deal
                    string firstExitType = outDeals.First().DealType.ToUpperInvariant();
                    tradeType = (firstExitType == "DEAL_TYPE_SELL" || firstExitType == "1") ? (byte)1 : (byte)2;
                    weightedAvgOpenPrice = outDeals.First().Price; // Fallback placeholder, marked incomplete
                }

                decimal? weightedAvgClosePrice = null;
                if (totalExitVolume > 0)
                {
                    decimal totalExitNotional = outDeals.Sum(d => d.Volume * d.Price);
                    weightedAvgClosePrice = Math.Round(totalExitNotional / totalExitVolume, 5);
                }

                // PnL & Cost Accumulation (realized vs open separation)
                decimal grossProfit = 0m;
                decimal commission = 0m;
                decimal swap = 0m;
                decimal fee = 0m;
                decimal netProfit = 0m;

                DateTime openTimeUtc = inDeals.Count > 0 
                    ? inDeals.Min(d => d.ExecutionTimeUtc) 
                    : deals.Min(d => d.ExecutionTimeUtc);

                DateTime? closeTimeUtc = null;
                long? durationSeconds = null;
                bool isClosed = false;

                if (outDeals.Count > 0 && remainingVolume <= 0.00001m && inDeals.Count > 0)
                {
                    isClosed = true;
                    closeTimeUtc = outDeals.Max(d => d.ExecutionTimeUtc);
                    durationSeconds = (long)(closeTimeUtc.Value - openTimeUtc).TotalSeconds;
                    if (durationSeconds < 0) durationSeconds = 0;

                    grossProfit = deals.Sum(d => d.Profit);
                    commission = deals.Sum(d => d.Commission);
                    swap = deals.Sum(d => d.Swap);
                    fee = deals.Sum(d => d.Fee);
                    netProfit = Math.Round(grossProfit + commission + swap + fee, 2);
                }
                else if (outDeals.Count > 0 && inDeals.Count > 0)
                {
                    // Partially closed position: compute realized PnL for exited portion only
                    decimal entryRatio = totalEntryVolume > 0m ? Math.Min(1.0m, totalExitVolume / totalEntryVolume) : 1.0m;
                    grossProfit = outDeals.Sum(d => d.Profit);
                    commission = Math.Round(inDeals.Sum(d => d.Commission) * entryRatio + outDeals.Sum(d => d.Commission), 2);
                    swap = outDeals.Sum(d => d.Swap);
                    fee = Math.Round(inDeals.Sum(d => d.Fee) * entryRatio + outDeals.Sum(d => d.Fee), 2);
                    netProfit = Math.Round(grossProfit + commission + swap + fee, 2);
                }
                else if (isIncomplete && outDeals.Count > 0)
                {
                    // Orphan exit deals (missing entry deal)
                    grossProfit = deals.Sum(d => d.Profit);
                    commission = deals.Sum(d => d.Commission);
                    swap = deals.Sum(d => d.Swap);
                    fee = deals.Sum(d => d.Fee);
                    netProfit = Math.Round(grossProfit + commission + swap + fee, 2);
                }
                else
                {
                    // Completely open position: realized NetProfit and GrossProfit stay 0
                    commission = inDeals.Sum(d => d.Commission);
                    swap = inDeals.Sum(d => d.Swap);
                    fee = inDeals.Sum(d => d.Fee);
                    grossProfit = 0m;
                    netProfit = 0m;
                }

                // StopLoss and TakeProfit matching from related orders
                decimal? stopLoss = null;
                decimal? takeProfit = null;
                if (orderLookup.TryGetValue(positionTicket, out var ordersForPos))
                {
                    var slOrder = ordersForPos.FirstOrDefault(o => o.StopLoss.HasValue && o.StopLoss.Value > 0);
                    if (slOrder != null) stopLoss = slOrder.StopLoss;

                    var tpOrder = ordersForPos.FirstOrDefault(o => o.TakeProfit.HasValue && o.TakeProfit.Value > 0);
                    if (tpOrder != null) takeProfit = tpOrder.TakeProfit;
                }

                // Realized R-Multiple Calculation
                decimal? rMultiple = null;
                if (isClosed && weightedAvgClosePrice.HasValue && stopLoss.HasValue && stopLoss.Value > 0 && !isIncomplete)
                {
                    rMultiple = TradeReconciliationEngine.CalculateRMultiple(tradeType, weightedAvgOpenPrice, weightedAvgClosePrice.Value, stopLoss);
                }

                // Institutional Session Identification
                string session = TradeReconciliationEngine.DetermineTradingSession(openTimeUtc);

                // Build detailed deal records for full auditability
                var dealDetails = deals.Select(d => new AggregatedDealDetail
                {
                    DealTicket = d.DealTicket,
                    EntryType = d.EntryType,
                    DealType = d.DealType,
                    Volume = d.Volume,
                    Price = d.Price,
                    Profit = d.Profit,
                    Commission = d.Commission,
                    Swap = d.Swap,
                    Fee = d.Fee,
                    ExecutionTimeUtc = d.ExecutionTimeUtc,
                    Comment = d.Comment
                }).ToList();

                string exitDetailsJson = JsonConvert.SerializeObject(dealDetails);

                results.Add(new AggregatedTradeResult
                {
                    PositionTicket = positionTicket,
                    Symbol = symbol,
                    TradeType = tradeType,
                    EntryVolume = totalEntryVolume,
                    ExitVolume = totalExitVolume,
                    RemainingVolume = remainingVolume,
                    WeightedAvgOpenPrice = weightedAvgOpenPrice,
                    WeightedAvgClosePrice = weightedAvgClosePrice,
                    StopLoss = stopLoss,
                    TakeProfit = takeProfit,
                    OpenTimeUtc = openTimeUtc,
                    CloseTimeUtc = closeTimeUtc,
                    GrossProfit = Math.Round(grossProfit, 2),
                    Commission = Math.Round(commission, 2),
                    Swap = Math.Round(swap, 2),
                    Fee = Math.Round(fee, 2),
                    NetProfit = netProfit,
                    RMultiple = rMultiple,
                    DurationSeconds = durationSeconds,
                    SessionName = session,
                    IsIncomplete = isIncomplete,
                    IsClosed = isClosed,
                    DealDetails = dealDetails,
                    ExitDetailsJson = exitDetailsJson
                });
            }

            return results;
        }
    }
}
