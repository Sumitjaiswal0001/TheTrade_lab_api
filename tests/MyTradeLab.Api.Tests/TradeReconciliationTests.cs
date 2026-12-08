using System;
using Project;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class TradeReconciliationTests
    {
        [Theory]
        [InlineData("2026-10-29T03:30:00Z", TradeReconciliationEngine.SESSION_ASIA)]
        [InlineData("2026-10-29T08:15:00Z", TradeReconciliationEngine.SESSION_LONDON)]
        [InlineData("2026-10-29T11:59:59Z", TradeReconciliationEngine.SESSION_LONDON)]
        [InlineData("2026-10-29T12:30:00Z", TradeReconciliationEngine.SESSION_LONDON)]
        [InlineData("2026-10-29T13:00:00Z", TradeReconciliationEngine.SESSION_NEW_YORK)]
        [InlineData("2026-10-29T16:45:00Z", TradeReconciliationEngine.SESSION_NEW_YORK)]
        [InlineData("2026-10-29T21:00:00Z", TradeReconciliationEngine.SESSION_ASIA)]
        public void TradingSession_TaggedCorrectly(string utcTimeStr, string expectedSession)
        {
            DateTime dt = DateTime.Parse(utcTimeStr, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
            string session = TradeReconciliationEngine.DetermineTradingSession(dt);
            Assert.Equal(expectedSession, session);
        }

        [Fact]
        public void NetProfit_IncludesCommissionAndSwap()
        {
            decimal gross = 500m;
            decimal commission = -15m;
            decimal swap = -4.50m;

            decimal net = TradeReconciliationEngine.CalculateNetProfit(gross, commission, swap);
            Assert.Equal(480.50m, net);
        }

        [Fact]
        public void RMultiple_LongTrade_ComputesAccurateRatio()
        {
            // Buy: Open=2700, Close=2730, SL=2690 -> Risk=10, Reward=30 -> 3.0R
            decimal? r = TradeReconciliationEngine.CalculateRMultiple(1, 2700m, 2730m, 2690m);
            Assert.NotNull(r);
            Assert.Equal(3.00m, r.Value);
        }

        [Fact]
        public void RMultiple_ShortTrade_ComputesAccurateRatio()
        {
            // Sell: Open=2750, Close=2720, SL=2765 -> Risk=15, Reward=30 -> 2.0R
            decimal? r = TradeReconciliationEngine.CalculateRMultiple(2, 2750m, 2720m, 2765m);
            Assert.NotNull(r);
            Assert.Equal(2.00m, r.Value);
        }

        [Fact]
        public void RMultiple_WhenStopLossMissing_ReturnsNull()
        {
            decimal? r = TradeReconciliationEngine.CalculateRMultiple(1, 2700m, 2730m, null);
            Assert.Null(r);
        }

        [Fact]
        public void DurationCalculation_And_Formatting()
        {
            DateTime open = new DateTime(2026, 10, 29, 10, 0, 0, DateTimeKind.Utc);
            DateTime close = new DateTime(2026, 10, 29, 11, 45, 30, DateTimeKind.Utc);

            double duration = TradeReconciliationEngine.CalculateDurationSeconds(open, close);
            Assert.Equal(6330, duration);

            string formatted = TradeReconciliationEngine.FormatDuration(duration);
            Assert.Equal("1h 45m", formatted);
        }

        [Fact]
        public void ReconcileDeal_EnrichesTradeEntityCompletely()
        {
            var dealDto = new DealReconciliationInput
            {
                TicketId = 987654,
                PositionId = 123456,
                Symbol = "XAUUSD",
                Direction = "BUY",
                LotSize = 0.5m,
                ClosePrice = 2740m,
                Profit = 300m,
                Commission = -10m,
                Swap = -2m,
                Comment = "TP Hit"
            };

            var trade = new Trade
            {
                TradeType = 1,
                OpenPrice = 2720m,
                ClosePrice = 2740m,
                StopLoss = 2710m, // Risk = 10, Reward = 20 -> 2.0R
                OpenTime = new DateTime(2026, 10, 29, 13, 0, 0, DateTimeKind.Utc),
                CloseTime = new DateTime(2026, 10, 29, 14, 30, 0, DateTimeKind.Utc)
            };

            var res = TradeReconciliationEngine.ReconcileDeal(dealDto, trade, "FundedTraderMarkets");

            Assert.NotNull(res);
            Assert.Equal(288m, trade.NetProfit);
            Assert.Equal(2.00m, trade.RMultiple);
            Assert.Equal(TradeReconciliationEngine.SESSION_NEW_YORK, trade.SessionName);
            Assert.Contains("MT5 Ticket #987654", trade.Notes);
            Assert.Contains("Pos #123456", trade.Notes);
            Assert.Contains("Dur: 1h 30m", trade.Notes);
        }
    }
}
