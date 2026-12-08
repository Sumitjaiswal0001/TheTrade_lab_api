using System;
using System.Collections.Generic;
using System.Linq;
using Project;
using Project.DeltaExchange;
using Project.MetaApi;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class Phase1BTradeReliabilityTests
    {
        // =========================================================================
        // 1. BUY / SELL & INSTRUMENT-SPECIFIC P&L CALCULATIONS
        // =========================================================================

        [Fact]
        public void RealizedPnL_BuyAndSell_XauUsdStandardVsMini_CalculatesAccurately()
        {
            var svc = InstrumentSpecificationService.Instance;

            // Standard XAUUSD (100 oz/lot): Buy 0.50 lot 2650 -> 2665 = +$750 gross, -7 comm, -2 swap = $741 net
            var buyStandard = svc.CalculateRealizedPnL("FundedTraderMarkets", "MT5", "XAUUSD", 1, 0.50m, 2650m, 2665m, -7m, -2m, 0m);
            Assert.True(buyStandard.IsAvailable);
            Assert.Equal(100m, buyStandard.ContractSize);
            Assert.Equal(750.00m, buyStandard.GrossProfit);
            Assert.Equal(741.00m, buyStandard.NetProfit);

            // Standard XAUUSD Sell: Sell 0.50 lot 2665 -> 2650 = +$750 gross
            var sellStandard = svc.CalculateRealizedPnL("FundedTraderMarkets", "MT5", "XAUUSD", 2, 0.50m, 2665m, 2650m, -7m, 0m, 0m);
            Assert.True(sellStandard.IsAvailable);
            Assert.Equal(750.00m, sellStandard.GrossProfit);
            Assert.Equal(743.00m, sellStandard.NetProfit);

            // PropFirmMini XAUUSD (10 oz/lot): Buy 0.50 lot 2650 -> 2665 = +$75 gross
            var buyMini = svc.CalculateRealizedPnL("PropFirmMini", "MT5", "XAUUSD", 1, 0.50m, 2650m, 2665m, -1m, 0m, 0m);
            Assert.True(buyMini.IsAvailable);
            Assert.Equal(10m, buyMini.ContractSize);
            Assert.Equal(75.00m, buyMini.GrossProfit);
            Assert.Equal(74.00m, buyMini.NetProfit);
        }

        [Fact]
        public void RealizedPnL_UsdJpyAndDeltaBtc_AppliesInstrumentSpecificRules()
        {
            var svc = InstrumentSpecificationService.Instance;

            // USDJPY (ProfitCurrency=JPY, AccountCurrency=USD): Sell 1.0 lot 155.00 -> 150.00
            // Raw JPY = 5.00 * 1.0 * 100,000 = 500,000 JPY / 150.00 = $3,333.33 USD
            var usdJpy = svc.CalculateRealizedPnL("FundedTraderMarkets", "MT5", "USDJPY", 2, 1.0m, 155.00m, 150.00m, -6m, 1.50m, 0m);
            Assert.True(usdJpy.IsAvailable);
            Assert.Equal(3333.33m, usdJpy.GrossProfit);
            Assert.Equal(3328.83m, usdJpy.NetProfit);

            // Delta Exchange India BTCUSD (0.001 BTC/contract, INR rate 85): Buy 100 contracts 60000 -> 62000
            // Gross USD = 2000 * 100 * 0.001 = $200 * 85 = 17,000 INR
            var deltaBtc = svc.CalculateRealizedPnL("Delta Exchange India", "DeltaExchange", "BTCUSD", 1, 100m, 60000m, 62000m, 0m, 0m, -150m, 85m);
            Assert.True(deltaBtc.IsAvailable);
            Assert.Equal(0.001m, deltaBtc.ContractSize);
            Assert.Equal(17000.00m, deltaBtc.GrossProfit);
            Assert.Equal(16850.00m, deltaBtc.NetProfit);
        }

        [Fact]
        public void RealizedVsUnrealizedPnL_StrictlySeparatedForOpenPositions()
        {
            var svc = InstrumentSpecificationService.Instance;

            var openDeal = new Mt5Deal
            {
                DealTicket = 501,
                PositionTicket = 9001,
                Symbol = "XAUUSD",
                DealType = "DEAL_TYPE_BUY",
                EntryType = "DEAL_ENTRY_IN",
                Volume = 1.0m,
                Price = 2700m,
                Commission = -7m,
                ExecutionTimeUtc = new DateTime(2026, 5, 1, 9, 0, 0, DateTimeKind.Utc)
            };

            var aggregated = MetaApiTradeAggregationEngine.AggregateDeals(new[] { openDeal });
            Assert.Single(aggregated);
            Assert.False(aggregated[0].IsClosed);
            Assert.Equal(0m, aggregated[0].GrossProfit);
            Assert.Equal(0m, aggregated[0].NetProfit); // Realized P&L must remain 0 while open

            var unrealized = svc.CalculateUnrealizedPnL("FundedTraderMarkets", "MT5", "XAUUSD", 1, 1.0m, 2700m, 2712m, swap: -1.50m);
            Assert.True(unrealized.IsAvailable);
            Assert.Equal(1200.00m, unrealized.GrossProfit);
            Assert.Equal(1198.50m, unrealized.NetProfit);
        }

        // =========================================================================
        // 2. PARTIAL EXITS, SCALE-INS & COMMISSIONS / SWAPS WITHOUT DOUBLE-COUNTING
        // =========================================================================

        [Fact]
        public void PartialExits_MetaApi_ProratesEntryCommissionAndSeparatesRemainingOpenVolume()
        {
            var deals = new List<Mt5Deal>
            {
                new Mt5Deal
                {
                    DealTicket = 1,
                    PositionTicket = 7001,
                    Symbol = "EURUSD",
                    DealType = "DEAL_TYPE_BUY",
                    EntryType = "DEAL_ENTRY_IN",
                    Volume = 2.0m,
                    Price = 1.10000m,
                    Commission = -10.00m, // $5 per lot entry commission
                    ExecutionTimeUtc = new DateTime(2026, 5, 2, 8, 0, 0, DateTimeKind.Utc)
                },
                new Mt5Deal
                {
                    DealTicket = 2,
                    PositionTicket = 7001,
                    Symbol = "EURUSD",
                    DealType = "DEAL_TYPE_SELL",
                    EntryType = "DEAL_ENTRY_OUT",
                    Volume = 1.0m, // Partial exit of half the position
                    Price = 1.10500m,
                    Profit = 500.00m,
                    Commission = -5.00m,
                    Swap = -1.50m,
                    ExecutionTimeUtc = new DateTime(2026, 5, 2, 12, 0, 0, DateTimeKind.Utc)
                }
            };

            var results = MetaApiTradeAggregationEngine.AggregateDeals(deals);
            Assert.Single(results);

            var t = results[0];
            Assert.False(t.IsClosed);
            Assert.Equal(2.0m, t.EntryVolume);
            Assert.Equal(1.0m, t.ExitVolume);
            Assert.Equal(1.0m, t.RemainingVolume);
            // Only 50% of entry commission (-5.00) + exit commission (-5.00) = -10.00
            Assert.Equal(-10.00m, t.Commission);
            Assert.Equal(500.00m, t.GrossProfit);
            Assert.Equal(488.50m, t.NetProfit); // 500 - 10 - 1.50
        }

        [Fact]
        public void PartialExits_DeltaExchange_ComputesWeightedAvgExitPriceAndProratesFlipFee()
        {
            var fills = new List<DeltaFill>
            {
                // Long 2 contracts @ 50,000 (fee 10)
                new DeltaFill { Id = "f1", OrderId = "o1", ProductSymbol = "BTCUSD", Side = "buy", Size = 2m, Price = 50000m, Fee = 10m, RealizedPnl = 0m, CreatedAt = "2026-05-03T10:00:00Z" },
                // Partial exit 1 contract @ 52,000 (fee 5)
                new DeltaFill { Id = "f2", OrderId = "o2", ProductSymbol = "BTCUSD", Side = "sell", Size = 1m, Price = 52000m, Fee = 5m, RealizedPnl = 2m, CreatedAt = "2026-05-03T11:00:00Z" },
                // Flip fill: sell 2 contracts @ 54,000 (fee 10 -> 5 for closing long, 5 for opening 1 short)
                new DeltaFill { Id = "f3", OrderId = "o3", ProductSymbol = "BTCUSD", Side = "sell", Size = 2m, Price = 54000m, Fee = 10m, RealizedPnl = 4m, CreatedAt = "2026-05-03T12:00:00Z" }
            };

            var reconciled = DeltaExchangeReconciliationEngine.ReconcileFills(fills);
            Assert.Equal(2, reconciled.Count);

            var first = reconciled[0];
            Assert.True(first.IsClosed);
            Assert.Equal(53000m, first.WeightedAvgClosePrice); // Weighted avg of 1@52000 and 1@54000
            Assert.Equal(20m, first.Fee); // 10 + 5 + 5 (no double-counting)

            var flipped = reconciled[1];
            Assert.False(flipped.IsClosed);
            Assert.Equal((byte)2, flipped.TradeType); // Short
            Assert.Equal(1m, flipped.EntryVolume);
            Assert.Equal(5m, flipped.Fee); // Remaining half of flip fill fee
            Assert.Equal(0m, flipped.NetProfit); // Open trade has 0 realized PnL
        }

        [Fact]
        public void Mt5CsvParser_ScaleInAndPartialExits_PreservesEntryAveragesAndProratesCommissionWithoutDoubleCounting()
        {
            string csv = string.Join("\n", new[]
            {
                "Time\tDeal\tSymbol\tType\tDirection\tVolume\tPrice\tOrder\tCommission\tFee\tSwap\tProfit\tComment",
                "2026.05.04 08:00:00\t101\tXAUUSD\tbuy\tin\t1.00\t2700.00\t501\t-4.00\t0.00\t0.00\t0.00\tEntry 1",
                "2026.05.04 08:30:00\t102\tXAUUSD\tbuy\tin\t1.00\t2710.00\t501\t-4.00\t0.00\t0.00\t0.00\tScale In",
                "2026.05.04 10:00:00\t103\tXAUUSD\tsell\tout\t1.00\t2720.00\t501\t-4.00\t0.00\t-1.00\t1500.00\tPartial TP1",
                "2026.05.04 12:00:00\t104\tXAUUSD\tsell\tout\t1.00\t2730.00\t501\t-4.00\t0.00\t-1.00\t2500.00\tFinal TP2"
            });

            var parsed = Mt5CsvParser.Parse(csv, destinationTradingAccountId: 1);
            Assert.Empty(parsed.Summary.Errors);
            Assert.Equal(2, parsed.Trades.Count);

            // Both partial exits should reference weighted average entry price 2705.00 and prorated entry commission -4.00 each
            Assert.Equal(2705.00m, parsed.Trades[0].OpenPrice);
            Assert.Equal(-8.00m, parsed.Trades[0].Commission);
            Assert.Equal(1491.00m, parsed.Trades[0].NetProfit); // 1500 - 8 - 1

            Assert.Equal(2705.00m, parsed.Trades[1].OpenPrice);
            Assert.Equal(-8.00m, parsed.Trades[1].Commission);
            Assert.Equal(2491.00m, parsed.Trades[1].NetProfit); // 2500 - 8 - 1
            Assert.Equal(0m, parsed.Trades[1].RemainingVolume);
        }

        [Fact]
        public void RiskEngine_DeltaExchangeFeeMirroredInCommission_DoesNotDoubleCountFees()
        {
            var trades = new List<Trade>
            {
                new Trade
                {
                    Symbol = "BTCUSD",
                    Source = "DeltaExchange",
                    TradeType = 1,
                    Volume = 10m,
                    OpenPrice = 60000m,
                    ClosePrice = 61000m,
                    OpenTime = DateTime.UtcNow.AddHours(-2),
                    CloseTime = DateTime.UtcNow,
                    GrossProfit = 100m,
                    Commission = 12m, // Legacy mirrored Fee
                    Fee = 12m,
                    NetProfit = 88m,
                    Status = 1
                }
            };

            var metrics = RiskEngine.CalculateAggregateMetrics(trades, 1000m);
            Assert.Equal(12m, metrics.TotalFee);
            Assert.Equal(0m, metrics.TotalCommission);
            Assert.Equal(88m, metrics.NetProfit);
        }

        // =========================================================================
        // 3. ZERO-P&L TRADES & DASHBOARD AGGREGATION CONSISTENCY
        // =========================================================================

        [Fact]
        public void ZeroPnLTrades_TreatedAsBreakevenAcrossMetricsAndStreaks()
        {
            var trades = new List<Trade>
            {
                new Trade
                {
                    TradeId = 1, Symbol = "EURUSD", TradeType = 1, Volume = 1m, OpenPrice = 1.10m, ClosePrice = 1.11m,
                    OpenTime = new DateTime(2026, 5, 5, 8, 0, 0, DateTimeKind.Utc),
                    CloseTime = new DateTime(2026, 5, 5, 9, 0, 0, DateTimeKind.Utc),
                    GrossProfit = 200m, NetProfit = 200m, Status = 1
                },
                new Trade
                {
                    TradeId = 2, Symbol = "EURUSD", TradeType = 1, Volume = 1m, OpenPrice = 1.10m, ClosePrice = 1.10m,
                    OpenTime = new DateTime(2026, 5, 5, 10, 0, 0, DateTimeKind.Utc),
                    CloseTime = new DateTime(2026, 5, 5, 11, 0, 0, DateTimeKind.Utc),
                    GrossProfit = 0m, NetProfit = 0m, Status = 1 // Zero-P&L scratch trade
                },
                new Trade
                {
                    TradeId = 3, Symbol = "EURUSD", TradeType = 2, Volume = 1m, OpenPrice = 1.10m, ClosePrice = 1.11m,
                    OpenTime = new DateTime(2026, 5, 5, 12, 0, 0, DateTimeKind.Utc),
                    CloseTime = new DateTime(2026, 5, 5, 13, 0, 0, DateTimeKind.Utc),
                    GrossProfit = -100m, NetProfit = -100m, Status = 1
                }
            };

            var metrics = RiskEngine.CalculateAggregateMetrics(trades, 10000m);

            Assert.Equal(3, metrics.TotalTrades);
            Assert.Equal(1, metrics.WinningTrades);
            Assert.Equal(1, metrics.LosingTrades); // Zero-P&L must NOT be counted as a loss
            Assert.Equal(1, metrics.BreakevenTrades);
            Assert.Equal(100m, metrics.NetProfit);
            Assert.Equal(200m, metrics.GrossProfit);
            Assert.Equal(100m, metrics.GrossLoss);
            Assert.Equal(2.00m, metrics.ProfitFactor);
            Assert.Equal(33.33m, metrics.WinRate);
            Assert.Equal(1, metrics.MaxConsecutiveWins);
            Assert.Equal(1, metrics.MaxConsecutiveLosses);
        }

        [Fact]
        public void TradeReconciliationEngine_IsCompletedTrade_ExcludesOpenAndIncompleteTrades()
        {
            var closed = new Trade { Status = 1, IsIncomplete = false, ClosePrice = 2710m, CloseTime = DateTime.UtcNow, NetProfit = 100m };
            var open = new Trade { Status = 1, IsIncomplete = false, ClosePrice = null, CloseTime = null, NetProfit = 0m };
            var incomplete = new Trade { Status = 1, IsIncomplete = true, ClosePrice = 2710m, CloseTime = DateTime.UtcNow, NetProfit = 50m };
            var nseHolding = new Trade
            {
                Status = 1, IsIncomplete = true, ClosePrice = null, CloseTime = null, NetProfit = 0m,
                Notes = "<!--HOLDING:OPEN_POSITION--> NSE Stock Holding"
            };

            Assert.True(TradeReconciliationEngine.IsCompletedTrade(closed));
            Assert.False(TradeReconciliationEngine.IsCompletedTrade(open));
            Assert.False(TradeReconciliationEngine.IsCompletedTrade(incomplete));
            Assert.False(TradeReconciliationEngine.IsCompletedTrade(nseHolding));
        }

        // =========================================================================
        // 4. DUPLICATE IMPORTS & DATA INTEGRITY VALIDATION
        // =========================================================================

        [Fact]
        public void BulkImport_DetectsInBatchAndExistingDuplicates_PreservesPartialExitsAndExistingRecords()
        {
            var account = new TradingAccount { TradingAccountId = 55, CurrentBalance = 10000m, CurrentEquity = 10000m, Status = 1 };

            var existing = new List<Trade>
            {
                new Trade
                {
                    TradeId = 1,
                    TradingAccountId = 55,
                    TicketId = 1001,
                    PositionTicket = 5001,
                    Symbol = "XAUUSD",
                    TradeType = 1,
                    Volume = 0.5m,
                    OpenPrice = 2700m,
                    ClosePrice = 2710m,
                    OpenTime = new DateTime(2026, 5, 1, 9, 0, 0, DateTimeKind.Utc),
                    CloseTime = new DateTime(2026, 5, 1, 10, 0, 0, DateTimeKind.Utc),
                    NetProfit = 500m
                }
            };

            var incoming = new List<Trade>
            {
                // Duplicate of existing by TicketId
                new Trade
                {
                    TicketId = 1001, PositionTicket = 5001, Symbol = "XAUUSD", TradeType = 1, Volume = 0.5m,
                    OpenPrice = 2700m, ClosePrice = 2710m,
                    OpenTime = new DateTime(2026, 5, 1, 9, 0, 0, DateTimeKind.Utc),
                    CloseTime = new DateTime(2026, 5, 1, 10, 0, 0, DateTimeKind.Utc),
                    NetProfit = 500m
                },
                // Second partial exit of same PositionTicket (5001) with distinct TicketId (1002) -> MUST be accepted
                new Trade
                {
                    TicketId = 1002, PositionTicket = 5001, Symbol = "XAUUSD", TradeType = 1, Volume = 0.5m,
                    OpenPrice = 2700m, ClosePrice = 2720m,
                    OpenTime = new DateTime(2026, 5, 1, 9, 0, 0, DateTimeKind.Utc),
                    CloseTime = new DateTime(2026, 5, 1, 11, 0, 0, DateTimeKind.Utc),
                    NetProfit = 1000m
                },
                // In-batch duplicate of 1002 -> MUST be rejected
                new Trade
                {
                    TicketId = 1002, PositionTicket = 5001, Symbol = "XAUUSD", TradeType = 1, Volume = 0.5m,
                    OpenPrice = 2700m, ClosePrice = 2720m,
                    OpenTime = new DateTime(2026, 5, 1, 9, 0, 0, DateTimeKind.Utc),
                    CloseTime = new DateTime(2026, 5, 1, 11, 0, 0, DateTimeKind.Utc),
                    NetProfit = 1000m
                },
                // Invalid trade (zero volume, invalid close < open) -> MUST be rejected by strict validation
                new Trade
                {
                    TicketId = 1003, Symbol = "EURUSD", TradeType = 1, Volume = 0m,
                    OpenPrice = 1.10m, ClosePrice = 1.11m,
                    OpenTime = new DateTime(2026, 5, 2, 10, 0, 0, DateTimeKind.Utc),
                    CloseTime = new DateTime(2026, 5, 2, 9, 0, 0, DateTimeKind.Utc)
                }
            };

            int dupCount;
            List<string> valErrors;
            var accepted = BulkImportEngine.ProcessTradeBatch(account, incoming, existing, 1, out dupCount, out valErrors, enforceStrictValidation: true);

            Assert.Single(accepted);
            Assert.Equal(1002, accepted[0].TicketId);
            Assert.Equal(2, dupCount);
            Assert.Single(valErrors);
            Assert.Single(existing); // Existing record was not deleted or overwritten
            Assert.Equal(10000m, account.CurrentBalance);
        }

        [Fact]
        public void Mt5CsvParser_RejectsInvalidPricesVolumeAndTimestampsSafely()
        {
            string badCsv = string.Join("\n", new[]
            {
                "OpenTime,CloseTime,Symbol,Type,Volume,OpenPrice,ClosePrice,Profit",
                "2026-05-01 12:00:00,2026-05-01 10:00:00,EURUSD,buy,1.0,1.10,1.11,100", // Close < Open
                "not-a-date,2026-05-01 10:00:00,EURUSD,buy,1.0,1.10,1.11,100",          // Invalid timestamp
                "2026-05-01 09:00:00,2026-05-01 10:00:00,EURUSD,buy,0,1.10,1.11,100",   // Zero volume
                "2026-05-01 09:00:00,2026-05-01 10:00:00,XAUUSD,buy,0.5,2700,2710,500"  // Valid
            });

            var parsed = Mt5CsvParser.Parse(badCsv, 1);

            Assert.Single(parsed.Trades);
            Assert.Equal("XAUUSD", parsed.Trades[0].Symbol);
            Assert.Equal(3, parsed.Summary.FailedRowsCount);
            Assert.Equal(3, parsed.Summary.Errors.Count);
        }
    }
}
