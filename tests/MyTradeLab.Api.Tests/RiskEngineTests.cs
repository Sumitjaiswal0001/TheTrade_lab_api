using System;
using Project;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class RiskEngineTests
    {
        [Fact]
        public void CalculateRMultiple_WithLongWinningTrade_ReturnsCorrectPositiveR()
        {
            // Open = 2700, Close = 2730, SL = 2690 -> Risk = 10, Reward = 30 -> 3.00R
            decimal openPrice = 2700m;
            decimal? closePrice = 2730m;
            decimal? stopLoss = 2690m;
            byte tradeType = 1; // Buy

            var r = RiskEngine.CalculateRMultiple(openPrice, closePrice, stopLoss, tradeType);

            Assert.Equal(3.00m, r);
        }

        [Fact]
        public void CalculateRMultiple_WithShortWinningTrade_ReturnsCorrectPositiveR()
        {
            // Open = 2740, Close = 2720, SL = 2750 -> Risk = 10, Reward = 20 -> 2.00R
            decimal openPrice = 2740m;
            decimal? closePrice = 2720m;
            decimal? stopLoss = 2750m;
            byte tradeType = 2; // Sell

            var r = RiskEngine.CalculateRMultiple(openPrice, closePrice, stopLoss, tradeType);

            Assert.Equal(2.00m, r);
        }

        [Fact]
        public void CalculateRMultiple_WithLosingTrade_ReturnsNegativeOneR()
        {
            // Open = 2700, Close = 2690, SL = 2690 -> Risk = 10, Reward = -10 -> -1.00R
            decimal openPrice = 2700m;
            decimal? closePrice = 2690m;
            decimal? stopLoss = 2690m;
            byte tradeType = 1; // Buy

            var r = RiskEngine.CalculateRMultiple(openPrice, closePrice, stopLoss, tradeType);

            Assert.Equal(-1.00m, r);
        }

        [Fact]
        public void CalculateRMultiple_WithNullOrZeroStopLoss_ReturnsNullOrZero()
        {
            Assert.Null(RiskEngine.CalculateRMultiple(2700m, 2730m, null, 1));
            Assert.Null(RiskEngine.CalculateRMultiple(2700m, null, 2690m, 1));
            Assert.Equal(0.0m, RiskEngine.CalculateRMultiple(2700m, 2730m, 2700m, 1)); // Zero risk fallback
        }

        [Fact]
        public void CalculateDrawdownPercent_WhenInProfit_ReturnsZero()
        {
            decimal referenceCapital = 100000m;
            decimal currentEquity = 105000m;

            var dd = RiskEngine.CalculateDrawdownPercent(referenceCapital, currentEquity);

            Assert.Equal(0.0m, dd);
        }

        [Fact]
        public void CalculateDrawdownPercent_WhenInDrawdown_ReturnsCorrectPercent()
        {
            decimal referenceCapital = 100000m;
            decimal currentEquity = 94500m; // $5,500 drawdown

            var dd = RiskEngine.CalculateDrawdownPercent(referenceCapital, currentEquity);

            Assert.Equal(5.50m, dd);
        }

        [Fact]
        public void IsDailyDrawdownBreached_WhenExceedsLimit_ReturnsTrue()
        {
            decimal? dailyStartingEquity = 100000m;
            decimal currentEquity = 94500m; // 5.5% drawdown
            decimal? maxDailyLimit = 5.0m;

            bool breached = RiskEngine.IsDailyDrawdownBreached(dailyStartingEquity, currentEquity, maxDailyLimit);

            Assert.True(breached);
        }

        [Fact]
        public void IsDailyDrawdownBreached_WhenWithinBuffer_ReturnsFalse()
        {
            decimal? dailyStartingEquity = 100000m;
            decimal currentEquity = 98000m; // 2.0% drawdown
            decimal? maxDailyLimit = 5.0m;

            bool breached = RiskEngine.IsDailyDrawdownBreached(dailyStartingEquity, currentEquity, maxDailyLimit);

            Assert.False(breached);
        }

        [Fact]
        public void IsOverallDrawdownBreached_WhenExceedsLimit_ReturnsTrue()
        {
            decimal initialBalance = 100000m;
            decimal currentEquity = 89000m; // 11.0% drawdown
            decimal? maxOverallLimit = 10.0m;

            bool breached = RiskEngine.IsOverallDrawdownBreached(initialBalance, currentEquity, maxOverallLimit);

            Assert.True(breached);
        }
    }
}
