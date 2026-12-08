using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ProjectAPI.Models.MarketData;
using ProjectAPI.Services.MarketData;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class UnifiedMarketDataServiceTests
    {
        [Fact]
        public void InstrumentSpecification_CorrectlyIdentifiesForexAndCrypto()
        {
            var service = new UnifiedMarketDataService();

            var xauSpec = service.GetInstrumentSpec("XAUUSD");
            Assert.NotNull(xauSpec);
            Assert.Equal("XAUUSD", xauSpec.Symbol);

            var btcSpec = service.GetInstrumentSpec("BTCUSDT");
            Assert.NotNull(btcSpec);
            Assert.Equal("BTCUSDT", btcSpec.Symbol);
        }

        [Fact]
        public async Task ValidateCandleSeriesAsync_DetectsSyntheticCandles()
        {
            var service = new UnifiedMarketDataService();

            var candles = new List<CanonicalCandle>
            {
                new CanonicalCandle
                {
                    Symbol = "EURUSD",
                    Timeframe = "M15",
                    TimestampUtc = 1700000000,
                    Open = 1.0800m,
                    High = 1.0820m,
                    Low = 1.0790m,
                    Close = 1.0810m,
                    Volume = 100,
                    Provenance = DataProvenance.SyntheticBrownian
                }
            };

            var report = await service.ValidateCandleSeriesAsync(candles);

            Assert.Equal(1, report.RejectedSyntheticCount);
            Assert.False(report.IsValidSeries);
        }

        [Fact]
        public async Task ValidateCandleSeriesAsync_AcceptsValidBrokerHistoricalData()
        {
            var service = new UnifiedMarketDataService();

            var candles = new List<CanonicalCandle>
            {
                new CanonicalCandle
                {
                    Symbol = "EURUSD",
                    Timeframe = "M15",
                    TimestampUtc = 1700000000,
                    Open = 1.0800m,
                    High = 1.0820m,
                    Low = 1.0790m,
                    Close = 1.0810m,
                    Volume = 100,
                    Provenance = DataProvenance.BrokerHistorical
                },
                new CanonicalCandle
                {
                    Symbol = "EURUSD",
                    Timeframe = "M15",
                    TimestampUtc = 1700000900,
                    Open = 1.0810m,
                    High = 1.0830m,
                    Low = 1.0805m,
                    Close = 1.0825m,
                    Volume = 120,
                    Provenance = DataProvenance.BrokerHistorical
                }
            };

            var report = await service.ValidateCandleSeriesAsync(candles);

            Assert.Equal(0, report.RejectedSyntheticCount);
            Assert.Equal(2, report.ValidBarsCount);
            Assert.True(report.IsValidSeries);
        }
    }
}
