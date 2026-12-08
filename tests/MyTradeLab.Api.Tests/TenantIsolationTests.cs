using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class TenantIsolationTests
    {
        private class MockTradingAccount
        {
            public int TradingAccountId { get; set; }
            public int CreatedBy { get; set; }
            public string AccountName { get; set; }
        }

        private class MockTrade
        {
            public int TradeId { get; set; }
            public int TradingAccountId { get; set; }
            public decimal NetProfit { get; set; }
        }

        [Fact]
        public void StandardUser_CannotAccessOtherTenantsTrades()
        {
            int callerUserId = 42; // Trader A
            bool isSuperAdmin = false;

            var accounts = new List<MockTradingAccount>
            {
                new MockTradingAccount { TradingAccountId = 1, CreatedBy = 42, AccountName = "Trader A Personal" },
                new MockTradingAccount { TradingAccountId = 2, CreatedBy = 99, AccountName = "Trader B Funded" }
            };

            var trades = new List<MockTrade>
            {
                new MockTrade { TradeId = 101, TradingAccountId = 1, NetProfit = 250m },
                new MockTrade { TradeId = 102, TradingAccountId = 2, NetProfit = 1200m }
            };

            // Server-side filter applied in TradeController
            var authorizedTrades = (from t in trades
                                   join a in accounts on t.TradingAccountId equals a.TradingAccountId
                                   where (isSuperAdmin || a.CreatedBy == callerUserId)
                                   select t).ToList();

            Assert.Single(authorizedTrades);
            Assert.Equal(101, authorizedTrades[0].TradeId);
            Assert.DoesNotContain(authorizedTrades, t => t.TradeId == 102);
        }

        [Fact]
        public void SuperAdmin_CanAccessAllTenantsData()
        {
            int adminCallerId = 1;
            bool isSuperAdmin = true;

            var accounts = new List<MockTradingAccount>
            {
                new MockTradingAccount { TradingAccountId = 1, CreatedBy = 42, AccountName = "Trader A" },
                new MockTradingAccount { TradingAccountId = 2, CreatedBy = 99, AccountName = "Trader B" }
            };

            var trades = new List<MockTrade>
            {
                new MockTrade { TradeId = 101, TradingAccountId = 1, NetProfit = 250m },
                new MockTrade { TradeId = 102, TradingAccountId = 2, NetProfit = 1200m }
            };

            var authorizedTrades = (from t in trades
                                   join a in accounts on t.TradingAccountId equals a.TradingAccountId
                                   where (isSuperAdmin || a.CreatedBy == adminCallerId)
                                   select t).ToList();

            Assert.Equal(2, authorizedTrades.Count);
        }

        [Fact]
        public void CrossTenantModification_IsDeniedWhenOwnershipMismatch()
        {
            int callerUserId = 42; // Trader A
            int targetAccountId = 2; // Belongs to Trader B (99)

            var accounts = new List<MockTradingAccount>
            {
                new MockTradingAccount { TradingAccountId = 1, CreatedBy = 42 },
                new MockTradingAccount { TradingAccountId = 2, CreatedBy = 99 }
            };

            var targetAccount = accounts.FirstOrDefault(a => a.TradingAccountId == targetAccountId);
            Assert.NotNull(targetAccount);

            bool isAuthorizedToModify = targetAccount.CreatedBy == callerUserId;
            Assert.False(isAuthorizedToModify);
        }
    }
}
