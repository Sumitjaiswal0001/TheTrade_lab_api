using System;
using Project;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class LiquidityRiskManagementTests
    {
        [Fact]
        public void CalculateAtrStopLoss_Long_PlacesStopBelowEntry()
        {
            decimal entry = 2700.0m;
            decimal atr = 10.0m;
            decimal multiplier = 1.5m;

            decimal sl = RiskEngine.CalculateAtrStopLoss(entry, atr, multiplier, 1); // 1 = Buy

            Assert.Equal(2685.0m, sl); // 2700 - (10 * 1.5) = 2685
        }

        [Fact]
        public void CalculateAtrStopLoss_Short_PlacesStopAboveEntry()
        {
            decimal entry = 2700.0m;
            decimal atr = 10.0m;
            decimal multiplier = 2.0m;

            decimal sl = RiskEngine.CalculateAtrStopLoss(entry, atr, multiplier, 2); // 2 = Sell

            Assert.Equal(2720.0m, sl); // 2700 + (10 * 2.0) = 2720
        }

        [Fact]
        public void CalculateTakeProfit_RespectsRiskRewardRatio()
        {
            decimal entry = 2700.0m;
            decimal stopLoss = 2680.0m; // 20 points risk
            decimal rr = 2.5m;

            decimal tp = RiskEngine.CalculateTakeProfit(entry, stopLoss, rr, 1); // Buy

            Assert.Equal(2750.0m, tp); // 2700 + (20 * 2.5) = 2750
        }

        [Fact]
        public void CalculateInstitutionalPositionSize_Gold_Uses100OzContract()
        {
            // Account equity: $10,000, Risk: 1% ($100), SL distance: $10
            // Gold contract: 100 oz per lot. Risk per lot = $10 * 100 = $1,000.
            // Lot size = $100 / $1,000 = 0.10 lots.
            decimal equity = 10000m;
            decimal riskPct = 1.0m;
            decimal entry = 2700m;
            decimal sl = 2690m; // 10 points

            decimal lotSize = RiskEngine.CalculateInstitutionalPositionSize(equity, riskPct, entry, sl, "XAUUSD");

            Assert.Equal(0.10m, lotSize);
        }

        [Fact]
        public void CalculateInstitutionalPositionSize_Forex_Uses100kLot()
        {
            // EURUSD: 100,000 contract size
            // Risk $100 on 20 pips ($0.0020)
            // Lot size = 100 / (0.0020 * 100,000) = 100 / 200 = 0.50 lots.
            decimal equity = 10000m;
            decimal riskPct = 1.0m;
            decimal entry = 1.0850m;
            decimal sl = 1.0830m;

            decimal lotSize = RiskEngine.CalculateInstitutionalPositionSize(equity, riskPct, entry, sl, "EURUSD");

            Assert.Equal(0.50m, lotSize);
        }

        [Fact]
        public void EvaluateHardRiskLock_TriggersOnDailyLossBreach()
        {
            decimal startingEquity = 100000m;
            decimal currentEquity = 94000m; // 6% loss
            decimal maxDailyLossPct = 5.0m;

            var result = RiskEngine.EvaluateHardRiskLock(startingEquity, currentEquity, maxDailyLossPct);

            Assert.True(result.IsLocked);
            Assert.False(result.CanExecuteSimulatedTrade);
            Assert.Equal("DAILY_LOSS_LIMIT", result.BreachType);
            Assert.Contains("Daily loss limit breached", result.LockReason);
        }

        [Fact]
        public void EvaluateHardRiskLock_TriggersOnConsecutiveLosses()
        {
            decimal startingEquity = 100000m;
            decimal currentEquity = 98000m; // 2% loss (within 5% daily limit)
            decimal maxDailyLossPct = 5.0m;
            int consecutiveLosses = 4;
            int maxConsecutiveLosses = 3;

            var result = RiskEngine.EvaluateHardRiskLock(startingEquity, currentEquity, maxDailyLossPct, consecutiveLosses, maxConsecutiveLosses);

            Assert.True(result.IsLocked);
            Assert.False(result.CanExecuteSimulatedTrade);
            Assert.Equal("CONSECUTIVE_LOSS_LIMIT", result.BreachType);
            Assert.Contains("Maximum consecutive loss limit reached", result.LockReason);
        }

        [Fact]
        public void EvaluateHardRiskLock_AllowsTradingWhenHealthy()
        {
            decimal startingEquity = 100000m;
            decimal currentEquity = 99000m; // 1% drawdown (within 5%)
            decimal maxDailyLossPct = 5.0m;
            int consecutiveLosses = 1;

            var result = RiskEngine.EvaluateHardRiskLock(startingEquity, currentEquity, maxDailyLossPct, consecutiveLosses, 3);

            Assert.False(result.IsLocked);
            Assert.True(result.CanExecuteSimulatedTrade);
            Assert.Equal("NONE", result.BreachType);
        }
    }
}
