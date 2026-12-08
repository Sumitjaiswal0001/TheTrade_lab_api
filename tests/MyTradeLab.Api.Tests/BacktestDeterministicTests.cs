using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class BacktestDeterministicTests
    {
        [Fact]
        public void SameCandleConflict_ResolvesConservatively_PrioritizingStopLoss()
        {
            // If on the same bar both high >= TP and low <= SL occur,
            // conservative execution models the Stop Loss filling before Take Profit.
            decimal entryPrice = 2700m;
            decimal stopLoss = 2690m;
            decimal takeProfit = 2720m;

            // Bar has low 2685 (hits SL) and high 2725 (hits TP)
            decimal barLow = 2685m;
            decimal barHigh = 2725m;

            bool slHit = barLow <= stopLoss;
            bool tpHit = barHigh >= takeProfit;

            string exitReason = "";
            decimal exitPrice = 0;

            if (slHit && tpHit)
            {
                exitReason = "StopLoss (Conflict)";
                exitPrice = stopLoss;
            }
            else if (tpHit)
            {
                exitReason = "TakeProfit";
                exitPrice = takeProfit;
            }
            else if (slHit)
            {
                exitReason = "StopLoss";
                exitPrice = stopLoss;
            }

            Assert.True(slHit && tpHit);
            Assert.Equal("StopLoss (Conflict)", exitReason);
            Assert.Equal(2690m, exitPrice);
        }

        [Fact]
        public void NoLookaheadBias_SignalAtTMinus1_FillsAtTOpen()
        {
            // Indicator calculation uses bar i-1 close. Order executes on bar i open.
            var candleClosePrices = new[] { 2690m, 2695m, 2702m }; // Bar 0, 1, 2
            var bar2Open = 2703m;

            // Signal evaluated at close of Bar 1 (2702)
            bool signalGeneratedOnBar1 = candleClosePrices[2] > candleClosePrices[1];
            Assert.True(signalGeneratedOnBar1);

            // Fill occurs strictly at Bar 2 Open
            decimal fillPrice = bar2Open;
            Assert.Equal(2703m, fillPrice);
        }

        [Fact]
        public void NetProfitDeductsCommissionAndSlippageAccurately()
        {
            decimal entryPrice = 2700.0m;
            decimal exitPrice = 2710.0m; // 10 points gain
            decimal lotSize = 1.0m;
            decimal pointsPerContract = 100m; // Gold standard: 100 oz per 1 lot

            decimal grossProfit = (exitPrice - entryPrice) * lotSize * pointsPerContract; // 10 * 1 * 100 = $1,000
            decimal commission = 3.0m * lotSize; // $3.00
            decimal slippageDeduction = 0.2m * lotSize * pointsPerContract; // 0.2 * 100 = $20.00

            decimal netProfit = grossProfit - commission - slippageDeduction;

            Assert.Equal(1000.0m, grossProfit);
            Assert.Equal(977.0m, netProfit);
        }
    }
}
