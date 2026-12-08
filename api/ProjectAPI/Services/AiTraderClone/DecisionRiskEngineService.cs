using System;
using System.Collections.Generic;
using System.Linq;
using Project;
using Project.AiTraderClone;

namespace ProjectAPI.Services.AiTraderClone
{
    /// <summary>
    /// Module 5: Decision & Risk Engine.
    /// Deterministic calculation of stop-loss / take-profit distance, planned R:R,
    /// position risk amount, recommended lot size, poor R:R warning, overtrading &
    /// revenge-trading behavior checks, and historical comparison.
    /// Enforces ExecutionGuard.IsExecutionProhibited = true.
    /// </summary>
    public class DecisionRiskEngineService
    {
        private static readonly Lazy<DecisionRiskEngineService> _instance =
            new Lazy<DecisionRiskEngineService>(() => new DecisionRiskEngineService());

        public static DecisionRiskEngineService Instance => _instance.Value;

        public DecisionRiskEvaluationDto EvaluateDecisionRisk(
            string symbol,
            string direction,
            decimal? entryPrice,
            decimal? stopLoss,
            decimal? takeProfit,
            decimal accountBalance,
            decimal requestedRiskPercent,
            PersonalTradingProfileDto brainProfile = null,
            IEnumerable<Trade> recentTrades = null,
            int maxTradesPerDay = 5,
            decimal minAcceptableRr = 1.5m,
            DateTime? evaluationUtc = null)
        {
            ExecutionGuard.AssertExecutionProhibited();

            DateTime nowUtc = evaluationUtc ?? DateTime.UtcNow;
            string cleanSymbol = string.IsNullOrWhiteSpace(symbol) ? "XAUUSD" : symbol.Trim().ToUpperInvariant();
            string cleanDir = string.IsNullOrWhiteSpace(direction) ? "WAIT" : direction.Trim().ToUpperInvariant();
            decimal balance = accountBalance > 0m ? accountBalance : 10000m;
            decimal riskPct = requestedRiskPercent > 0m ? requestedRiskPercent : 1.0m;

            var eval = new DecisionRiskEvaluationDto
            {
                Symbol = cleanSymbol,
                Direction = cleanDir,
                EntryPrice = entryPrice,
                StopLoss = stopLoss,
                TakeProfit = takeProfit,
                AccountBalance = balance,
                RequestedRiskPercent = riskPct,
                EstimatedPositionRiskAmount = Math.Round(balance * (riskPct / 100m), 2),
                RiskScore = 85
            };

            // 1. SL / TP distances and Planned R:R
            if (entryPrice.HasValue && entryPrice.Value > 0m && stopLoss.HasValue && stopLoss.Value > 0m)
            {
                eval.StopLossDistance = Math.Round(Math.Abs(entryPrice.Value - stopLoss.Value), 5);

                // Validate directional placement
                bool invalidSlSide = (cleanDir == "BUY" || cleanDir == "LONG")
                    ? stopLoss.Value >= entryPrice.Value
                    : ((cleanDir == "SELL" || cleanDir == "SHORT") && stopLoss.Value <= entryPrice.Value);

                if (invalidSlSide)
                {
                    eval.RiskWarnings.Add($"Stop Loss ({stopLoss.Value:0.####}) sits on wrong side of {cleanDir} entry ({entryPrice.Value:0.####}).");
                    eval.RiskScore -= 30;
                }
                else if (eval.StopLossDistance > 0m)
                {
                    // Contract-size aware recommended lot sizing using InstrumentSpecificationService
                    var specResult = InstrumentSpecificationService.Instance.GetSpecification("*", "*", cleanSymbol);
                    decimal contractSize = specResult != null && specResult.IsAvailable && specResult.Specification != null && specResult.Specification.ContractSize > 0m
                        ? specResult.Specification.ContractSize
                        : RiskEngine.GetDefaultContractSize(cleanSymbol);
                    decimal riskPerLot = eval.StopLossDistance * contractSize;
                    if (cleanSymbol.EndsWith("JPY") && entryPrice.Value > 0m)
                    {
                        riskPerLot = riskPerLot / entryPrice.Value;
                    }
                    if (riskPerLot > 0m)
                    {
                        eval.RecommendedLots = Math.Max(0.01m, Math.Round(eval.EstimatedPositionRiskAmount / riskPerLot, 2));
                    }
                }
            }
            else
            {
                eval.RiskWarnings.Add("Missing entry or Stop Loss level — position risk cannot be capped safely.");
                eval.RiskScore -= 25;
            }

            if (entryPrice.HasValue && entryPrice.Value > 0m && takeProfit.HasValue && takeProfit.Value > 0m && eval.StopLossDistance > 0m)
            {
                eval.TakeProfitDistance = Math.Round(Math.Abs(takeProfit.Value - entryPrice.Value), 5);
                bool invalidTpSide = (cleanDir == "BUY" || cleanDir == "LONG")
                    ? takeProfit.Value <= entryPrice.Value
                    : ((cleanDir == "SELL" || cleanDir == "SHORT") && takeProfit.Value >= entryPrice.Value);

                if (invalidTpSide)
                {
                    eval.RiskWarnings.Add($"Take Profit ({takeProfit.Value:0.####}) is not in the profitable {cleanDir} direction.");
                    eval.RiskScore -= 20;
                }
                else
                {
                    eval.PlannedRiskReward = Math.Round(eval.TakeProfitDistance / eval.StopLossDistance, 2);
                    if (eval.PlannedRiskReward.Value < minAcceptableRr)
                    {
                        eval.IsPoorRiskReward = true;
                        eval.RiskWarnings.Add($"Poor Planned R:R ({eval.PlannedRiskReward.Value:0.##}R < {minAcceptableRr:0.##}R minimum required).");
                        eval.Suggestions.Add($"Widen target or refine entry at pullback zone to achieve >= {minAcceptableRr:0.##}R.");
                        eval.RiskScore -= 20;
                    }
                }
            }
            else if (eval.StopLossDistance > 0m)
            {
                eval.RiskWarnings.Add("No Take Profit target defined — Planned R:R unavailable.");
                eval.RiskScore -= 10;
            }

            // 2. Behavioral Overtrading & Revenge-Trading Checks from recent trades
            var tradeList = (recentTrades ?? Enumerable.Empty<Trade>())
                .Where(t => t != null && t.Status != 0)
                .OrderByDescending(t => t.CloseTime ?? t.OpenTime)
                .ToList();

            eval.TradesTodayCount = tradeList.Count(t => t.OpenTime.Date == nowUtc.Date);
            if (eval.TradesTodayCount >= Math.Max(1, maxTradesPerDay))
            {
                eval.IsOvertradingRisk = true;
                eval.RiskWarnings.Add($"Overtrading threshold reached: {eval.TradesTodayCount} trade(s) already taken today (limit: {maxTradesPerDay}).");
                eval.Suggestions.Add("Step away from execution for the rest of this session unless an A+ HTF setup prints.");
                eval.RiskScore -= 20;
            }

            int lossStreak = 0;
            foreach (var t in tradeList.Where(TradeReconciliationEngine.IsCompletedTrade))
            {
                if (t.NetProfit < 0m) lossStreak++;
                else if (t.NetProfit > 0m) break;
            }
            eval.RecentConsecutiveLosses = lossStreak;

            var latestCompleted = tradeList.FirstOrDefault(TradeReconciliationEngine.IsCompletedTrade);
            bool rapidAfterLoss = latestCompleted != null &&
                                  latestCompleted.NetProfit < 0m &&
                                  latestCompleted.CloseTime.HasValue &&
                                  (nowUtc - latestCompleted.CloseTime.Value).TotalMinutes >= 0 &&
                                  (nowUtc - latestCompleted.CloseTime.Value).TotalMinutes <= 15;

            if (lossStreak >= 2 || rapidAfterLoss)
            {
                eval.IsRevengeTradingRisk = true;
                eval.RiskWarnings.Add(rapidAfterLoss
                    ? "Revenge-trading risk: last trade closed at a loss less than 15 minutes ago."
                    : $"Loss-streak warning: {lossStreak} consecutive losing trades detected.");
                eval.Suggestions.Add("Reduce risk per trade by 50% or wait 15+ minutes before entering a new setup.");
                eval.RiskScore -= 15;
            }

            // 3. Risk per trade cap check
            if (riskPct > 2.0m)
            {
                eval.RiskWarnings.Add($"Requested risk ({riskPct:0.##}%) exceeds standard institutional cap (2.0%).");
                eval.Suggestions.Add("Scale position size back to 0.5% - 1.0% risk per trade.");
                eval.RiskScore -= 15;
            }

            // 4. Compare against Personal Trading Brain historical stats
            if (brainProfile != null && brainProfile.TotalClosedTradesAnalyzed > 0)
            {
                if (brainProfile.RiskBehavior != null && brainProfile.RiskBehavior.StopLossUsageRatePercent < 75m)
                {
                    eval.Suggestions.Add($"Your Personal Brain shows {brainProfile.RiskBehavior.StopLossUsageRatePercent:0.#}% SL compliance — enforce bracket SL placement on every setup.");
                }

                var symStat = brainProfile.InstrumentStats?.FirstOrDefault(i => string.Equals(i.Symbol, cleanSymbol, StringComparison.OrdinalIgnoreCase));
                if (symStat != null && symStat.TradeCount >= 3 && symStat.NetProfit < 0m)
                {
                    eval.RiskWarnings.Add($"Historical warning: {cleanSymbol} is net negative (${symStat.NetProfit:F2}, {symStat.WinRate:0.#}% WR across {symStat.TradeCount} closed trades).");
                    eval.Suggestions.Add($"Require extra confirmation or cut {cleanSymbol} sizing until expectancy turns positive.");
                }
            }

            if (eval.Suggestions.Count == 0)
            {
                eval.Suggestions.Add($"Position sizing calibrated at {eval.RecommendedLots:0.##} lots for ${eval.EstimatedPositionRiskAmount:F2} ({riskPct:0.##}%) risk.");
            }

            eval.RiskScore = Math.Max(0, Math.Min(100, eval.RiskScore));
            return eval;
        }
    }
}
