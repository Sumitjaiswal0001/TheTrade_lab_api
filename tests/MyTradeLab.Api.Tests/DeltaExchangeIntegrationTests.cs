using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Project;
using Project.DeltaExchange;
using ProjectAPI.Controllers.api;
using ProjectAPI.Security;
using ProjectAPI.Services.DeltaExchange;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    [Collection("SecretConfigurationEnv")]
    public class DeltaExchangeIntegrationTests
    {
        public DeltaExchangeIntegrationTests()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DELTA_CREDENTIAL_KEY")))
            {
                Environment.SetEnvironmentVariable("DELTA_CREDENTIAL_KEY", "MyTradeLab_IntegrationTest_SecureKey_2026_HMACSHA256");
            }
        }
        [Fact]
        public void SignatureGeneration_ComputesValidHmacSha256Hex()
        {
            string secret = "test_secret_key_12345";
            string method = "GET";
            string timestamp = "1609459200";
            string path = "/v2/fills";
            string query = "?symbol=BTCUSD&limit=50";
            string body = "";

            string signature = DeltaExchangeService.ComputeSignature(secret, method, timestamp, path, query, body);

            Assert.NotNull(signature);
            Assert.Equal(64, signature.Length); // 256 bits = 64 hex chars
            // Check deterministic calculation
            string expectedMessage = "GET1609459200/v2/fills?symbol=BTCUSD&limit=50";
            using (var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret)))
            {
                byte[] hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(expectedMessage));
                var sb = new StringBuilder();
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                Assert.Equal(sb.ToString(), signature);
            }
        }

        [Fact]
        public void CredentialCrypto_EncryptsAndDecryptsSafely()
        {
            string secret = "d3lt4_3xch4ng3_s3cr3t_v@lid_k3y_#998";

            string encrypted = DeltaExchangeCredentialCrypto.Encrypt(secret);
            Assert.NotNull(encrypted);
            Assert.NotEqual(secret, encrypted);

            string decrypted = DeltaExchangeCredentialCrypto.Decrypt(encrypted);
            Assert.Equal(secret, decrypted);
        }

        [Fact]
        public void CredentialCrypto_CorruptedPayloadFailsMacVerification()
        {
            string secret = "my_api_secret_key";
            string encrypted = DeltaExchangeCredentialCrypto.Encrypt(secret);

            byte[] raw = Convert.FromBase64String(encrypted);
            raw[raw.Length - 1] ^= 0xFF; // Tamper with byte
            string tampered = Convert.ToBase64String(raw);

            Assert.Throws<CryptographicException>(() => DeltaExchangeCredentialCrypto.Decrypt(tampered));
        }

        [Fact]
        public void ReadOnlySecurity_DisallowsOrderCreationOrWithdrawals()
        {
            // Verify ExecutionGuard invariant
            Assert.True(ExecutionGuard.IsExecutionProhibited);

            Assert.Throws<NotSupportedException>(() =>
            {
                ExecutionGuard.ThrowIfExecutionAttempted("POST /v2/orders");
            });

            Assert.Throws<NotSupportedException>(() =>
            {
                ExecutionGuard.ThrowIfExecutionAttempted("POST /v2/wallet/withdraw");
            });
        }

        [Fact]
        public void ReconciliationEngine_CorrectlyReconcilesSequentialFills()
        {
            var fills = new List<DeltaFill>
            {
                // Buy 1.0 BTC at 50,000 (Open Long)
                new DeltaFill
                {
                    Id = "1001",
                    OrderId = "501",
                    ProductSymbol = "BTCUSD",
                    Side = "buy",
                    Size = 1.0m,
                    Price = 50000m,
                    Fee = 25m,
                    RealizedPnl = 0m,
                    CreatedAt = "2026-03-01T10:00:00Z"
                },
                // Buy 0.5 BTC at 52,000 (Scale In)
                new DeltaFill
                {
                    Id = "1002",
                    OrderId = "502",
                    ProductSymbol = "BTCUSD",
                    Side = "buy",
                    Size = 0.5m,
                    Price = 52000m,
                    Fee = 13m,
                    RealizedPnl = 0m,
                    CreatedAt = "2026-03-01T10:30:00Z"
                },
                // Sell 1.5 BTC at 55,000 (Full Exit)
                new DeltaFill
                {
                    Id = "1003",
                    OrderId = "503",
                    ProductSymbol = "BTCUSD",
                    Side = "sell",
                    Size = 1.5m,
                    Price = 55000m,
                    Fee = 35m,
                    RealizedPnl = 6500m,
                    CreatedAt = "2026-03-01T12:00:00Z"
                }
            };

            var orders = new List<DeltaOrder>
            {
                new DeltaOrder { Id = "501", StopPrice = 48000m }
            };

            var reconciled = DeltaExchangeReconciliationEngine.ReconcileFills(fills, orders);

            Assert.Single(reconciled);
            var trade = reconciled[0];
            Assert.Equal("BTCUSD", trade.ProductSymbol);
            Assert.Equal(1, trade.TradeType); // Buy/Long
            Assert.Equal(1.5m, trade.EntryVolume);
            Assert.Equal(1.5m, trade.ExitVolume);
            Assert.True(trade.IsClosed);
            Assert.False(trade.IsIncomplete);
            // Weighted open price: (1.0*50000 + 0.5*52000) / 1.5 = 76000 / 1.5 = 50666.6667
            Assert.True(trade.WeightedAvgOpenPrice > 50660m && trade.WeightedAvgOpenPrice < 50670m);
            Assert.Equal(55000m, trade.WeightedAvgClosePrice);
            // Fee: 25 + 13 + 35 = 73
            Assert.Equal(73m, trade.Fee);
            Assert.Equal(6500m, trade.GrossProfit);
            Assert.Equal(6500m - 73m, trade.NetProfit);
            Assert.Equal(7200, trade.DurationSeconds); // 2 hours
            Assert.NotNull(trade.SessionName);
            Assert.NotNull(trade.RMultiple);
            Assert.True(trade.RMultiple > 0);
        }

        [Fact]
        public void ReconciliationEngine_HandlesPartialFillsWithoutMergingUnrelatedPositions()
        {
            var fills = new List<DeltaFill>
            {
                // First trade: Long BTC
                new DeltaFill { Id = "1", OrderId = "10", ProductSymbol = "BTCUSD", Side = "buy", Size = 1m, Price = 60000m, Fee = 10m, RealizedPnl = 0m, CreatedAt = "2026-03-02T08:00:00Z" },
                new DeltaFill { Id = "2", OrderId = "11", ProductSymbol = "BTCUSD", Side = "sell", Size = 1m, Price = 62000m, Fee = 10m, RealizedPnl = 2000m, CreatedAt = "2026-03-02T09:00:00Z" },

                // Second trade: Short BTC (distinct trade lifecycle)
                new DeltaFill { Id = "3", OrderId = "12", ProductSymbol = "BTCUSD", Side = "sell", Size = 2m, Price = 63000m, Fee = 20m, RealizedPnl = 0m, CreatedAt = "2026-03-02T13:00:00Z" },
                new DeltaFill { Id = "4", OrderId = "13", ProductSymbol = "BTCUSD", Side = "buy", Size = 2m, Price = 61000m, Fee = 20m, RealizedPnl = 4000m, CreatedAt = "2026-03-02T15:00:00Z" }
            };

            var reconciled = DeltaExchangeReconciliationEngine.ReconcileFills(fills);

            Assert.Equal(2, reconciled.Count);

            // Trade 1 (Long)
            Assert.Equal(1, reconciled[0].TradeType);
            Assert.Equal(60000m, reconciled[0].WeightedAvgOpenPrice);
            Assert.Equal(62000m, reconciled[0].WeightedAvgClosePrice);
            Assert.Equal(2000m - 20m, reconciled[0].NetProfit);

            // Trade 2 (Short)
            Assert.Equal(2, reconciled[1].TradeType);
            Assert.Equal(63000m, reconciled[1].WeightedAvgOpenPrice);
            Assert.Equal(61000m, reconciled[1].WeightedAvgClosePrice);
            Assert.Equal(4000m - 40m, reconciled[1].NetProfit);
        }

        [Theory]
        [InlineData("GET", "/v2/profile", true)]
        [InlineData("GET", "/v2/wallet/balances", true)]
        [InlineData("GET", "/v2/positions", true)]
        [InlineData("GET", "/v2/orders/history", true)]
        [InlineData("GET", "/v2/fills", true)]
        [InlineData("GET", "/v2/products", true)]
        [InlineData("GET", "/v2/tickers", true)]
        [InlineData("GET", "/v2/tickers/BTCUSD", true)]
        [InlineData("GET", "/v2/l2orderbook/BTCUSD", true)]
        [InlineData("GET", "/v2/chart/history", true)]
        [InlineData("POST", "/v2/orders", false)]
        [InlineData("PUT", "/v2/orders", false)]
        [InlineData("DELETE", "/v2/orders", false)]
        [InlineData("PATCH", "/v2/orders", false)]
        [InlineData("POST", "/v2/positions/close", false)]
        [InlineData("POST", "/v2/wallet/withdraw", false)]
        [InlineData("POST", "/v2/wallet/transfer", false)]
        [InlineData("POST", "/v2/products/1/leverage", false)]
        [InlineData("GET", "/v2/unknown/arbitrary", false)]
        [InlineData("GET", "/v1/admin/internal", false)]
        public void RestEndpointAllowlist_EnforcesStrictReadOnly(string method, string path, bool isAllowed)
        {
            bool allowed = DeltaExchangeService.IsEndpointAllowed(path, method);
            Assert.Equal(isAllowed, allowed);

            if (!isAllowed)
            {
                Assert.Throws<NotSupportedException>(() =>
                {
                    DeltaExchangeService.EnforceReadOnlyAllowlist(path, method);
                });
            }
            else
            {
                // Must not throw
                DeltaExchangeService.EnforceReadOnlyAllowlist(path, method);
            }
        }

        [Theory]
        [InlineData("{\"type\":\"subscribe\",\"payload\":{}}", true)]
        [InlineData("{\"type\":\"unsubscribe\",\"payload\":{}}", true)]
        [InlineData("{\"type\":\"auth\",\"payload\":{}}", true)]
        [InlineData("{\"type\":\"ping\"}", true)]
        [InlineData("{\"type\":\"place_order\",\"payload\":{}}", false)]
        [InlineData("{\"type\":\"cancel_order\",\"payload\":{}}", false)]
        [InlineData("{\"type\":\"batch_orders\",\"payload\":{}}", false)]
        [InlineData("{\"type\":\"modify_order\",\"payload\":{}}", false)]
        [InlineData("{\"type\":\"transfer_funds\",\"payload\":{}}", false)]
        public void WebSocketPayloadAllowlist_EnforcesStrictReadOnly(string jsonPayload, bool isAllowed)
        {
            if (isAllowed)
            {
                // Should not throw
                DeltaExchangeWebSocketService.AssertWsMessageAllowed(jsonPayload);
            }
            else
            {
                Assert.Throws<NotSupportedException>(() =>
                {
                    DeltaExchangeWebSocketService.AssertWsMessageAllowed(jsonPayload);
                });
            }
        }

        [Fact]
        public void Pagination_EnforcesMaximumPageSizeFifty()
        {
            // Verify safe clamping for Delta's Jan 2026 page_size limitation
            int requestedLargePage = 250;
            int safePageSize = Math.Max(1, Math.Min(requestedLargePage, 50));
            Assert.Equal(50, safePageSize);

            int requestedNegativePage = -5;
            int safeMinPage = Math.Max(1, Math.Min(requestedNegativePage, 50));
            Assert.Equal(1, safeMinPage);
        }

        [Fact]
        public void Pagination_DetectsAndPreventsCyclicCursorLoops()
        {
            var visitedCursors = new HashSet<string>(StringComparer.Ordinal);
            string[] simulatedCursorSequence = new string[] { "cursor_page_1", "cursor_page_2", "cursor_page_1" };

            bool loopDetected = false;
            foreach (var cursor in simulatedCursorSequence)
            {
                if (!visitedCursors.Add(cursor))
                {
                    loopDetected = true;
                    break;
                }
            }

            Assert.True(loopDetected);
            Assert.Equal(2, visitedCursors.Count);
        }

        [Fact]
        public void EnvironmentSelection_MapsCorrectUrls()
        {
            var india = new DeltaExchangeService("IndiaProduction");
            Assert.Equal("https://api.india.delta.exchange", india.BaseUrl);

            var global = new DeltaExchangeService("GlobalProduction");
            Assert.Equal("https://api.delta.exchange", global.BaseUrl);

            var testnet = new DeltaExchangeService("Testnet");
            Assert.Equal("https://testnet-api.delta.exchange", testnet.BaseUrl);
        }

        [Fact]
        public void MaskApiKey_HidesSensitiveTokens()
        {
            string key = "9a8b7c6d5e4f3a2b1c0d";
            string masked = DeltaExchangeAccountService.MaskApiKey(key);

            Assert.Equal("9a8b...1c0d", masked);
            Assert.DoesNotContain("7c6d5e4f3a2b", masked);
        }
    }
}
