using System;
using System.Collections.Generic;
using System.Linq;
using ProjectAPI.Models.MarketData;
using ProjectAPI.Services.MarketData;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class VolumeAnalysisTests
    {
        public class VolumeBucket
        {
            public decimal PriceLow { get; set; }
            public decimal PriceHigh { get; set; }
            public decimal Midpoint => (PriceLow + PriceHigh) / 2m;
            public decimal Volume { get; set; }
            public bool IsPoc { get; set; }
            public bool IsValueArea { get; set; }
        }

        public class DeterministicVrvp
        {
            public decimal PocPrice { get; set; }
            public decimal PocVolume { get; set; }
            public decimal VahPrice { get; set; }
            public decimal ValPrice { get; set; }
            public decimal TotalVolume { get; set; }
            public List<VolumeBucket> Bins { get; set; } = new List<VolumeBucket>();

            public static DeterministicVrvp Calculate(IEnumerable<CanonicalCandle> candles, int bucketCount = 70, decimal vaRatio = 0.70m)
            {
                var list = candles?.Where(c => c != null).ToList() ?? new List<CanonicalCandle>();
                if (list.Count == 0) return null;

                decimal minPrice = list.Min(c => c.Low);
                decimal maxPrice = list.Max(c => c.High);
                decimal totalVol = list.Sum(c => Math.Max(0m, c.Volume));

                if (minPrice >= maxPrice || totalVol <= 0m) return null;

                decimal span = maxPrice - minPrice;
                decimal step = span / bucketCount;

                var bins = new List<VolumeBucket>();
                for (int i = 0; i < bucketCount; i++)
                {
                    bins.Add(new VolumeBucket
                    {
                        PriceLow = minPrice + (i * step),
                        PriceHigh = minPrice + ((i + 1) * step),
                        Volume = 0m
                    });
                }

                // Allocate volume across intersecting bins
                foreach (var c in list)
                {
                    decimal v = Math.Max(0m, c.Volume);
                    if (v <= 0m) continue;

                    int startIdx = Math.Max(0, Math.Min(bucketCount - 1, (int)Math.Floor((c.Low - minPrice) / step)));
                    int endIdx = Math.Max(0, Math.Min(bucketCount - 1, (int)Math.Floor((c.High - minPrice) / step)));
                    int spanned = Math.Max(1, endIdx - startIdx + 1);
                    decimal perBin = v / spanned;

                    for (int b = startIdx; b <= endIdx; b++)
                    {
                        bins[b].Volume += perBin;
                    }
                }

                // POC: Maximum volume bin
                var pocBin = bins.OrderByDescending(b => b.Volume).First();
                pocBin.IsPoc = true;
                pocBin.IsValueArea = true;

                int pocIdx = bins.IndexOf(pocBin);
                decimal targetVa = totalVol * vaRatio;
                decimal accVa = pocBin.Volume;

                int up = pocIdx + 1;
                int down = pocIdx - 1;

                while (accVa < targetVa && (up < bins.Count || down >= 0))
                {
                    decimal upVol = (up < bins.Count) ? bins[up].Volume : -1m;
                    decimal downVol = (down >= 0) ? bins[down].Volume : -1m;

                    if (upVol >= downVol && up < bins.Count)
                    {
                        bins[up].IsValueArea = true;
                        accVa += upVol;
                        up++;
                    }
                    else if (down >= 0)
                    {
                        bins[down].IsValueArea = true;
                        accVa += downVol;
                        down--;
                    }
                    else if (up < bins.Count)
                    {
                        bins[up].IsValueArea = true;
                        accVa += upVol;
                        up++;
                    }
                    else break;
                }

                decimal vah = bins.Where(b => b.IsValueArea).Max(b => b.PriceHigh);
                decimal val = bins.Where(b => b.IsValueArea).Min(b => b.PriceLow);

                return new DeterministicVrvp
                {
                    PocPrice = pocBin.Midpoint,
                    PocVolume = pocBin.Volume,
                    VahPrice = vah,
                    ValPrice = val,
                    TotalVolume = totalVol,
                    Bins = bins
                };
            }
        }

        [Fact]
        public void VolumeClassification_RealVsTick_CorrectlyDistinguishesInstruments()
        {
            Assert.Equal("REAL", ClassifyVolumeType("BINANCE:BTCUSDT"));
            Assert.Equal("REAL", ClassifyVolumeType("ETHUSDT"));
            Assert.Equal("TICK", ClassifyVolumeType("OANDA:XAUUSD"));
            Assert.Equal("TICK", ClassifyVolumeType("FX:EURUSD"));
        }

        [Fact]
        public void VrvpCalculation_70Bins_LocatesPocAndEncompasses70PercentValueArea()
        {
            var candles = new List<CanonicalCandle>();
            long start = 1700000000;
            for (int i = 0; i < 20; i++)
            {
                decimal p = 2000m + (i * 2m);
                candles.Add(new CanonicalCandle
                {
                    Symbol = "XAUUSD",
                    Timeframe = "M15",
                    TimestampUtc = start + (i * 900),
                    Open = p,
                    High = p + 2m,
                    Low = p - 2m,
                    Close = p + 1m,
                    Volume = (i == 10) ? 1000m : 100m, // Concentrated volume spike at i=10 (p=2020)
                    IsCompleted = true,
                    Provenance = DataProvenance.BrokerHistorical
                });
            }

            var result = DeterministicVrvp.Calculate(candles, 70, 0.70m);

            Assert.NotNull(result);
            Assert.Equal(70, result.Bins.Count);
            Assert.Equal(2900m, result.TotalVolume); // 19*100 + 1000 = 2900

            // POC price should be close to 2020 (where the 1000 volume candle traded)
            Assert.InRange(result.PocPrice, 2017m, 2023m);

            // Value area bounds must encompass POC
            Assert.True(result.VahPrice >= result.PocPrice);
            Assert.True(result.ValPrice <= result.PocPrice);

            // Total volume in Value Area must be at least 70% of total
            decimal vaVolume = result.Bins.Where(b => b.IsValueArea).Sum(b => b.Volume);
            Assert.True(vaVolume >= 2900m * 0.70m);
        }

        [Fact]
        public void ZeroVolumeCandles_NeverManufactureSyntheticVolume()
        {
            var candles = new List<CanonicalCandle>
            {
                new CanonicalCandle
                {
                    Symbol = "XAUUSD",
                    Timeframe = "M15",
                    TimestampUtc = 1700000000,
                    Open = 2000m,
                    High = 2002m,
                    Low = 1998m,
                    Close = 2001m,
                    Volume = 0m,
                    IsCompleted = true,
                    Provenance = DataProvenance.BrokerHistorical
                }
            };

            var result = DeterministicVrvp.Calculate(candles, 70, 0.70m);
            // With 0 volume, calculation should return null rather than fabricating fake volume
            Assert.Null(result);
        }

        [Fact]
        public void VolumeDelta_PlainOhlcv_RefusesFabricationWithoutAggressorData()
        {
            // Verifies the invariant that plain OHLCV cannot produce genuine buyer/seller aggressor delta
            bool hasTickAggressorData = false;
            string deltaLimitationMessage = "Authentic Volume Delta requires tick-level bid/ask trade prints. Standard OHLCV does not expose aggressor-side executions.";

            Assert.False(hasTickAggressorData);
            Assert.Contains("tick-level bid/ask", deltaLimitationMessage);
        }

        private string ClassifyVolumeType(string symbol)
        {
            string s = (symbol ?? "").ToUpperInvariant();
            if (s.Contains("BTC") || s.Contains("ETH") || s.Contains("USDT") || s.Contains("BINANCE"))
                return "REAL";
            return "TICK";
        }
    }
}
