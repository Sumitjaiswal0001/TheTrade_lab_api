using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class AnalyticsCalculationTests
    {
        [Fact]
        public void WinRate_CalculatedAccurately()
        {
            int total = 20;
            int wins = 12;
            decimal winRate = Math.Round(((decimal)wins / total) * 100m, 2);

            Assert.Equal(60.00m, winRate);
        }

        [Fact]
        public void ProfitFactor_WithZeroGrossLoss_ReturnsSafeSentinel()
        {
            decimal grossProfit = 1500m;
            decimal grossLoss = 0m;
            decimal pf = grossLoss > 0 ? Math.Round(grossProfit / grossLoss, 2) : (grossProfit > 0 ? 999m : 0);

            Assert.Equal(999m, pf);
        }

        [Fact]
        public void ProfitFactor_WithNormalLosses_ReturnsCorrectRatio()
        {
            decimal grossProfit = 3000m;
            decimal grossLoss = 1500m;
            decimal pf = Math.Round(grossProfit / grossLoss, 2);

            Assert.Equal(2.00m, pf);
        }

        [Fact]
        public void Expectancy_CalculatedCorrectly()
        {
            decimal winRate = 60m; // 60%
            decimal lossRate = 40m; // 40%
            decimal avgWin = 200m;
            decimal avgLoss = 100m;

            // (0.60 * 200) - (0.40 * 100) = 120 - 40 = 80
            decimal expectancy = Math.Round(((winRate / 100m) * avgWin) - ((lossRate / 100m) * avgLoss), 2);

            Assert.Equal(80.00m, expectancy);
        }

        [Fact]
        public void Drawdown_HighWaterMarkPeakToTrough_CalculatedAccurately()
        {
            decimal startingBalance = 10000m;
            var tradeProfits = new[] { 500m, 500m, -1200m, 300m, -600m, 1500m };

            decimal runningEquity = startingBalance;
            decimal hwm = startingBalance;
            decimal maxDdAmount = 0m;
            decimal maxDdPercent = 0m;

            foreach (var pnl in tradeProfits)
            {
                runningEquity += pnl;
                if (runningEquity > hwm) hwm = runningEquity;

                decimal ddAmt = hwm - runningEquity;
                decimal ddPct = hwm > 0 ? (ddAmt / hwm) * 100m : 0;

                if (ddAmt > maxDdAmount) maxDdAmount = ddAmt;
                if (ddPct > maxDdPercent) maxDdPercent = ddPct;
            }

            // HWM reaches 11000 after first two trades.
            // Third trade drops to 9800 -> Drawdown = 1200 / 11000 = 10.909%
            // Fifth trade drops from 10100 to 9500 -> Drawdown from HWM(11000) = 1500 / 11000 = 13.636%
            Assert.Equal(1500m, maxDdAmount);
            Assert.Equal(13.64m, Math.Round(maxDdPercent, 2));
        }

        [Fact]
        public void Streaks_TrackConsecutiveWinsAndLossesAccurately()
        {
            var pnlSequence = new[] { 100m, 200m, 150m, -50m, -80m, 300m };

            int maxWinStreak = 0;
            int maxLossStreak = 0;
            int tempWin = 0;
            int tempLoss = 0;

            foreach (var pnl in pnlSequence)
            {
                if (pnl > 0)
                {
                    tempWin++;
                    tempLoss = 0;
                    if (tempWin > maxWinStreak) maxWinStreak = tempWin;
                }
                else if (pnl < 0)
                {
                    tempLoss++;
                    tempWin = 0;
                    if (tempLoss > maxLossStreak) maxLossStreak = tempLoss;
                }
            }

            Assert.Equal(3, maxWinStreak);
            Assert.Equal(2, maxLossStreak);
        }
    }
}
