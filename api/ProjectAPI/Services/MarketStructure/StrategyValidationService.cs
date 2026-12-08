using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Project;
using ProjectAPI.Models.MarketData;
using ProjectAPI.Models.MarketStructure;
using ProjectAPI.Models.Strategy;

namespace ProjectAPI.Services.MarketStructure
{
    public enum StrategyDecision
    {
        WAIT = 0,
        BUY = 1,
        SELL = 2
    }

    public enum StrategySetupStage
    {
        Detected = 1,
        Validated = 2,
        Confirmed = 3,
        Invalidated = 4
    }

    public class StrategyValidationVerdict
    {
        [JsonProperty("symbol")]
        public string Symbol { get; set; }

        [JsonProperty("timeframe")]
        public string Timeframe { get; set; }

        [JsonProperty("strategyId")]
        public int StrategyId { get; set; }

        [JsonProperty("strategyName")]
        public string StrategyName { get; set; }

        [JsonProperty("decision")]
        public string Decision { get; set; } = "WAIT"; // BUY, SELL, WAIT

        [JsonProperty("setupStage")]
        public string SetupStage { get; set; } = "Detected"; // Detected, Validated, Confirmed, Invalidated

        [JsonProperty("currentPrice")]
        public decimal CurrentPrice { get; set; }

        [JsonProperty("entryPrice")]
        public decimal? EntryPrice { get; set; }

        [JsonProperty("stopLoss")]
        public decimal? StopLoss { get; set; }

        [JsonProperty("takeProfit")]
        public decimal? TakeProfit { get; set; }

        [JsonProperty("riskRewardRatio")]
        public decimal? RiskRewardRatio { get; set; }

        [JsonProperty("recommendedLotSize")]
        public decimal RecommendedLotSize { get; set; }

        [JsonProperty("marketRegime")]
        public string MarketRegime { get; set; } = "RANGING"; // TRENDING_BULL, TRENDING_BEAR, RANGING, EXPANSION

        [JsonProperty("currentZone")]
        public string CurrentZone { get; set; } = "EQUILIBRIUM"; // DISCOUNT, PREMIUM, EQUILIBRIUM

        [JsonProperty("confluenceScore")]
        public int ConfluenceScore { get; set; } // 0 to 100%

        [JsonProperty("satisfiedRules")]
        public List<string> SatisfiedRules { get; set; } = new List<string>();

        [JsonProperty("missingRules")]
        public List<string> MissingRules { get; set; } = new List<string>();

        [JsonProperty("waitReason")]
        public string WaitReason { get; set; }

        [JsonProperty("supportingEvidence")]
        public List<SmcEventEvidence> SupportingEvidence { get; set; } = new List<SmcEventEvidence>();

        [JsonProperty("evaluatedAtUtc")]
        public DateTime EvaluatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public interface IStrategyValidationService
    {
        StrategyValidationVerdict ValidateStrategy(
            IEnumerable<CanonicalCandle> candles,
            LiquidityStrategyDto strategy,
            MarketStructureAnalysisResult smcAnalysis = null,
            decimal accountEquity = 10000m,
            decimal? liveBid = null,
            decimal? liveAsk = null);
    }

    public class StrategyValidationService : IStrategyValidationService
    {
        private static readonly Lazy<StrategyValidationService> _instance =
            new Lazy<StrategyValidationService>(() => new StrategyValidationService());

        public static StrategyValidationService Instance => _instance.Value;

        private readonly IMarketStructureEngine _engine;

        public StrategyValidationService(IMarketStructureEngine engine = null)
        {
            _engine = engine ?? MarketStructureEngine.Instance;
        }

        public StrategyValidationVerdict ValidateStrategy(
            IEnumerable<CanonicalCandle> candles,
            LiquidityStrategyDto strategy,
            MarketStructureAnalysisResult smcAnalysis = null,
            decimal accountEquity = 10000m,
            decimal? liveBid = null,
            decimal? liveAsk = null)
        {
            strategy = strategy ?? new LiquidityStrategyDto();
            var candleList = (candles ?? Enumerable.Empty<CanonicalCandle>()).OrderBy(c => c.TimestampUtc).ToList();

            var verdict = new StrategyValidationVerdict
            {
                Symbol = strategy.Instrument ?? "XAUUSD",
                Timeframe = strategy.Timeframe ?? "M15",
                StrategyId = strategy.StrategyId,
                StrategyName = strategy.Name ?? "Liquidity Strategy",
                Decision = "WAIT",
                SetupStage = "Detected"
            };

            if (candleList.Count < 20)
            {
                verdict.WaitReason = "Insufficient historical candle bars (minimum 20 bars required for structural analysis).";
                verdict.MissingRules.Add("Minimum Candle History (20 bars)");
                return verdict;
            }

            var lastCandle = candleList[candleList.Count - 1];
            decimal currentPrice = liveBid ?? lastCandle.Close;
            verdict.CurrentPrice = currentPrice;

            // 1. Session Filter Check
            if (strategy.Sessions != null)
            {
                var candleUtc = DateTimeOffset.FromUnixTimeSeconds(lastCandle.TimestampUtc).UtcDateTime;
                int hour = candleUtc.Hour;

                bool inAsian = hour >= 0 && hour < 8;
                bool inLondon = hour >= 7 && hour < 16;
                bool inNewYork = hour >= 13 && hour < 22;

                bool sessionAllowed = false;
                if (strategy.Sessions.Asian && inAsian) sessionAllowed = true;
                if (strategy.Sessions.London && inLondon) sessionAllowed = true;
                if (strategy.Sessions.NewYork && inNewYork) sessionAllowed = true;

                // If at least one session is checked and current candle is outside allowed sessions
                if ((strategy.Sessions.Asian || strategy.Sessions.London || strategy.Sessions.NewYork) && !sessionAllowed)
                {
                    verdict.Decision = "WAIT";
                    verdict.SetupStage = "Invalidated";
                    verdict.WaitReason = $"Current market time ({hour:D2}:00 UTC) is outside active configured trading sessions.";
                    verdict.MissingRules.Add("Active Trading Session");
                    return verdict;
                }
                verdict.SatisfiedRules.Add("Trading Session Validated");
            }

            // 2. Spread & Volatility ATR Check
            decimal currentAtr = CalculateAtr(candleList, 14);
            if (strategy.MinVolatilityAtr.HasValue && strategy.MinVolatilityAtr.Value > 0)
            {
                if (currentAtr < strategy.MinVolatilityAtr.Value)
                {
                    verdict.Decision = "WAIT";
                    verdict.SetupStage = "Invalidated";
                    verdict.WaitReason = $"Market volatility (ATR {currentAtr:F2}) is below required minimum of {strategy.MinVolatilityAtr.Value:F2}.";
                    verdict.MissingRules.Add($"Minimum Volatility (ATR >= {strategy.MinVolatilityAtr.Value:F2})");
                    return verdict;
                }
                verdict.SatisfiedRules.Add($"Volatility Verified (ATR: {currentAtr:F2})");
            }

            if (liveBid.HasValue && liveAsk.HasValue && strategy.MaxSpread.HasValue && strategy.MaxSpread.Value > 0)
            {
                decimal currentSpread = liveAsk.Value - liveBid.Value;
                if (currentSpread > strategy.MaxSpread.Value)
                {
                    verdict.Decision = "WAIT";
                    verdict.SetupStage = "Invalidated";
                    verdict.WaitReason = $"Current spread ({currentSpread:F2}) exceeds maximum allowable threshold ({strategy.MaxSpread.Value:F2}).";
                    verdict.MissingRules.Add("Maximum Spread Filter");
                    return verdict;
                }
                verdict.SatisfiedRules.Add($"Spread Acceptable ({currentSpread:F2})");
            }

            // 3. SMC Structural Analysis
            if (smcAnalysis == null)
            {
                var config = new MarketStructureConfig();
                if (strategy.OrderBlocks?.MinDisplacementAtr > 0)
                    config.DisplacementAtrMultiplier = strategy.OrderBlocks.MinDisplacementAtr;
                if (strategy.OrderBlocks?.FreshnessBars > 0)
                    config.OrderBlockLookbackBars = strategy.OrderBlocks.FreshnessBars;
                if (strategy.FairValueGaps?.MinGapPips > 0)
                    config.MinFvgSizePips = strategy.FairValueGaps.MinGapPips;

                smcAnalysis = _engine.Analyze(candleList, strategy.Instrument, strategy.Timeframe, config);
            }

            // 4. Market Structure & Premium/Discount Analysis
            string currentZone = "EQUILIBRIUM";
            if (smcAnalysis.DealingRange != null)
            {
                currentZone = smcAnalysis.DealingRange.CurrentZone.ToUpperInvariant();
            }
            verdict.CurrentZone = currentZone;

            // Classify Market Regime
            if (smcAnalysis.CurrentBias == StructureDirection.Bullish)
                verdict.MarketRegime = "TRENDING_BULL";
            else if (smcAnalysis.CurrentBias == StructureDirection.Bearish)
                verdict.MarketRegime = "TRENDING_BEAR";
            else
                verdict.MarketRegime = "RANGING";

            // 5. Evaluate Long & Short Confluence Slices
            bool evaluateLong = string.Equals(strategy.Direction, "BUY", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(strategy.Direction, "BOTH", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(strategy.Direction, "BIDIRECTIONAL", StringComparison.OrdinalIgnoreCase) ||
                                string.IsNullOrWhiteSpace(strategy.Direction);

            bool evaluateShort = string.Equals(strategy.Direction, "SELL", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(strategy.Direction, "BOTH", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(strategy.Direction, "BIDIRECTIONAL", StringComparison.OrdinalIgnoreCase) ||
                                 string.IsNullOrWhiteSpace(strategy.Direction);

            var longEval = evaluateLong ? EvaluateDirectionalSetup(candleList, currentPrice, smcAnalysis, strategy, true, currentAtr) : null;
            var shortEval = evaluateShort ? EvaluateDirectionalSetup(candleList, currentPrice, smcAnalysis, strategy, false, currentAtr) : null;

            // Select highest confluence direction
            DirectionalEvaluation chosen = null;
            if (longEval != null && shortEval != null)
            {
                if (longEval.IsExecutable && !shortEval.IsExecutable) chosen = longEval;
                else if (shortEval.IsExecutable && !longEval.IsExecutable) chosen = shortEval;
                else chosen = longEval.ConfluenceScore >= shortEval.ConfluenceScore ? longEval : shortEval;
            }
            else
            {
                chosen = longEval ?? shortEval;
            }

            if (chosen == null)
            {
                verdict.Decision = "WAIT";
                verdict.SetupStage = "Detected";
                verdict.WaitReason = "No active directional setup satisfies initial screening.";
                return verdict;
            }

            // Populate verdict from chosen evaluation
            verdict.Decision = chosen.IsExecutable ? (chosen.IsBullish ? "BUY" : "SELL") : "WAIT";
            verdict.SetupStage = chosen.SetupStage.ToString();
            verdict.ConfluenceScore = chosen.ConfluenceScore;
            verdict.EntryPrice = chosen.EntryPrice;
            verdict.StopLoss = chosen.StopLoss;
            verdict.TakeProfit = chosen.TakeProfit;
            verdict.RiskRewardRatio = chosen.RiskRewardRatio;
            verdict.SatisfiedRules.AddRange(chosen.SatisfiedRules);
            verdict.MissingRules.AddRange(chosen.MissingRules);
            verdict.SupportingEvidence.AddRange(chosen.SupportingEvidence);
            verdict.WaitReason = chosen.WaitReason;

            // 6. Calculate Position Sizing if Executable or Validated
            if (verdict.EntryPrice.HasValue && verdict.StopLoss.HasValue)
            {
                decimal slDistance = Math.Abs(verdict.EntryPrice.Value - verdict.StopLoss.Value);
                if (slDistance > 0)
                {
                    decimal riskPct = strategy.Risk?.RiskPerTradePercent ?? 1.0m;
                    decimal riskDollars = accountEquity * (riskPct / 100m);
                    decimal contractSize = RiskEngine.GetDefaultContractSize(strategy.Instrument);

                    decimal lotSize = riskDollars / (slDistance * contractSize);
                    verdict.RecommendedLotSize = Math.Max(0.01m, Math.Round(lotSize, 2));
                }
            }

            return verdict;
        }

        private class DirectionalEvaluation
        {
            public bool IsBullish { get; set; }
            public bool IsExecutable { get; set; }
            public StrategySetupStage SetupStage { get; set; } = StrategySetupStage.Detected;
            public int ConfluenceScore { get; set; }
            public decimal? EntryPrice { get; set; }
            public decimal? StopLoss { get; set; }
            public decimal? TakeProfit { get; set; }
            public decimal? RiskRewardRatio { get; set; }
            public List<string> SatisfiedRules { get; set; } = new List<string>();
            public List<string> MissingRules { get; set; } = new List<string>();
            public List<SmcEventEvidence> SupportingEvidence { get; set; } = new List<SmcEventEvidence>();
            public string WaitReason { get; set; }
        }

        private DirectionalEvaluation EvaluateDirectionalSetup(
            List<CanonicalCandle> candles,
            decimal currentPrice,
            MarketStructureAnalysisResult smc,
            LiquidityStrategyDto strategy,
            bool isBullish,
            decimal atr)
        {
            var eval = new DirectionalEvaluation { IsBullish = isBullish };
            int totalWeight = 0;
            int satisfiedWeight = 0;

            // 1. Premium / Discount Zone Check
            bool pdMandatory = string.Equals(strategy.MarketStructure?.PremiumDiscountZone, "MANDATORY", StringComparison.OrdinalIgnoreCase);
            bool pdOptional = string.Equals(strategy.MarketStructure?.PremiumDiscountZone, "OPTIONAL", StringComparison.OrdinalIgnoreCase);

            if (pdMandatory || pdOptional)
            {
                totalWeight += 15;
                bool pdValid = isBullish ? (smc.DealingRange?.CurrentZone == "Discount") : (smc.DealingRange?.CurrentZone == "Premium");
                if (pdValid)
                {
                    satisfiedWeight += 15;
                    eval.SatisfiedRules.Add(isBullish ? "Price is in Discount Zone (< 50% Dealing Range)" : "Price is in Premium Zone (> 50% Dealing Range)");
                }
                else
                {
                    eval.MissingRules.Add(isBullish ? "Price must be in Discount Zone for BUY" : "Price must be in Premium Zone for SELL");
                    if (pdMandatory)
                    {
                        eval.WaitReason = isBullish
                            ? $"WAIT: Price ({currentPrice}) is in Premium territory. Institutional longs require Discount pricing."
                            : $"WAIT: Price ({currentPrice}) is in Discount territory. Institutional shorts require Premium pricing.";
                        eval.SetupStage = StrategySetupStage.Invalidated;
                        return eval;
                    }
                }
            }

            // 2. Liquidity Sweep Check
            bool sweepMandatory = string.Equals(strategy.Liquidity?.LiquiditySweep, "MANDATORY", StringComparison.OrdinalIgnoreCase);
            bool sweepOptional = string.Equals(strategy.Liquidity?.LiquiditySweep, "OPTIONAL", StringComparison.OrdinalIgnoreCase);

            var targetSweepDirection = isBullish ? StructureDirection.Bullish : StructureDirection.Bearish;
            var recentSweeps = smc.Events
                .Where(e => e.EventType == MarketStructureEventType.LiquiditySweep && e.Direction == targetSweepDirection)
                .OrderByDescending(e => e.EventTimestampUtc)
                .ToList();

            if (sweepMandatory || sweepOptional)
            {
                totalWeight += 25;
                if (recentSweeps.Count > 0)
                {
                    var sweep = recentSweeps[0];
                    satisfiedWeight += 25;
                    eval.SatisfiedRules.Add($"Confirmed Liquidity Sweep ({sweep.DetectionRule} at {sweep.PriceLevel})");
                    eval.SupportingEvidence.Add(sweep);
                }
                else
                {
                    eval.MissingRules.Add(isBullish ? "Confirmed SSL Sweep below swing low" : "Confirmed BSL Sweep above swing high");
                    if (sweepMandatory)
                    {
                        eval.WaitReason = isBullish
                            ? "WAIT: No sell-side liquidity (SSL) sweep confirmed. Awaiting stop hunt into liquidity pool."
                            : "WAIT: No buy-side liquidity (BSL) sweep confirmed. Awaiting stop hunt into buy-side liquidity pool.";
                        eval.SetupStage = StrategySetupStage.Detected;
                        return eval;
                    }
                }
            }

            // 3. Order Block & Mitigation Check
            string obRequirement = isBullish ? strategy.OrderBlocks?.BullishOb : strategy.OrderBlocks?.BearishOb;
            bool obMandatory = string.Equals(obRequirement, "MANDATORY", StringComparison.OrdinalIgnoreCase);
            bool obOptional = string.Equals(obRequirement, "OPTIONAL", StringComparison.OrdinalIgnoreCase);

            var targetObDirection = isBullish ? StructureDirection.Bullish : StructureDirection.Bearish;
            var activeObs = smc.ActiveOrderBlocks
                .Where(ob => ob.Direction == targetObDirection)
                .OrderByDescending(ob => ob.EventTimestampUtc)
                .ToList();

            SmcEventEvidence matchedOb = null;
            if (obMandatory || obOptional)
            {
                totalWeight += 25;
                if (activeObs.Count > 0)
                {
                    matchedOb = activeObs[0];
                    satisfiedWeight += 25;
                    eval.SatisfiedRules.Add($"Active {targetObDirection} Order Block ({matchedOb.PriceZone.Bottom} - {matchedOb.PriceZone.Top})");
                    eval.SupportingEvidence.Add(matchedOb);
                }
                else
                {
                    eval.MissingRules.Add($"Fresh Unmitigated {targetObDirection} Order Block");
                    if (obMandatory)
                    {
                        eval.WaitReason = $"WAIT: No unmitigated {targetObDirection} Order Block found to anchor institutional order.";
                        eval.SetupStage = StrategySetupStage.Detected;
                        return eval;
                    }
                }
            }

            // 4. CHOCH / BOS Trend Confirmation
            bool chochMandatory = string.Equals(strategy.MarketStructure?.Choch, "MANDATORY", StringComparison.OrdinalIgnoreCase);
            bool chochOptional = string.Equals(strategy.MarketStructure?.Choch, "OPTIONAL", StringComparison.OrdinalIgnoreCase);

            var recentBreaks = smc.Events
                .Where(e => (e.EventType == MarketStructureEventType.CHOCH || e.EventType == MarketStructureEventType.BOS) && e.Direction == targetObDirection)
                .OrderByDescending(e => e.EventTimestampUtc)
                .ToList();

            if (chochMandatory || chochOptional)
            {
                totalWeight += 20;
                if (recentBreaks.Count > 0)
                {
                    var brk = recentBreaks[0];
                    satisfiedWeight += 20;
                    eval.SatisfiedRules.Add($"Structural Shift ({brk.EventTypeName} {brk.DirectionName} at {brk.PriceLevel})");
                    eval.SupportingEvidence.Add(brk);
                }
                else
                {
                    eval.MissingRules.Add($"Confirmed CHOCH / BOS {targetObDirection}");
                    if (chochMandatory)
                    {
                        eval.WaitReason = $"WAIT: Change of Character (CHOCH) in {targetObDirection} direction not yet confirmed.";
                        eval.SetupStage = StrategySetupStage.Validated;
                        return eval;
                    }
                }
            }

            // 5. Fair Value Gap Confluence
            string fvgRequirement = isBullish ? strategy.FairValueGaps?.BullishFvg : strategy.FairValueGaps?.BearishFvg;
            bool fvgMandatory = string.Equals(fvgRequirement, "MANDATORY", StringComparison.OrdinalIgnoreCase);
            bool fvgOptional = string.Equals(fvgRequirement, "OPTIONAL", StringComparison.OrdinalIgnoreCase);

            var activeFvgs = smc.ActiveFairValueGaps
                .Where(f => f.Direction == targetObDirection)
                .OrderByDescending(f => f.EventTimestampUtc)
                .ToList();

            if (fvgMandatory || fvgOptional)
            {
                totalWeight += 15;
                if (activeFvgs.Count > 0)
                {
                    var fvg = activeFvgs[0];
                    satisfiedWeight += 15;
                    eval.SatisfiedRules.Add($"Unmitigated {targetObDirection} FVG ({fvg.PriceZone.Bottom} - {fvg.PriceZone.Top}, CE: {fvg.PriceLevel})");
                    eval.SupportingEvidence.Add(fvg);
                }
                else
                {
                    eval.MissingRules.Add($"Unmitigated {targetObDirection} Fair Value Gap");
                    if (fvgMandatory)
                    {
                        eval.WaitReason = $"WAIT: Mandatory Fair Value Gap (FVG) imbalance missing.";
                        eval.SetupStage = StrategySetupStage.Validated;
                        return eval;
                    }
                }
            }

            // Calculate Confluence Score
            eval.ConfluenceScore = totalWeight > 0 ? (int)Math.Round(((double)satisfiedWeight / totalWeight) * 100.0) : 50;

            // 6. Calculate Entry, Stop Loss, and Take Profit
            decimal entryPrice = currentPrice;
            decimal stopLoss = 0;

            string slType = strategy.Risk?.StopLossType ?? "ATR_MULTIPLE";
            decimal atrMult = strategy.Risk?.AtrMultiplier ?? 1.5m;
            decimal rr = strategy.Risk?.RiskRewardRatio ?? 2.0m;

            if (slType == "ORDER_BLOCK_LEVEL" && matchedOb != null)
            {
                stopLoss = isBullish ? (matchedOb.PriceZone.Bottom - (atr * 0.2m)) : (matchedOb.PriceZone.Top + (atr * 0.2m));
            }
            else if (slType == "SWING_EXTREME")
            {
                var swingExtreme = isBullish
                    ? smc.Events.Where(e => e.EventType == MarketStructureEventType.SwingLow).OrderByDescending(e => e.EventTimestampUtc).FirstOrDefault()
                    : smc.Events.Where(e => e.EventType == MarketStructureEventType.SwingHigh).OrderByDescending(e => e.EventTimestampUtc).FirstOrDefault();

                if (swingExtreme != null)
                {
                    stopLoss = isBullish ? (swingExtreme.PriceLevel - (atr * 0.1m)) : (swingExtreme.PriceLevel + (atr * 0.1m));
                }
                else
                {
                    stopLoss = isBullish ? (entryPrice - (atr * atrMult)) : (entryPrice + (atr * atrMult));
                }
            }
            else
            {
                // ATR Multiple Default
                stopLoss = isBullish ? (entryPrice - (atr * atrMult)) : (entryPrice + (atr * atrMult));
            }

            decimal slDistance = Math.Abs(entryPrice - stopLoss);
            decimal tpDistance = slDistance * rr;
            decimal takeProfit = isBullish ? (entryPrice + tpDistance) : (entryPrice - tpDistance);

            eval.EntryPrice = Math.Round(entryPrice, 5);
            eval.StopLoss = Math.Round(stopLoss, 5);
            eval.TakeProfit = Math.Round(takeProfit, 5);
            eval.RiskRewardRatio = rr;

            // Setup is confirmed and executable
            eval.IsExecutable = true;
            eval.SetupStage = StrategySetupStage.Confirmed;
            eval.SatisfiedRules.Add($"Risk-to-Reward Validated: 1:{rr:F1} (Risk: {slDistance:F2}, Reward: {tpDistance:F2})");

            return eval;
        }

        private static decimal CalculateAtr(List<CanonicalCandle> candles, int period)
        {
            if (candles.Count < 2) return 1.0m;
            int count = Math.Min(candles.Count - 1, period);
            decimal sumTr = 0;

            for (int i = candles.Count - count; i < candles.Count; i++)
            {
                var cur = candles[i];
                var prev = candles[i - 1];
                decimal tr = Math.Max(cur.High - cur.Low, Math.Max(Math.Abs(cur.High - prev.Close), Math.Abs(cur.Low - prev.Close)));
                sumTr += tr;
            }

            return Math.Max(0.0001m, sumTr / count);
        }
    }
}
