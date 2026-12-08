using System;
using System.Collections.Generic;
using System.Linq;
using Project;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class BulkImportTests
    {
        [Fact]
        public void BulkImport_AssertExecutionProhibited_ThrowsNoException()
        {
            // Verifies the safety guard invariant holds on import path
            var ex = Record.Exception(() => ExecutionGuard.AssertExecutionProhibited());
            Assert.Null(ex);
        }

        [Fact]
        public void BulkImportRequest_InitializesWithTradesList()
        {
            var req = new BulkImportRequest
            {
                TradingAccountId = 1,
                StaffLoginId = 10,
                Trades = new List<Trade>
                {
                    new Trade { Symbol = "XAUUSD", Volume = 0.1m, OpenPrice = 2735.4m, ClosePrice = 2740.0m }
                }
            };

            Assert.Equal(1, req.TradingAccountId);
            Assert.Equal(10, req.StaffLoginId);
            Assert.Single(req.Trades);
            Assert.Equal("XAUUSD", req.Trades[0].Symbol);
        }

        [Fact]
        public void DuplicateDetection_ByTicketSignature_MatchesCorrectly()
        {
            string signature = "<!--MT5_DEAL:{\"deal\":12345,\"pos\":9999}-->";
            string existingNotes = $"{signature}\nTrader comment: Liquidity sweep entry";

            bool isDuplicate = existingNotes.Contains(signature);
            Assert.True(isDuplicate);
        }

        [Fact]
        public void RMultipleCalculation_OnImportedTrade_CalculatesAccurately()
        {
            var trade = new Trade
            {
                Symbol = "EURUSD",
                TradeType = 1, // Buy
                OpenPrice = 1.0800m,
                StopLoss = 1.0780m, // Risk = 0.0020
                ClosePrice = 1.0860m // Reward = 0.0060 -> 3.0R
            };

            decimal risk = Math.Abs(trade.OpenPrice - trade.StopLoss.Value);
            decimal reward = trade.ClosePrice.Value - trade.OpenPrice;
            decimal rMultiple = Math.Round(reward / risk, 2);

            Assert.Equal(3.0m, rMultiple);
        }

        // ═══════════════════════════════════════════════════════════════
        // TASK A REGRESSION TESTS: Account Balance & Equity Preservation
        // ═══════════════════════════════════════════════════════════════

        [Fact]
        public void TaskA_ProfitableTradeImport_PreservesAccountBalanceAndEquityUnchanged()
        {
            // Baseline account with initial and current balance $5,000, floating equity $5,350
            var account = new TradingAccount
            {
                TradingAccountId = 10,
                AccountName = "Funded Prop 50k",
                InitialBalance = 50000m,
                CurrentBalance = 50000m,
                CurrentEquity = 52140.50m, // Active floating profit
                Status = 1
            };

            decimal initialBalanceBefore = account.InitialBalance;
            decimal currentBalanceBefore = account.CurrentBalance;
            decimal currentEquityBefore = account.CurrentEquity;

            var incomingTrades = new List<Trade>
            {
                new Trade
                {
                    Symbol = "XAUUSD",
                    TradeType = 1,
                    Volume = 1.0m,
                    OpenPrice = 2700.00m,
                    ClosePrice = 2725.00m,
                    NetProfit = 2500.00m,
                    Commission = -10.00m,
                    Swap = -2.50m
                },
                new Trade
                {
                    Symbol = "US30",
                    TradeType = 1,
                    Volume = 2.0m,
                    OpenPrice = 42000m,
                    ClosePrice = 42300m,
                    NetProfit = 1200.00m,
                    Commission = -15.00m
                }
            };

            int duplicateCount;
            var accepted = BulkImportEngine.ProcessTradeBatch(account, incomingTrades, null, 1, out duplicateCount);

            // Invariant assertions:
            Assert.Equal(2, accepted.Count);
            Assert.Equal(0, duplicateCount);

            // CRITICAL: Importing profitable trades MUST NOT inflate balance or wipe out floating equity
            Assert.Equal(initialBalanceBefore, account.InitialBalance);
            Assert.Equal(currentBalanceBefore, account.CurrentBalance);
            Assert.Equal(currentEquityBefore, account.CurrentEquity);

            // Ensure trades retain their own financial figures
            Assert.Equal(2500.00m, accepted[0].NetProfit);
            Assert.Equal(-10.00m, accepted[0].Commission);
            Assert.Equal(-2.50m, accepted[0].Swap);
        }

        [Fact]
        public void TaskA_LosingTradeImport_PreservesAccountBalanceAndEquityUnchanged()
        {
            var account = new TradingAccount
            {
                TradingAccountId = 20,
                AccountName = "Live Apex",
                InitialBalance = 25000m,
                CurrentBalance = 24100m,
                CurrentEquity = 23900m,
                Status = 1
            };

            decimal currentBalanceBefore = account.CurrentBalance;
            decimal currentEquityBefore = account.CurrentEquity;

            var incomingTrades = new List<Trade>
            {
                new Trade
                {
                    Symbol = "NQ",
                    TradeType = 2, // Short
                    Volume = 1.0m,
                    OpenPrice = 20500m,
                    ClosePrice = 20600m,
                    NetProfit = -2000.00m,
                    Commission = -8.00m,
                    Swap = 0.00m
                }
            };

            int duplicateCount;
            var accepted = BulkImportEngine.ProcessTradeBatch(account, incomingTrades, null, 1, out duplicateCount);

            Assert.Single(accepted);
            Assert.Equal(0, duplicateCount);

            // Balance and equity must remain unchanged
            Assert.Equal(currentBalanceBefore, account.CurrentBalance);
            Assert.Equal(currentEquityBefore, account.CurrentEquity);
            Assert.Equal(-2000.00m, accepted[0].NetProfit);
        }

        [Fact]
        public void TaskA_DuplicateTrades_PreservesAccountBalanceAndEquityUnchanged()
        {
            var account = new TradingAccount
            {
                TradingAccountId = 30,
                InitialBalance = 10000m,
                CurrentBalance = 9850m,
                CurrentEquity = 9850m,
                Status = 1
            };

            string sig = "<!--MT5_DEAL:{\"deal\":99991}-->";
            var existingTrades = new List<Trade>
            {
                new Trade
                {
                    TradingAccountId = 30,
                    Symbol = "EURUSD",
                    TradeType = 1,
                    Volume = 1.0m,
                    OpenPrice = 1.0850m,
                    ClosePrice = 1.0900m,
                    Notes = $"{sig}\nExisting trade"
                }
            };

            var incomingTrades = new List<Trade>
            {
                // Duplicate trade 1 (by signature)
                new Trade
                {
                    Symbol = "EURUSD",
                    TradeType = 1,
                    Volume = 1.0m,
                    OpenPrice = 1.0850m,
                    ClosePrice = 1.0900m,
                    Notes = sig,
                    NetProfit = 500m
                },
                // New distinct trade
                new Trade
                {
                    Symbol = "GBPUSD",
                    TradeType = 2,
                    Volume = 0.5m,
                    OpenPrice = 1.3000m,
                    ClosePrice = 1.2950m,
                    NetProfit = 250m
                }
            };

            int duplicateCount;
            var accepted = BulkImportEngine.ProcessTradeBatch(account, incomingTrades, existingTrades, 1, out duplicateCount);

            Assert.Single(accepted);
            Assert.Equal(1, duplicateCount);
            Assert.Equal("GBPUSD", accepted[0].Symbol);

            // Invariant holds on duplicate rejection
            Assert.Equal(9850m, account.CurrentBalance);
            Assert.Equal(9850m, account.CurrentEquity);
        }

        // ═══════════════════════════════════════════════════════════════
        // TASK B REGRESSION TESTS: Target Account Authorization
        // ═══════════════════════════════════════════════════════════════

        [Fact]
        public void TaskB_AuthorizedImport_CallerOwnAccount_Succeeds()
        {
            int callerStaffLoginId = 5;
            bool isCallerActive = true;
            bool isSuperAdmin = false;

            var account = new TradingAccount
            {
                TradingAccountId = 101,
                CreatedBy = 5, // Owned by caller
                Status = 1
            };

            var decision = BulkImportEngine.AuthorizeImport(
                callerStaffLoginId,
                isCallerActive,
                isSuperAdmin,
                account
            );

            Assert.True(decision.IsAuthorized);
            Assert.Equal(AuthorizationStatus.Authorized, decision.Status);
        }

        [Fact]
        public void TaskB_UnauthorizedImport_AnotherUserAccount_Rejected()
        {
            int callerStaffLoginId = 5;
            bool isCallerActive = true;
            bool isSuperAdmin = false;

            var account = new TradingAccount
            {
                TradingAccountId = 202,
                CreatedBy = 99, // Owned by different staff user
                Status = 1
            };

            var decision = BulkImportEngine.AuthorizeImport(
                callerStaffLoginId,
                isCallerActive,
                isSuperAdmin,
                account
            );

            Assert.False(decision.IsAuthorized);
            Assert.Equal(AuthorizationStatus.UnauthorizedAccountAccess, decision.Status);
            Assert.Contains("Unauthorized", decision.Message);
        }

        [Fact]
        public void TaskB_MissingOrInvalidCaller_Rejected()
        {
            var account = new TradingAccount { TradingAccountId = 303, CreatedBy = 1, Status = 1 };

            // Case 1: StaffLoginId <= 0
            var decision1 = BulkImportEngine.AuthorizeImport(0, true, false, account);
            Assert.False(decision1.IsAuthorized);
            Assert.Equal(AuthorizationStatus.InvalidCaller, decision1.Status);

            // Case 2: Inactive caller
            var decision2 = BulkImportEngine.AuthorizeImport(5, false, false, account);
            Assert.False(decision2.IsAuthorized);
            Assert.Equal(AuthorizationStatus.InvalidCaller, decision2.Status);
        }

        [Fact]
        public void TaskB_NonexistentTargetAccount_Rejected()
        {
            var decision = BulkImportEngine.AuthorizeImport(1, true, false, null);

            Assert.False(decision.IsAuthorized);
            Assert.Equal(AuthorizationStatus.TargetAccountNotFound, decision.Status);
            Assert.Equal("Target trading account not found.", decision.Message);
        }

        [Fact]
        public void TaskB_InactiveTargetAccount_Rejected()
        {
            var account = new TradingAccount
            {
                TradingAccountId = 404,
                CreatedBy = 1,
                Status = 2 // Inactive / Soft-deleted
            };

            var decision = BulkImportEngine.AuthorizeImport(1, true, false, account);

            Assert.False(decision.IsAuthorized);
            Assert.Equal(AuthorizationStatus.TargetAccountInactive, decision.Status);
            Assert.Contains("not active", decision.Message);
        }

        [Fact]
        public void TaskB_AuthorizedAdministrativeAccess_SuperAdmin_SucceedsForManagedAccounts()
        {
            int adminStaffLoginId = 1;
            bool isCallerActive = true;
            bool isSuperAdmin = true;

            // Account belongs to another user (CreatedBy = 88)
            var account = new TradingAccount
            {
                TradingAccountId = 505,
                CreatedBy = 88,
                Status = 1
            };

            var decision = BulkImportEngine.AuthorizeImport(
                adminStaffLoginId,
                isCallerActive,
                isSuperAdmin,
                account
            );

            Assert.True(decision.IsAuthorized);
            Assert.Equal(AuthorizationStatus.Authorized, decision.Status);
        }

        [Fact]
        public void TaskB_TargetAccountIdBinding_ForcesAllTradesToTargetAccount()
        {
            var account = new TradingAccount
            {
                TradingAccountId = 777,
                Status = 1
            };

            var incomingTrades = new List<Trade>
            {
                new Trade
                {
                    TradingAccountId = 999, // Mismatched ID in client payload
                    Symbol = "BTCUSD",
                    TradeType = 1,
                    OpenPrice = 65000m,
                    ClosePrice = 66000m
                }
            };

            int dupes;
            var accepted = BulkImportEngine.ProcessTradeBatch(account, incomingTrades, null, 10, out dupes);

            Assert.Single(accepted);
            // All trades MUST be bound to the validated target account ID
            Assert.Equal(777, accepted[0].TradingAccountId);
            Assert.Equal(10, accepted[0].CreatedBy);
        }

        // ═══════════════════════════════════════════════════════════════
        // TASK D REGRESSION TESTS: Zero Execution Safety Invariant
        // ═══════════════════════════════════════════════════════════════

        [Fact]
        public void TaskD_ExecutionGuard_ProhibitsLiveBrokerOrders()
        {
            var ex = Assert.Throws<NotSupportedException>(() =>
                ExecutionGuard.ThrowIfExecutionAttempted("PlaceOrder(BUY 1.0 XAUUSD)")
            );

            Assert.Contains("EXECUTION DENIED", ex.Message);
        }
    }
}
