using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Project;
using Project.MetaApi;
using ProjectAPI.Services.MetaApi;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class MockMetaApiService : IMetaApiService
    {
        public bool ThrowRateLimitOnce { get; set; }
        public int RateLimitCallCount { get; set; }
        public bool ThrowTimeout { get; set; }

        public Task<MetaApiAccountResponse> CreateAccountAsync(MetaApiCreateAccountRequest request)
        {
            ExecutionGuard.AssertExecutionProhibited();
            if (string.IsNullOrWhiteSpace(request.Login)) throw new ArgumentException("Login required");

            return Task.FromResult(new MetaApiAccountResponse
            {
                Id = "meta-acc-" + request.Login,
                Name = request.Name,
                Login = request.Login,
                Server = request.Server,
                Platform = request.Platform,
                Region = request.Region,
                State = "DEPLOYING",
                ConnectionStatus = "DISCONNECTED"
            });
        }

        public Task<MetaApiAccountResponse> GetAccountAsync(string accountId)
        {
            ExecutionGuard.AssertExecutionProhibited();
            return Task.FromResult(new MetaApiAccountResponse
            {
                Id = accountId,
                Name = "Test Account",
                Login = "264597",
                Server = "FundedTraderMarkets-Server",
                Platform = "mt5",
                Region = "new-york",
                State = "DEPLOYED",
                ConnectionStatus = "CONNECTED"
            });
        }

        public Task<List<MetaApiAccountResponse>> GetAccountsAsync()
        {
            return Task.FromResult(new List<MetaApiAccountResponse>());
        }

        public Task DeployAccountAsync(string accountId)
        {
            ExecutionGuard.AssertExecutionProhibited();
            return Task.FromResult(0);
        }

        public Task UndeployAccountAsync(string accountId)
        {
            ExecutionGuard.AssertExecutionProhibited();
            return Task.FromResult(0);
        }

        public Task<MetaApiAccountInformation> GetAccountInformationAsync(string accountId, string region = null)
        {
            ExecutionGuard.AssertExecutionProhibited();
            return Task.FromResult(new MetaApiAccountInformation
            {
                Broker = "FundedTraderMarkets",
                Currency = "USD",
                Server = "FundedTraderMarkets-Server",
                Balance = 10000m,
                Equity = 10250m,
                Margin = 200m,
                FreeMargin = 10050m,
                Leverage = 100,
                MarginLevel = 5125m,
                TradeAllowed = false,
                InvestorMode = true
            });
        }

        public Task<List<MetaApiPositionDto>> GetPositionsAsync(string accountId, string region = null)
        {
            ExecutionGuard.AssertExecutionProhibited();
            return Task.FromResult(new List<MetaApiPositionDto>
            {
                new MetaApiPositionDto
                {
                    Id = "99001",
                    Symbol = "XAUUSD",
                    Type = "POSITION_TYPE_BUY",
                    Volume = 0.5m,
                    OpenPrice = 2730.00m,
                    CurrentPrice = 2735.00m,
                    Profit = 250m,
                    Swap = -2.5m,
                    Time = DateTime.UtcNow.AddHours(-1)
                }
            });
        }

        public Task<List<MetaApiOrderDto>> GetOrdersAsync(string accountId, string region = null)
        {
            ExecutionGuard.AssertExecutionProhibited();
            return Task.FromResult(new List<MetaApiOrderDto>
            {
                new MetaApiOrderDto
                {
                    Id = "88001",
                    Symbol = "EURUSD",
                    Type = "ORDER_TYPE_BUY_LIMIT",
                    State = "ORDER_STATE_PLACED",
                    Volume = 1.0m,
                    CurrentVolume = 1.0m,
                    OpenPrice = 1.08000m,
                    Time = DateTime.UtcNow.AddHours(-2)
                }
            });
        }

        public Task<List<MetaApiDealDto>> GetHistoricalDealsAsync(string accountId, string region, DateTime startTimeUtc, DateTime endTimeUtc, int offset = 0, int limit = 500)
        {
            ExecutionGuard.AssertExecutionProhibited();
            if (ThrowRateLimitOnce && RateLimitCallCount == 0)
            {
                RateLimitCallCount++;
                throw new System.Net.Http.HttpRequestException("MetaApi request failed with status 429: Too many requests");
            }

            if (ThrowTimeout)
            {
                throw new TimeoutException("MetaApi request timed out.");
            }

            // Return simulated deals for pagination test
            if (offset == 0)
            {
                return Task.FromResult(new List<MetaApiDealDto>
                {
                    new MetaApiDealDto
                    {
                        Id = "1001",
                        PositionId = "5001",
                        Symbol = "EURUSD",
                        Type = "DEAL_TYPE_BUY",
                        EntryType = "DEAL_ENTRY_IN",
                        Volume = 1.0m,
                        Price = 1.08500m,
                        Commission = -3.5m,
                        Time = DateTime.UtcNow.AddDays(-2)
                    },
                    new MetaApiDealDto
                    {
                        Id = "1002",
                        PositionId = "5001",
                        Symbol = "EURUSD",
                        Type = "DEAL_TYPE_SELL",
                        EntryType = "DEAL_ENTRY_OUT",
                        Volume = 1.0m,
                        Price = 1.09000m,
                        Profit = 500m,
                        Commission = -3.5m,
                        Swap = -1.2m,
                        Time = DateTime.UtcNow.AddDays(-1)
                    }
                });
            }

            return Task.FromResult(new List<MetaApiDealDto>());
        }

        public Task<List<MetaApiOrderDto>> GetHistoricalOrdersAsync(string accountId, string region, DateTime startTimeUtc, DateTime endTimeUtc, int offset = 0, int limit = 500)
        {
            ExecutionGuard.AssertExecutionProhibited();
            return Task.FromResult(new List<MetaApiOrderDto>
            {
                new MetaApiOrderDto
                {
                    Id = "7001",
                    PositionId = "5001",
                    Symbol = "EURUSD",
                    Type = "ORDER_TYPE_BUY",
                    State = "ORDER_STATE_FILLED",
                    Volume = 1.0m,
                    OpenPrice = 1.08500m,
                    StopLoss = 1.08000m,
                    TakeProfit = 1.09000m,
                    Time = DateTime.UtcNow.AddDays(-2)
                }
            });
        }
    }

    [Collection("SecretConfigurationEnv")]
    public class MetaApiIntegrationTests
    {
        [Fact]
        public void ZeroExecutionInvariant_StrictlyEnforced()
        {
            Assert.True(ExecutionGuard.IsExecutionProhibited);
            Assert.Throws<NotSupportedException>(() =>
            {
                ExecutionGuard.ThrowIfExecutionAttempted("OrderSend");
            });
            Assert.Throws<NotSupportedException>(() =>
            {
                ExecutionGuard.ThrowIfExecutionAttempted("ClosePosition");
            });
        }

        [Fact]
        public void MetaApiConfiguration_MaskSecret_HidesToken()
        {
            string token = "d87a6c9e-4321-abcd-ef01-1234567890ab";
            string masked = MetaApiConfiguration.MaskSecret(token);

            Assert.DoesNotContain(token, masked);
            Assert.StartsWith("d87a...", masked);
            Assert.EndsWith("...90ab", masked);
        }

        [Fact]
        public void CredentialCrypto_AuthenticatedEncryption_RoundTripSucceeds()
        {
            string originalEnv = Environment.GetEnvironmentVariable("METAAPI_CREDENTIAL_KEY");
            try
            {
                Environment.SetEnvironmentVariable("METAAPI_CREDENTIAL_KEY", "MyTradeLab_MetaApi_TestKey_2026_HMACSHA256");
                string investorPass = "InvPass_Secure_987#";
                string encrypted = MetaApiCredentialCrypto.Encrypt(investorPass);

                Assert.False(string.IsNullOrWhiteSpace(encrypted));
                Assert.NotEqual(investorPass, encrypted);

                string decrypted = MetaApiCredentialCrypto.Decrypt(encrypted);
                Assert.Equal(investorPass, decrypted);
            }
            finally
            {
                Environment.SetEnvironmentVariable("METAAPI_CREDENTIAL_KEY", originalEnv);
            }
        }

        [Fact]
        public void CredentialCrypto_TamperedCiphertext_FailsAuthenticationTag()
        {
            string originalEnv = Environment.GetEnvironmentVariable("METAAPI_CREDENTIAL_KEY");
            try
            {
                Environment.SetEnvironmentVariable("METAAPI_CREDENTIAL_KEY", "MyTradeLab_MetaApi_TestKey_2026_HMACSHA256");
                string investorPass = "InvPass_Secure_987#";
                string encrypted = MetaApiCredentialCrypto.Encrypt(investorPass);

                byte[] bytes = Convert.FromBase64String(encrypted);
                // Tamper with one byte in the payload
                bytes[bytes.Length - 1] ^= 0xFF;
                string tampered = Convert.ToBase64String(bytes);

                Assert.Throws<CryptographicException>(() =>
                {
                    MetaApiCredentialCrypto.Decrypt(tampered);
                });
            }
            finally
            {
                Environment.SetEnvironmentVariable("METAAPI_CREDENTIAL_KEY", originalEnv);
            }
        }

        [Fact]
        public void AggregationEngine_ScaleInMultipleEntries_CalculatesWeightedAverageEntry()
        {
            // Position 1001: Buy 1.0 lot @ 2000.00, then Buy 2.0 lots @ 2030.00
            // Total volume: 3.0 lots
            // Notional: (1.0 * 2000) + (2.0 * 2030) = 2000 + 4060 = 6060
            // Weighted avg price: 6060 / 3 = 2020.00
            var deals = new List<Mt5Deal>
            {
                new Mt5Deal
                {
                    DealTicket = 1,
                    PositionTicket = 1001,
                    Symbol = "XAUUSD",
                    DealType = "DEAL_TYPE_BUY",
                    EntryType = "DEAL_ENTRY_IN",
                    Volume = 1.0m,
                    Price = 2000.00m,
                    ExecutionTimeUtc = new DateTime(2026, 1, 10, 10, 0, 0, DateTimeKind.Utc)
                },
                new Mt5Deal
                {
                    DealTicket = 2,
                    PositionTicket = 1001,
                    Symbol = "XAUUSD",
                    DealType = "DEAL_TYPE_BUY",
                    EntryType = "DEAL_ENTRY_IN",
                    Volume = 2.0m,
                    Price = 2030.00m,
                    ExecutionTimeUtc = new DateTime(2026, 1, 10, 11, 0, 0, DateTimeKind.Utc)
                },
                new Mt5Deal
                {
                    DealTicket = 3,
                    PositionTicket = 1001,
                    Symbol = "XAUUSD",
                    DealType = "DEAL_TYPE_SELL",
                    EntryType = "DEAL_ENTRY_OUT",
                    Volume = 3.0m,
                    Price = 2050.00m,
                    Profit = 900.00m,
                    Commission = -15.00m,
                    Swap = -3.00m,
                    ExecutionTimeUtc = new DateTime(2026, 1, 10, 15, 0, 0, DateTimeKind.Utc)
                }
            };

            var orders = new List<Mt5Order>
            {
                new Mt5Order
                {
                    OrderTicket = 501,
                    PositionTicket = 1001,
                    StopLoss = 2010.00m,
                    TakeProfit = 2060.00m
                }
            };

            var results = MetaApiTradeAggregationEngine.AggregateDeals(deals, orders);
            Assert.Single(results);

            var trade = results[0];
            Assert.Equal(1001, trade.PositionTicket);
            Assert.Equal("XAUUSD", trade.Symbol);
            Assert.Equal((byte)1, trade.TradeType); // Buy
            Assert.Equal(3.0m, trade.EntryVolume);
            Assert.Equal(3.0m, trade.ExitVolume);
            Assert.Equal(0m, trade.RemainingVolume);
            Assert.Equal(2020.00m, trade.WeightedAvgOpenPrice);
            Assert.Equal(2050.00m, trade.WeightedAvgClosePrice);
            Assert.Equal(900.00m, trade.GrossProfit);
            Assert.Equal(-15.00m, trade.Commission);
            Assert.Equal(-3.00m, trade.Swap);
            Assert.Equal(882.00m, trade.NetProfit);
            Assert.True(trade.IsClosed);
            Assert.False(trade.IsIncomplete);

            // RMultiple: (Close - Open) / (Open - StopLoss) = (2050 - 2020) / (2020 - 2010) = 30 / 10 = 3.0 R
            Assert.Equal(3.0m, trade.RMultiple);
            Assert.Equal(18000, trade.DurationSeconds); // 5 hours = 18000s
        }

        [Fact]
        public void AggregationEngine_PartialCloseScaleOut_CalculatesAccurately()
        {
            // Position 2002: Sell 2.0 lots @ 1.10000
            // Exit 1: Partial close 1.0 lot @ 1.09500 (Profit +500)
            // Exit 2: Final close 1.0 lot @ 1.09000 (Profit +1000)
            // Weighted avg exit: (1*1.095 + 1*1.090) / 2 = 1.09250
            var deals = new List<Mt5Deal>
            {
                new Mt5Deal
                {
                    DealTicket = 10,
                    PositionTicket = 2002,
                    Symbol = "EURUSD",
                    DealType = "DEAL_TYPE_SELL",
                    EntryType = "DEAL_ENTRY_IN",
                    Volume = 2.0m,
                    Price = 1.10000m,
                    ExecutionTimeUtc = new DateTime(2026, 2, 1, 8, 30, 0, DateTimeKind.Utc)
                },
                new Mt5Deal
                {
                    DealTicket = 11,
                    PositionTicket = 2002,
                    Symbol = "EURUSD",
                    DealType = "DEAL_TYPE_BUY",
                    EntryType = "DEAL_ENTRY_OUT",
                    Volume = 1.0m,
                    Price = 1.09500m,
                    Profit = 500.00m,
                    ExecutionTimeUtc = new DateTime(2026, 2, 1, 10, 0, 0, DateTimeKind.Utc)
                },
                new Mt5Deal
                {
                    DealTicket = 12,
                    PositionTicket = 2002,
                    Symbol = "EURUSD",
                    DealType = "DEAL_TYPE_BUY",
                    EntryType = "DEAL_ENTRY_OUT",
                    Volume = 1.0m,
                    Price = 1.09000m,
                    Profit = 1000.00m,
                    ExecutionTimeUtc = new DateTime(2026, 2, 1, 12, 0, 0, DateTimeKind.Utc)
                }
            };

            var results = MetaApiTradeAggregationEngine.AggregateDeals(deals);
            Assert.Single(results);

            var trade = results[0];
            Assert.Equal((byte)2, trade.TradeType); // Sell
            Assert.Equal(2.0m, trade.EntryVolume);
            Assert.Equal(2.0m, trade.ExitVolume);
            Assert.Equal(1.10000m, trade.WeightedAvgOpenPrice);
            Assert.Equal(1.09250m, trade.WeightedAvgClosePrice);
            Assert.Equal(1500.00m, trade.GrossProfit);
            Assert.Equal(1500.00m, trade.NetProfit);
            Assert.True(trade.IsClosed);
            Assert.Equal(3, trade.DealDetails.Count); // Preserves all individual deals
        }

        [Fact]
        public void AggregationEngine_OrphanExit_MarkedIncompleteWithoutFabrication()
        {
            // Deals with exit only (no entry deal found in history window)
            var deals = new List<Mt5Deal>
            {
                new Mt5Deal
                {
                    DealTicket = 99,
                    PositionTicket = 3003,
                    Symbol = "GBPUSD",
                    DealType = "DEAL_TYPE_BUY",
                    EntryType = "DEAL_ENTRY_OUT",
                    Volume = 1.0m,
                    Price = 1.25000m,
                    Profit = 150.00m,
                    ExecutionTimeUtc = DateTime.UtcNow
                }
            };

            var results = MetaApiTradeAggregationEngine.AggregateDeals(deals);
            Assert.Single(results);

            var trade = results[0];
            Assert.True(trade.IsIncomplete); // Flagged incomplete
            Assert.Equal(150.00m, trade.NetProfit);
        }

        [Fact]
        public void AggregationEngine_SeparatesNonTradingDeals()
        {
            // Balance deposit deal should NOT be aggregated into trade journal
            var deals = new List<Mt5Deal>
            {
                new Mt5Deal
                {
                    DealTicket = 1,
                    PositionTicket = 0,
                    Symbol = "",
                    DealType = "DEAL_TYPE_BALANCE",
                    EntryType = "DEAL_ENTRY_IN",
                    Volume = 0m,
                    Price = 0m,
                    Profit = 5000.00m,
                    Comment = "Deposit",
                    ExecutionTimeUtc = DateTime.UtcNow
                }
            };

            var results = MetaApiTradeAggregationEngine.AggregateDeals(deals);
            Assert.Empty(results); // Balance deal correctly ignored by trade journal aggregator
        }

        [Fact]
        public void AnalyticsEngine_CalculatesMetricsAndExcludesIncompletes()
        {
            var trades = new List<Trade>
            {
                // Trade 1: Win $300
                new Trade
                {
                    TradeId = 1,
                    PositionTicket = 101,
                    Symbol = "XAUUSD",
                    TradeType = 1,
                    Volume = 1.0m,
                    OpenPrice = 2700m,
                    ClosePrice = 2730m,
                    GrossProfit = 300m,
                    Commission = -10m,
                    Swap = 0m,
                    NetProfit = 290m,
                    OpenTime = DateTime.UtcNow.AddDays(-3),
                    CloseTime = DateTime.UtcNow.AddDays(-3).AddHours(2),
                    TradeDurationSeconds = 7200,
                    IsAggregated = true,
                    IsIncomplete = false
                },
                // Trade 2: Loss $100
                new Trade
                {
                    TradeId = 2,
                    PositionTicket = 102,
                    Symbol = "EURUSD",
                    TradeType = 2,
                    Volume = 1.0m,
                    OpenPrice = 1.0850m,
                    ClosePrice = 1.0950m,
                    GrossProfit = -100m,
                    Commission = -10m,
                    Swap = 0m,
                    NetProfit = -110m,
                    OpenTime = DateTime.UtcNow.AddDays(-2),
                    CloseTime = DateTime.UtcNow.AddDays(-2).AddHours(1),
                    TradeDurationSeconds = 3600,
                    IsAggregated = true,
                    IsIncomplete = false
                },
                // Trade 3: Incomplete orphan deal (must be excluded from win rate / closed metrics)
                new Trade
                {
                    TradeId = 3,
                    PositionTicket = 103,
                    Symbol = "BTCUSD",
                    TradeType = 1,
                    Volume = 0.5m,
                    NetProfit = 50m,
                    ClosePrice = 68000m,
                    CloseTime = DateTime.UtcNow.AddDays(-1),
                    IsIncomplete = true
                }
            };

            var report = MetaApiAnalyticsEngine.GenerateReport(trades, null, 10000m, 10180m, 10180m);

            Assert.Equal(3, report.TotalTrades);
            Assert.Equal(1, report.IncompleteTrades);
            Assert.Equal(2, report.ClosedTrades); // Only 2 valid closed trades
            Assert.Equal(1, report.WinningTrades);
            Assert.Equal(1, report.LosingTrades);
            Assert.Equal(50.00m, report.WinRate);
            Assert.Equal(180.00m, report.NetRealizedProfit); // 290 - 110 = 180
            Assert.Equal(3.00m, report.ProfitFactor); // 300 / 100 = 3.00
            Assert.Equal(290.00m, report.AvgWinningTrade);
            Assert.Equal(-110.00m, report.AvgLosingTrade);
            Assert.Equal(90.00m, report.Expectancy); // (0.50 * 290) - (0.50 * 110) = 145 - 55 = 90
            Assert.Equal(5400, report.AvgTradeDurationSeconds); // (7200 + 3600) / 2 = 5400
        }

        [Fact]
        public void AnalyticsEngine_DrawdownComputedAccuratelyFromSnapshots()
        {
            var snapshots = new List<AccountSnapshot>
            {
                new AccountSnapshot { SnapshotTimeUtc = new DateTime(2026, 1, 1), Balance = 10000m, Equity = 10000m },
                new AccountSnapshot { SnapshotTimeUtc = new DateTime(2026, 1, 2), Balance = 12000m, Equity = 12000m }, // Peak: 12000
                new AccountSnapshot { SnapshotTimeUtc = new DateTime(2026, 1, 3), Balance = 10500m, Equity = 10500m }, // Trough: 10500 (DD: $1500, 12.5%)
                new AccountSnapshot { SnapshotTimeUtc = new DateTime(2026, 1, 4), Balance = 11800m, Equity = 11800m }
            };

            var report = MetaApiAnalyticsEngine.GenerateReport(null, snapshots, 10000m, 11800m, 11800m);

            Assert.Equal(1500.00m, report.MaxDrawdownAmount);
            Assert.Equal(12.50m, report.MaxDrawdownPercent);
        }

        [Fact]
        public async Task MockMetaApiService_ProvidesExpectedDataAndHandlesPagination()
        {
            var mockService = new MockMetaApiService();
            var acc = await mockService.CreateAccountAsync(new MetaApiCreateAccountRequest
            {
                Login = "264597",
                Name = "FTM #264597",
                Server = "FundedTraderMarkets-Server"
            });

            Assert.Equal("meta-acc-264597", acc.Id);
            Assert.Equal("DEPLOYING", acc.State);

            var info = await mockService.GetAccountInformationAsync(acc.Id);
            Assert.Equal(10000m, info.Balance);
            Assert.Equal(10250m, info.Equity);
            Assert.True(info.InvestorMode);

            var page1 = await mockService.GetHistoricalDealsAsync(acc.Id, "new-york", DateTime.UtcNow.AddDays(-7), DateTime.UtcNow, 0, 500);
            Assert.Equal(2, page1.Count);

            var page2 = await mockService.GetHistoricalDealsAsync(acc.Id, "new-york", DateTime.UtcNow.AddDays(-7), DateTime.UtcNow, 2, 500);
            Assert.Empty(page2);
        }
    }
}
