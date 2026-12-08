using System;
using Project;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class InstrumentSpecificationServiceTests
    {
        private readonly IInstrumentSpecificationService _service = InstrumentSpecificationService.Instance;

        [Fact]
        public void GetSpecification_XAUUSD_FundedTraderMarkets_Returns100OzContract()
        {
            var result = _service.GetSpecification("FundedTraderMarkets", "MT5", "XAUUSD");

            Assert.True(result.IsAvailable);
            Assert.Equal(100m, result.ContractSize);
            Assert.Equal(0.01m, result.TickSize);
            Assert.Equal(1.00m, result.TickValue);
            Assert.Equal("USD", result.Specification.ProfitCurrency);
            Assert.Equal("USD", result.Specification.AccountCurrency);
            Assert.True(result.Specification.IsVerified);
        }

        [Fact]
        public void GetSpecification_XAUTUSD_DeltaExchange_Returns0Point001OzContract()
        {
            var result = _service.GetSpecification("Delta Exchange India", "DeltaExchange", "XAUTUSD");

            Assert.True(result.IsAvailable);
            Assert.Equal(0.001m, result.ContractSize);
            Assert.Equal(0.01m, result.TickSize);
            Assert.Equal("INR", result.Specification.AccountCurrency);
            Assert.True(result.Specification.IsVerified);
        }

        [Fact]
        public void GetSpecification_PAXGUSD_DeltaExchange_Returns0Point001OzContract()
        {
            var result = _service.GetSpecification("Delta Exchange India", "DeltaExchange", "PAXGUSD");

            Assert.True(result.IsAvailable);
            Assert.Equal(0.001m, result.ContractSize);
            Assert.True(result.Specification.IsVerified);
        }

        [Fact]
        public void GetSpecification_XAGUSD_FundedTraderMarkets_Returns5000OzContract()
        {
            var result = _service.GetSpecification("FundedTraderMarkets", "MT5", "XAGUSD");

            Assert.True(result.IsAvailable);
            Assert.Equal(5000m, result.ContractSize);
            Assert.Equal(0.001m, result.TickSize);
            Assert.Equal(5.00m, result.TickValue);
        }

        [Fact]
        public void GetSpecification_EURUSD_FundedTraderMarkets_Returns100000StandardLot()
        {
            var result = _service.GetSpecification("FundedTraderMarkets", "MT5", "EURUSD");

            Assert.True(result.IsAvailable);
            Assert.Equal(100000m, result.ContractSize);
            Assert.Equal(0.00001m, result.TickSize);
            Assert.Equal(1.00m, result.TickValue);
        }

        [Fact]
        public void GetSpecification_USDJPY_FundedTraderMarkets_ReturnsStandardForexWithJpyProfitCurrency()
        {
            var result = _service.GetSpecification("FundedTraderMarkets", "MT5", "USDJPY");

            Assert.True(result.IsAvailable);
            Assert.Equal(100000m, result.ContractSize);
            Assert.Equal(0.001m, result.TickSize);
            Assert.Equal("JPY", result.Specification.ProfitCurrency);
        }

        [Fact]
        public void GetSpecification_BTCUSD_FundedTraderMarkets_Returns1BtcContract()
        {
            var result = _service.GetSpecification("FundedTraderMarkets", "MT5", "BTCUSD");

            Assert.True(result.IsAvailable);
            Assert.Equal(1m, result.ContractSize);
        }

        [Fact]
        public void GetSpecification_BTCUSD_DeltaExchange_Returns0Point001BtcPerpContract()
        {
            var result = _service.GetSpecification("Delta Exchange India", "DeltaExchange", "BTCUSD");

            Assert.True(result.IsAvailable);
            Assert.Equal(0.001m, result.ContractSize);
        }

        [Fact]
        public void GetSpecification_DifferentBrokersSameSymbol_NeverAssumesIdenticalContractSize()
        {
            // FundedTraderMarkets standard XAUUSD = 100 oz
            var standardResult = _service.GetSpecification("FundedTraderMarkets", "MT5", "XAUUSD");
            // PropFirmMini mini XAUUSD = 10 oz
            var miniResult = _service.GetSpecification("PropFirmMini", "MT5", "XAUUSD");

            Assert.True(standardResult.IsAvailable);
            Assert.True(miniResult.IsAvailable);
            Assert.Equal(100m, standardResult.ContractSize);
            Assert.Equal(10m, miniResult.ContractSize);
            Assert.NotEqual(standardResult.ContractSize, miniResult.ContractSize);
        }

        [Fact]
        public void GetSpecification_UnknownSymbol_ReturnsCalculationUnavailable()
        {
            var result = _service.GetSpecification("RandomBroker", "RandomExchange", "UNKNOWN_COIN_XYZ");

            Assert.False(result.IsAvailable);
            Assert.Equal(0m, result.ContractSize);
            Assert.Contains("Calculation Unavailable", result.StatusMessage);
        }

        [Fact]
        public void CalculateMonetaryRisk_UnknownSymbol_ReturnsZeroAndUnavailableWithoutFabrication()
        {
            decimal risk = _service.CalculateMonetaryRisk(
                "UnknownBroker", "UnknownExchange", "UNKNOWN_TOKEN",
                volume: 1.0m, openPrice: 100m, stopLoss: 95m, tradeType: 1,
                out bool isAvailable, out string statusMessage);

            Assert.False(isAvailable);
            Assert.Equal(0m, risk);
            Assert.Contains("Calculation Unavailable", statusMessage);
        }

        [Fact]
        public void CalculateMonetaryRisk_XAUUSD_Standard1Lot1DollarRisk_Calculates100Dollars()
        {
            // 1 lot of XAUUSD, open 2650, SL 2649 = $1 risk distance * 1 lot * 100 oz = $100 risk
            decimal risk = _service.CalculateMonetaryRisk(
                "FundedTraderMarkets", "MT5", "XAUUSD",
                volume: 1.0m, openPrice: 2650m, stopLoss: 2649m, tradeType: 1,
                out bool isAvailable, out string statusMessage);

            Assert.True(isAvailable);
            Assert.Equal(100.00m, risk);
        }

        [Fact]
        public void CalculateMonetaryRisk_XAUTUSD_DeltaExchange100Contracts1DollarRisk_Calculates0Point10Dollars()
        {
            // 100 contracts of XAUTUSD on Delta = 100 * $1 * 0.001 oz = $0.10 risk
            decimal risk = _service.CalculateMonetaryRisk(
                "Delta Exchange India", "DeltaExchange", "XAUTUSD",
                volume: 100m, openPrice: 2650m, stopLoss: 2649m, tradeType: 1,
                out bool isAvailable, out string statusMessage);

            Assert.True(isAvailable);
            Assert.Equal(0.10m, risk);
        }

        [Fact]
        public void CalculatePositionSize_CalculatesAccurateLotsAndClampsToBounds()
        {
            // Desire $500 risk, entry 2650, SL 2645 ($5 risk distance) on standard XAUUSD (100 oz):
            // Lots = 500 / (5 * 100) = 1.00 lot
            var lots = _service.CalculatePositionSize(
                "FundedTraderMarkets", "MT5", "XAUUSD",
                riskAmount: 500m, openPrice: 2650m, stopLoss: 2645m,
                out bool isAvailable, out string statusMessage);

            Assert.True(isAvailable);
            Assert.NotNull(lots);
            Assert.Equal(1.00m, lots.Value);
        }
    }
}
