using System;
using System.Globalization;

namespace Project
{
    public class DealReconciliationInput
    {
        public long TicketId { get; set; }
        public long? OrderId { get; set; }
        public long? PositionId { get; set; }
        public string Symbol { get; set; }
        public string Direction { get; set; }
        public decimal LotSize { get; set; }
        public decimal? OpenPrice { get; set; }
        public decimal ClosePrice { get; set; }
        public decimal Profit { get; set; }
        public decimal Commission { get; set; }
        public decimal Swap { get; set; }
        public decimal? NetProfit { get; set; }
        public decimal? StopLoss { get; set; }
        public decimal? TakeProfit { get; set; }
        public string Comment { get; set; }
    }

    public class TradeReconciliationResult
    {
        public long TicketId { get; set; }
        public long? PositionId { get; set; }
        public decimal NetProfit { get; set; }
        public decimal? RMultiple { get; set; }
        public double DurationSeconds { get; set; }
        public string SessionTag { get; set; }
        public string MistakeTag { get; set; }
        public string FormattedNotes { get; set; }
    }

    /// <summary>
    /// TradeFXBook-Grade Automated Deal Reconciliation Engine.
    /// Ingests MT5 raw OUT deals, matches position lifecycles, computes true net PnL,
    /// evaluates risk/reward R-multiples, and automatically tags institutional trading sessions.
    /// Strictly read-only analysis following the Zero-Live-Execution invariant.
    /// </summary>
    public static class TradeReconciliationEngine
    {
        public const string SESSION_ASIA = "Asian Session";
        public const string SESSION_LONDON = "London Session";
        public const string SESSION_LONDON_NY_OVERLAP = "London Session";
        public const string SESSION_NEW_YORK = "New York Session";
        public const string SESSION_OFF_HOURS = "Asian Session";

        /// <summary>
        /// Determines the institutional trading session for any given UTC timestamp strictly across 3 core sessions:
        /// London Session: 08:00 - 13:00 UTC
        /// New York Session: 13:00 - 21:00 UTC
        /// Asian Session: 00:00 - 08:00 UTC & 21:00 - 24:00 UTC
        /// </summary>
        public static string DetermineTradingSession(DateTime utcTimestamp)
        {
            var utcTime = utcTimestamp.Kind == DateTimeKind.Utc 
                ? utcTimestamp 
                : DateTime.SpecifyKind(utcTimestamp, DateTimeKind.Utc);

            int hour = utcTime.Hour;

            if (hour >= 8 && hour < 13)
            {
                return SESSION_LONDON;
            }
            if (hour >= 13 && hour < 21)
            {
                return SESSION_NEW_YORK;
            }
            return SESSION_ASIA;
        }

        /// <summary>
        /// Calculates true net PnL: GrossProfit + Commission + Swap.
        /// In MT5, commission and swap are negative or zero amounts.
        /// </summary>
        public static decimal CalculateNetProfit(decimal grossProfit, decimal commission, decimal swap)
        {
            return Math.Round(grossProfit + commission + swap, 2);
        }

        /// <summary>
        /// Calculates true net PnL including separate exchange/broker fee without double-counting.
        /// </summary>
        public static decimal CalculateNetProfit(decimal grossProfit, decimal commission, decimal swap, decimal fee)
        {
            return Math.Round(grossProfit + commission + swap + fee, 2);
        }

        /// <summary>
        /// Canonical trade completion check shared across Dashboard, Journal, Analytics, and Reporting.
        /// </summary>
        public static bool IsCompletedTrade(Trade trade)
        {
            if (trade == null) return false;
            if (trade.Status == 0 || trade.IsIncomplete) return false;
            if (!trade.ClosePrice.HasValue || trade.ClosePrice.Value <= 0m) return false;
            if (!trade.CloseTime.HasValue) return false;
            if (!string.IsNullOrEmpty(trade.Notes) &&
                (trade.Notes.Contains("<!--HOLDING:OPEN_POSITION-->") || trade.Notes.Contains("\"status\":\"OPEN\"")))
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Identifies partially closed trades that have realized exit volume and remaining open volume.
        /// </summary>
        public static bool IsPartiallyClosedTrade(Trade trade)
        {
            if (trade == null || trade.Status == 0 || trade.IsIncomplete) return false;
            return trade.ExitVolume.HasValue && trade.ExitVolume.Value > 0m &&
                   trade.RemainingVolume.HasValue && trade.RemainingVolume.Value > 0.00001m;
        }

        /// <summary>
        /// Identifies open trades without full closure.
        /// </summary>
        public static bool IsOpenTrade(Trade trade)
        {
            if (trade == null || trade.Status == 0) return false;
            return !IsCompletedTrade(trade) && !trade.IsIncomplete;
        }

        /// <summary>
        /// Computes realized R-Multiple according to institutional risk management standards:
        /// Long:  (ClosePrice - OpenPrice) / (OpenPrice - StopLoss) when StopLoss < OpenPrice
        /// Short: (OpenPrice - ClosePrice) / (StopLoss - OpenPrice) when StopLoss > OpenPrice
        /// </summary>
        public static decimal? CalculateRMultiple(byte tradeType, decimal openPrice, decimal closePrice, decimal? stopLoss)
        {
            if (!stopLoss.HasValue || stopLoss.Value <= 0)
            {
                return null;
            }

            decimal sl = stopLoss.Value;

            if (tradeType == 1) // Buy / Long
            {
                decimal initialRisk = openPrice - sl;
                if (initialRisk <= 0) return null; // Invalid SL for long

                decimal realizedReward = closePrice - openPrice;
                return Math.Round(realizedReward / initialRisk, 2);
            }
            else if (tradeType == 2) // Sell / Short
            {
                decimal initialRisk = sl - openPrice;
                if (initialRisk <= 0) return null; // Invalid SL for short

                decimal realizedReward = openPrice - closePrice;
                return Math.Round(realizedReward / initialRisk, 2);
            }

            return null;
        }

        /// <summary>
        /// Computes trade duration in seconds between open and close UTC timestamps.
        /// </summary>
        public static double CalculateDurationSeconds(DateTime openUtc, DateTime closeUtc)
        {
            TimeSpan diff = closeUtc - openUtc;
            return Math.Max(0, diff.TotalSeconds);
        }

        /// <summary>
        /// Formats duration into human-readable string (e.g. "1h 24m", "45s", "2d 4h").
        /// </summary>
        public static string FormatDuration(double seconds)
        {
            var span = TimeSpan.FromSeconds(seconds);
            if (span.TotalDays >= 1)
            {
                return $"{(int)span.TotalDays}d {span.Hours}h";
            }
            if (span.TotalHours >= 1)
            {
                return $"{(int)span.TotalHours}h {span.Minutes}m";
            }
            if (span.TotalMinutes >= 1)
            {
                return $"{(int)span.TotalMinutes}m {span.Seconds}s";
            }
            return $"{(int)span.TotalSeconds}s";
        }

        /// <summary>
        /// Reconciles an incoming DealReconciliationInput from MT5 into a fully qualified Trade entity.
        /// </summary>
        public static TradeReconciliationResult ReconcileDeal(DealReconciliationInput deal, Trade trade, string brokerName = null)
        {
            if (deal == null || trade == null)
            {
                return null;
            }

            DateTime closeDt = trade.CloseTime ?? DateTime.UtcNow;
            DateTime openDt = trade.OpenTime;

            double duration = CalculateDurationSeconds(openDt, closeDt);
            decimal netPnL = deal.NetProfit.HasValue 
                ? deal.NetProfit.Value 
                : CalculateNetProfit(deal.Profit, deal.Commission, deal.Swap);

            decimal? rMult = CalculateRMultiple(trade.TradeType, trade.OpenPrice, trade.ClosePrice ?? deal.ClosePrice, trade.StopLoss);

            string sessionTag = DetermineTradingSession(closeDt);

            // Populate trade entity properties
            trade.GrossProfit = deal.Profit;
            trade.Commission = deal.Commission;
            trade.Swap = deal.Swap;
            trade.Fee = 0m;
            trade.NetProfit = netPnL;
            trade.RMultiple = rMult;
            trade.SessionName = sessionTag;
            trade.TradeDurationSeconds = (long)duration;
            trade.EntryVolume = deal.LotSize;
            trade.ExitVolume = deal.LotSize;
            trade.RemainingVolume = 0m;

            string durationStr = FormatDuration(duration);
            string ticketMarker = $"MT5 Ticket #{deal.TicketId}";
            string positionMarker = deal.PositionId.HasValue ? $"Pos #{deal.PositionId.Value}" : null;

            string notesPayload = $"{ticketMarker}";
            if (!string.IsNullOrEmpty(positionMarker))
            {
                notesPayload += $" | {positionMarker}";
            }
            notesPayload += $" | Dur: {durationStr}";
            if (!string.IsNullOrWhiteSpace(deal.Comment))
            {
                notesPayload += $" | {deal.Comment.Trim()}";
            }

            trade.Notes = notesPayload;

            return new TradeReconciliationResult
            {
                TicketId = deal.TicketId,
                PositionId = deal.PositionId,
                NetProfit = netPnL,
                RMultiple = rMult,
                DurationSeconds = duration,
                SessionTag = sessionTag,
                FormattedNotes = trade.Notes
            };
        }
    }
}
