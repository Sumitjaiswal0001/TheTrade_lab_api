using System;
using System.Collections.Generic;
using System.Linq;

namespace Project
{
    public enum AuthorizationStatus
    {
        Authorized = 0,
        InvalidCaller = 1,
        TargetAccountNotFound = 2,
        TargetAccountInactive = 3,
        UnauthorizedAccountAccess = 4
    }

    public class AuthorizationDecision
    {
        public AuthorizationStatus Status { get; set; }
        public string Message { get; set; }

        public bool IsAuthorized => Status == AuthorizationStatus.Authorized;

        public static AuthorizationDecision AuthorizedSuccess()
        {
            return new AuthorizationDecision
            {
                Status = AuthorizationStatus.Authorized,
                Message = ConstantData.SuccessMessage
            };
        }

        public static AuthorizationDecision Reject(AuthorizationStatus status, string message)
        {
            return new AuthorizationDecision
            {
                Status = status,
                Message = message
            };
        }
    }

    /// <summary>
    /// Pure mathematical and authorization domain engine for bulk trade ingestion.
    /// Enforces:
    /// 1. Zero execution policy (analytical journal only).
    /// 2. Target-account authorization and tenant isolation.
    /// 3. Balance preservation invariant: Historical closed trade imports MUST NOT alter account balance or equity.
    /// 4. Deterministic duplicate-import filtering.
    /// </summary>
    public static class BulkImportEngine
    {
        /// <summary>
        /// Evaluates target-account authorization for a bulk trade import request.
        /// Preserves administrative access for SuperAdmin (RoleId == 1).
        /// </summary>
        public static AuthorizationDecision AuthorizeImport(
            int staffLoginId,
            bool isCallerActive,
            bool isSuperAdmin,
            TradingAccount account)
        {
            if (staffLoginId <= 0 || !isCallerActive)
            {
                return AuthorizationDecision.Reject(
                    AuthorizationStatus.InvalidCaller,
                    "Unauthorized: Missing or invalid caller identity."
                );
            }

            if (account == null)
            {
                return AuthorizationDecision.Reject(
                    AuthorizationStatus.TargetAccountNotFound,
                    "Target trading account not found."
                );
            }

            if (account.Status != (byte)Status.Active)
            {
                return AuthorizationDecision.Reject(
                    AuthorizationStatus.TargetAccountInactive,
                    "Target trading account is not active."
                );
            }

            // Enforce account ownership:
            // If the account has an assigned owner (CreatedBy > 0), only that owner or a SuperAdmin can import.
            if (account.CreatedBy.HasValue && account.CreatedBy.Value > 0)
            {
                if (account.CreatedBy.Value != staffLoginId && !isSuperAdmin)
                {
                    return AuthorizationDecision.Reject(
                        AuthorizationStatus.UnauthorizedAccountAccess,
                        "Unauthorized: You do not have permission to import trades into this trading account."
                    );
                }
            }

            return AuthorizationDecision.AuthorizedSuccess();
        }

        /// <summary>
        /// Validates required trade integrity fields (symbol, side, volume, prices, timestamps).
        /// </summary>
        public static bool ValidateTrade(Trade trade, out string error)
        {
            error = null;
            if (trade == null)
            {
                error = "Trade record is null.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(trade.Symbol))
            {
                error = "Symbol is required.";
                return false;
            }
            if (trade.TradeType != 1 && trade.TradeType != 2)
            {
                error = $"Invalid TradeType ({trade.TradeType}) for {trade.Symbol}. Expected 1 (Buy) or 2 (Sell).";
                return false;
            }
            if (trade.Volume <= 0m)
            {
                error = $"Volume must be greater than zero for {trade.Symbol} (found {trade.Volume}).";
                return false;
            }
            if (trade.OpenPrice <= 0m)
            {
                error = $"OpenPrice must be greater than zero for {trade.Symbol} (found {trade.OpenPrice}).";
                return false;
            }
            if (trade.ClosePrice.HasValue && trade.ClosePrice.Value <= 0m)
            {
                error = $"ClosePrice must be greater than zero when specified for {trade.Symbol} (found {trade.ClosePrice.Value}).";
                return false;
            }
            if (trade.OpenTime == default(DateTime) || trade.OpenTime < new DateTime(2000, 1, 1))
            {
                error = $"OpenTime is missing or invalid for {trade.Symbol}.";
                return false;
            }
            if (trade.CloseTime.HasValue && trade.CloseTime.Value < trade.OpenTime)
            {
                error = $"CloseTime ({trade.CloseTime.Value:u}) cannot precede OpenTime ({trade.OpenTime:u}) for {trade.Symbol}.";
                return false;
            }
            return true;
        }

        /// <summary>
        /// Processes a candidate batch of trades against an existing trading account.
        /// CRITICAL INVARIANT:
        /// Importing historical closed trades MUST NOT alter TradingAccount.CurrentBalance or CurrentEquity.
        /// Existing account balances, initial balance, and floating equity are strictly preserved.
        /// </summary>
        public static List<Trade> ProcessTradeBatch(
            TradingAccount targetAccount,
            List<Trade> incomingTrades,
            IEnumerable<Trade> existingTrades,
            int staffLoginId,
            out int duplicateCount)
        {
            List<string> validationErrors;
            return ProcessTradeBatch(
                targetAccount,
                incomingTrades,
                existingTrades,
                staffLoginId,
                out duplicateCount,
                out validationErrors,
                enforceStrictValidation: false);
        }

        /// <summary>
        /// Processes a candidate batch of trades with optional strict entry/exit/volume/timestamp validation
        /// and deterministic duplicate detection (including in-batch duplicates) without deleting existing records.
        /// </summary>
        public static List<Trade> ProcessTradeBatch(
            TradingAccount targetAccount,
            List<Trade> incomingTrades,
            IEnumerable<Trade> existingTrades,
            int staffLoginId,
            out int duplicateCount,
            out List<string> validationErrors,
            bool enforceStrictValidation = true)
        {
            if (targetAccount == null) throw new ArgumentNullException(nameof(targetAccount));
            if (incomingTrades == null) throw new ArgumentNullException(nameof(incomingTrades));

            // Snapshot baseline balances to assert invariant
            decimal baselineBalance = targetAccount.CurrentBalance;
            decimal baselineEquity = targetAccount.CurrentEquity;

            duplicateCount = 0;
            validationErrors = new List<string>();
            var acceptedTrades = new List<Trade>();
            var existingList = existingTrades != null ? existingTrades.ToList() : new List<Trade>();

            foreach (var trade in incomingTrades)
            {
                if (trade == null) continue;

                if (enforceStrictValidation && !ValidateTrade(trade, out string valErr))
                {
                    validationErrors.Add(valErr);
                    continue;
                }

                bool isDuplicate = false;

                // 1. Signature-based duplicate check (<!--MT5_DEAL:...)
                if (!string.IsNullOrEmpty(trade.Notes) && trade.Notes.Contains("<!--MT5_DEAL:"))
                {
                    int start = trade.Notes.IndexOf("<!--MT5_DEAL:");
                    int end = trade.Notes.IndexOf("-->", start);
                    if (start >= 0 && end > start)
                    {
                        string sig = trade.Notes.Substring(start, end - start + 3);
                        if (existingList.Any(e => e.Notes != null && e.Notes.Contains(sig)))
                        {
                            isDuplicate = true;
                        }
                    }
                }

                // 2. TicketId / DealId duplicate check
                if (!isDuplicate && trade.TicketId.HasValue && trade.TicketId.Value > 0)
                {
                    if (existingList.Any(e => e.TicketId == trade.TicketId))
                    {
                        isDuplicate = true;
                    }
                }

                // 3. PositionTicket check (only when TicketId is absent or trade is aggregated 1:1 per position)
                if (!isDuplicate && trade.PositionTicket.HasValue && trade.PositionTicket.Value > 0)
                {
                    bool hasDistinctDealTicket = trade.TicketId.HasValue && trade.TicketId.Value > 0 && !trade.IsAggregated;
                    if (hasDistinctDealTicket)
                    {
                        if (existingList.Any(e => e.PositionTicket == trade.PositionTicket && (!e.TicketId.HasValue || e.TicketId == trade.TicketId || e.IsAggregated)))
                        {
                            isDuplicate = true;
                        }
                    }
                    else
                    {
                        if (existingList.Any(e => e.PositionTicket == trade.PositionTicket))
                        {
                            isDuplicate = true;
                        }
                    }
                }

                // 4. Exact trade characteristics check
                if (!isDuplicate && existingList.Count > 0)
                {
                    if (existingList.Any(e => string.Equals(e.Symbol, trade.Symbol, StringComparison.OrdinalIgnoreCase)
                        && e.TradeType == trade.TradeType
                        && Math.Abs(e.Volume - trade.Volume) < 0.0001m
                        && Math.Abs(e.OpenPrice - trade.OpenPrice) < 0.0001m
                        && Math.Abs((e.ClosePrice ?? 0m) - (trade.ClosePrice ?? 0m)) < 0.0001m
                        && Math.Abs((e.OpenTime - trade.OpenTime).TotalSeconds) < 2
                        && ((!e.CloseTime.HasValue && !trade.CloseTime.HasValue)
                            || (e.CloseTime.HasValue && trade.CloseTime.HasValue && Math.Abs((e.CloseTime.Value - trade.CloseTime.Value).TotalSeconds) < 2))))
                    {
                        isDuplicate = true;
                    }
                }

                if (isDuplicate)
                {
                    duplicateCount++;
                    continue;
                }

                // Invariant: Bind all trades to the authorized target account
                trade.TradingAccountId = targetAccount.TradingAccountId;
                if (!string.IsNullOrWhiteSpace(trade.Symbol)) trade.Symbol = trade.Symbol.Trim().ToUpperInvariant();
                if (trade.Status == 0) trade.Status = (byte)Status.Active;
                if (string.IsNullOrWhiteSpace(trade.Source)) trade.Source = "CSV";
                if (trade.GrossProfit == 0m && trade.NetProfit != 0m)
                {
                    bool feeDuplicated = string.Equals(trade.Source, "DeltaExchange", StringComparison.OrdinalIgnoreCase)
                        && trade.Fee > 0m && Math.Abs(trade.Commission - trade.Fee) < 0.01m;
                    decimal effectiveFee = feeDuplicated ? 0m : trade.Fee;
                    trade.GrossProfit = trade.NetProfit - trade.Commission - trade.Swap - effectiveFee;
                }
                trade.CreatedDate = DateTime.Now;
                trade.UpdatedDate = DateTime.Now;
                trade.CreatedBy = staffLoginId > 0 ? staffLoginId : 1;
                trade.UpdatedBy = staffLoginId > 0 ? staffLoginId : 1;

                // Compute R-Multiple if stop loss and close price are present
                if (trade.RMultiple == null && trade.StopLoss.HasValue && trade.ClosePrice.HasValue)
                {
                    decimal risk = Math.Abs(trade.OpenPrice - trade.StopLoss.Value);
                    if (risk > 0)
                    {
                        decimal reward = trade.TradeType == 1
                            ? (trade.ClosePrice.Value - trade.OpenPrice)
                            : (trade.OpenPrice - trade.ClosePrice.Value);
                        trade.RMultiple = Math.Round(reward / risk, 2);
                    }
                }

                acceptedTrades.Add(trade);
                // Track accepted trade in existingList to detect in-batch duplicates as well
                existingList.Add(trade);
            }

            // CRITICAL INVARIANT ENFORCEMENT:
            // Ensure targetAccount balances were not mutated during processing
            if (targetAccount.CurrentBalance != baselineBalance || targetAccount.CurrentEquity != baselineEquity)
            {
                throw new InvalidOperationException("CRITICAL DATA INTEGRITY VIOLATION: Historical import mutated account balance or equity.");
            }

            return acceptedTrades;
        }
    }
}
