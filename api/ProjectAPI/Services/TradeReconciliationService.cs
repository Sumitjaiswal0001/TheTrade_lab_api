using System;
using Project;
using ProjectAPI.Controllers.api;

namespace ProjectAPI.Services
{
    /// <summary>
    /// Service facade wrapping TradeReconciliationEngine for ASP.NET Web API controllers.
    /// </summary>
    public static class TradeReconciliationService
    {
        public const string SESSION_ASIA = TradeReconciliationEngine.SESSION_ASIA;
        public const string SESSION_LONDON = TradeReconciliationEngine.SESSION_LONDON;
        public const string SESSION_LONDON_NY_OVERLAP = TradeReconciliationEngine.SESSION_LONDON_NY_OVERLAP;
        public const string SESSION_NEW_YORK = TradeReconciliationEngine.SESSION_NEW_YORK;

        public static string DetermineTradingSession(DateTime utcTimestamp) =>
            TradeReconciliationEngine.DetermineTradingSession(utcTimestamp);

        public static decimal CalculateNetProfit(decimal grossProfit, decimal commission, decimal swap) =>
            TradeReconciliationEngine.CalculateNetProfit(grossProfit, commission, swap);

        public static decimal? CalculateRMultiple(byte tradeType, decimal openPrice, decimal closePrice, decimal? stopLoss) =>
            TradeReconciliationEngine.CalculateRMultiple(tradeType, openPrice, closePrice, stopLoss);

        public static double CalculateDurationSeconds(DateTime openUtc, DateTime closeUtc) =>
            TradeReconciliationEngine.CalculateDurationSeconds(openUtc, closeUtc);

        public static string FormatDuration(double seconds) =>
            TradeReconciliationEngine.FormatDuration(seconds);

        public static TradeReconciliationResult ReconcileDeal(TradesSyncController.DealSyncDto deal, Trade trade, string brokerName = null)
        {
            if (deal == null || trade == null) return null;

            var input = new DealReconciliationInput
            {
                TicketId = deal.TicketId,
                OrderId = deal.OrderId,
                PositionId = deal.PositionId,
                Symbol = deal.Symbol,
                Direction = deal.Direction,
                LotSize = deal.LotSize,
                OpenPrice = deal.OpenPrice,
                ClosePrice = deal.ClosePrice,
                Profit = deal.Profit,
                Commission = deal.Commission,
                Swap = deal.Swap,
                NetProfit = deal.NetProfit,
                StopLoss = deal.StopLoss,
                TakeProfit = deal.TakeProfit,
                Comment = deal.Comment
            };

            return TradeReconciliationEngine.ReconcileDeal(input, trade, brokerName);
        }
    }
}
