using System;
using System.Collections.Generic;
using System.Linq;

namespace Project
{
    public class ComprehensiveTradeMetrics
    {
        public int TotalTrades { get; set; }
        public int WinningTrades { get; set; }
        public int LosingTrades { get; set; }
        public int BreakevenTrades { get; set; }

        public decimal WinRate { get; set; }
        public decimal LossRate { get; set; }
        public decimal BreakevenRate { get; set; }

        public decimal GrossProfit { get; set; }
        public decimal GrossLoss { get; set; }
        public decimal TotalCommission { get; set; }
        public decimal TotalSwap { get; set; }
        public decimal TotalFee { get; set; }
        public decimal NetProfit { get; set; }

        public decimal ProfitFactor { get; set; }
        public decimal AverageWin { get; set; }
        public decimal AverageLoss { get; set; }
        public decimal WinLossRatio { get; set; }
        public decimal Expectancy { get; set; } // Expectancy in account currency per trade

        public decimal TotalRMultiple { get; set; }
        public decimal AverageRMultiple { get; set; }
        public decimal AveragePlannedRR { get; set; }

        public decimal LargestWin { get; set; }
        public decimal LargestLoss { get; set; }

        public int MaxConsecutiveWins { get; set; }
        public int MaxConsecutiveLosses { get; set; }

        public double AverageTradeDurationSeconds { get; set; }
        public decimal MaxDrawdownPercent { get; set; }
        public decimal CurrentDrawdownPercent { get; set; }
        public decimal RecoveryFactor { get; set; }
    }

    /// <summary>
    /// Pure mathematical domain engine for quantitative risk management,
    /// R-Multiple calculations, centralized trade analytics, and funded account compliance.
    /// Strictly read-only analysis following the Zero-Live-Execution invariant.
    /// </summary>
    public static class RiskEngine
    {
        /// <summary>
        /// Calculates the planned Risk-to-Reward ratio based on Entry, TakeProfit, StopLoss, and Direction.
        /// TradeType: 1 = Buy (Long), 2 = Sell (Short).
        /// </summary>
        public static decimal? CalculatePlannedRR(decimal openPrice, decimal? takeProfit, decimal? stopLoss, byte tradeType)
        {
            if (!takeProfit.HasValue || !stopLoss.HasValue || takeProfit.Value <= 0 || stopLoss.Value <= 0)
            {
                return null;
            }

            if (tradeType == 1) // Long / Buy
            {
                decimal risk = openPrice - stopLoss.Value;
                decimal reward = takeProfit.Value - openPrice;
                if (risk <= 0 || reward <= 0) return null;
                return Math.Round(reward / risk, 2);
            }
            else if (tradeType == 2) // Short / Sell
            {
                decimal risk = stopLoss.Value - openPrice;
                decimal reward = openPrice - takeProfit.Value;
                if (risk <= 0 || reward <= 0) return null;
                return Math.Round(reward / risk, 2);
            }

            return null;
        }

        /// <summary>
        /// Calculates the realized R-Multiple based on entry, close, stop loss, and trade direction.
        /// TradeType: 1 = Buy (Long), 2 = Sell (Short).
        /// </summary>
        public static decimal? CalculateRMultiple(decimal openPrice, decimal? closePrice, decimal? stopLoss, byte tradeType)
        {
            if (!closePrice.HasValue || !stopLoss.HasValue)
            {
                return null;
            }

            decimal risk = Math.Abs(openPrice - stopLoss.Value);
            if (risk == 0)
            {
                return 0m;
            }

            decimal reward = tradeType == 1
                ? (closePrice.Value - openPrice)
                : (openPrice - closePrice.Value);

            return Math.Round(reward / risk, 2);
        }

        /// <summary>
        /// Calculates initial monetary risk in account currency based on volume, contract size, and stop loss distance.
        /// If contractSize is not passed, retrieves verified broker specifications.
        /// If specifications are unavailable, returns 0 rather than fabricating values.
        /// </summary>
        public static decimal CalculateInitialMonetaryRisk(string symbol, decimal volume, decimal openPrice, decimal? stopLoss, byte tradeType, decimal contractSize = 0, string broker = null, string exchange = null)
        {
            if (!stopLoss.HasValue || volume <= 0)
            {
                return 0m;
            }

            decimal riskDistance = Math.Abs(openPrice - stopLoss.Value);
            if (riskDistance <= 0) return 0m;

            if (contractSize <= 0)
            {
                var spec = InstrumentSpecificationService.Instance.GetSpecification(broker, exchange, symbol);
                if (spec.IsAvailable && spec.ContractSize > 0)
                {
                    contractSize = spec.ContractSize;
                }
                else
                {
                    contractSize = GetDefaultContractSize(symbol);
                }
            }

            if (contractSize <= 0)
            {
                return 0m; // Specification unavailable: do not fabricate arbitrary numbers
            }

            return Math.Round(volume * riskDistance * contractSize, 2);
        }

        /// <summary>
        /// Calculates realized R-Multiple from exact monetary risk: Realized Net P&L / Initial Monetary Risk.
        /// </summary>
        public static decimal? CalculateActualRMultipleFromMonetary(decimal netProfit, decimal initialMonetaryRisk)
        {
            if (initialMonetaryRisk <= 0)
            {
                return null;
            }

            return Math.Round(netProfit / initialMonetaryRisk, 2);
        }

        /// <summary>
        /// Verified institutional contract sizes.
        /// Delegates to InstrumentSpecificationService and returns 0 for unverified specifications.
        /// Never fabricates arbitrary contract sizes.
        /// </summary>
        public static decimal GetDefaultContractSize(string symbol)
        {
            if (string.IsNullOrWhiteSpace(symbol)) return 0m;

            // First check unified specification registry
            var spec = InstrumentSpecificationService.Instance.GetSpecification(null, null, symbol);
            if (spec.IsAvailable && spec.ContractSize > 0)
            {
                return spec.ContractSize;
            }

            string s = symbol.ToUpperInvariant().Trim();

            // 1. Delta Exchange Crypto & Gold Derivatives
            if (s == "XAUTUSD" || s == "PAXGUSD") return 0.001m; // 0.001 troy oz per contract
            if (s == "BTCUSD_DELTA" || s == "BTCUSD_PERP") return 0.001m;
            if (s == "ETHUSD_DELTA" || s == "ETHUSD_PERP") return 0.01m;

            // 2. Standard MT5 Metals CFDs
            if (s == "XAUUSD" || s == "GOLD" || s == "XAUUSD.A" || s == "XAUUSD.PRO") return 100m; // 100 troy oz per lot
            if (s == "XAGUSD" || s == "SILVER") return 5000m; // 5000 troy oz per lot

            // 3. Crypto Standard CFD Lots
            if (s == "BTCUSD" || s == "ETHUSD") return 1m;

            // 4. Major Forex Pairs
            if (s == "EURUSD" || s == "GBPUSD" || s == "AUDUSD" || s == "NZDUSD" || s == "USDCHF" || s == "USDCAD" || s == "USDJPY")
            {
                return 100000m;
            }

            // Return 0 if specification is unknown rather than fabricating an arbitrary number
            return 0m;
        }

        /// <summary>
        /// Calculates percentage drawdown from a reference baseline.
        /// </summary>
        public static decimal CalculateDrawdownPercent(decimal referenceCapital, decimal currentEquity)
        {
            if (referenceCapital <= 0)
            {
                return 0m;
            }

            if (currentEquity >= referenceCapital)
            {
                return 0m;
            }

            decimal loss = referenceCapital - currentEquity;
            return Math.Round((loss / referenceCapital) * 100m, 2);
        }

        /// <summary>
        /// Evaluates if the current equity breaches the prop firm's daily drawdown rule.
        /// </summary>
        public static bool IsDailyDrawdownBreached(decimal? dailyStartingEquity, decimal currentEquity, decimal? maxDailyLossPercent)
        {
            if (!dailyStartingEquity.HasValue || dailyStartingEquity.Value <= 0 || !maxDailyLossPercent.HasValue || maxDailyLossPercent.Value <= 0)
            {
                return false;
            }

            decimal drawdownPct = CalculateDrawdownPercent(dailyStartingEquity.Value, currentEquity);
            return drawdownPct >= maxDailyLossPercent.Value;
        }

        /// <summary>
        /// Evaluates if the current equity breaches the prop firm's overall maximum drawdown limit.
        /// </summary>
        public static bool IsOverallDrawdownBreached(decimal initialBalance, decimal currentEquity, decimal? maxOverallDrawdownPercent)
        {
            if (initialBalance <= 0 || !maxOverallDrawdownPercent.HasValue || maxOverallDrawdownPercent.Value <= 0)
            {
                return false;
            }

            decimal drawdownPct = CalculateDrawdownPercent(initialBalance, currentEquity);
            return drawdownPct >= maxOverallDrawdownPercent.Value;
        }

        /// <summary>
        /// Single Centralized Source of Truth for Quantitative Trading Performance Metrics across
        /// Dashboard, Journal, Analytics, Risk Guard, and AI Coach.
        /// Guarantees exact mathematical consistency across the entire application.
        /// </summary>
        public static ComprehensiveTradeMetrics CalculateAggregateMetrics(IEnumerable<Trade> trades, decimal initialBalance = 100000m)
        {
            var result = new ComprehensiveTradeMetrics();
            if (trades == null) return result;

            var tradeList = trades.OrderBy(t => t.CloseTime ?? t.OpenTime).ToList();
            result.TotalTrades = tradeList.Count;

            if (result.TotalTrades == 0) return result;

            int wins = 0;
            int losses = 0;
            int be = 0;

            decimal grossProfit = 0m;
            decimal grossLoss = 0m;
            decimal totalComm = 0m;
            decimal totalSwap = 0m;
            decimal totalFee = 0m;
            decimal totalNet = 0m;

            var rList = new List<decimal>();
            var plannedRRList = new List<decimal>();
            var durationList = new List<double>();

            decimal peakBalance = initialBalance > 0 ? initialBalance : 0m;
            decimal runningBalance = initialBalance;
            decimal maxDrawdownAmt = 0m;
            decimal maxDrawdownPct = 0m;

            int curWinStreak = 0;
            int maxWinStreak = 0;
            int curLossStreak = 0;
            int maxLossStreak = 0;

            foreach (var t in tradeList)
            {
                decimal pnl = t.NetProfit;
                totalNet += pnl;
                runningBalance += pnl;

                // Prevent double-counting when legacy DeltaExchange records mirrored Fee into Commission
                bool feeDuplicatedInComm = string.Equals(t.Source, "DeltaExchange", StringComparison.OrdinalIgnoreCase)
                    && t.Fee > 0m
                    && Math.Abs(t.Commission - t.Fee) < 0.01m;

                totalComm += feeDuplicatedInComm ? 0m : t.Commission;
                totalSwap += t.Swap;
                totalFee += t.Fee;

                // Canonical NetProfit outcome classification:
                // > 0 = Win, < 0 = Loss, == 0 = Breakeven (zero-P&L scratch trade is never a loss).
                if (pnl > 0m)
                {
                    wins++;
                    grossProfit += pnl;
                    curWinStreak++;
                    if (curWinStreak > maxWinStreak) maxWinStreak = curWinStreak;
                    curLossStreak = 0;

                    if (pnl > result.LargestWin) result.LargestWin = pnl;
                }
                else if (pnl < 0m)
                {
                    losses++;
                    grossLoss += Math.Abs(pnl);
                    curLossStreak++;
                    if (curLossStreak > maxLossStreak) maxLossStreak = curLossStreak;
                    curWinStreak = 0;

                    if (pnl < result.LargestLoss) result.LargestLoss = pnl;
                }
                else
                {
                    be++;
                    curWinStreak = 0;
                    curLossStreak = 0;
                }

                if (t.RMultiple.HasValue)
                {
                    rList.Add(t.RMultiple.Value);
                }

                if (t.StopLoss.HasValue && t.TakeProfit.HasValue)
                {
                    var plannedRR = CalculatePlannedRR(t.OpenPrice, t.TakeProfit, t.StopLoss, t.TradeType);
                    if (plannedRR.HasValue) plannedRRList.Add(plannedRR.Value);
                }

                if (t.CloseTime.HasValue)
                {
                    double dur = (t.CloseTime.Value - t.OpenTime).TotalSeconds;
                    if (dur >= 0) durationList.Add(dur);
                }

                // Drawdown tracking
                if (runningBalance > peakBalance)
                {
                    peakBalance = runningBalance;
                }
                else if (peakBalance > 0)
                {
                    decimal dd = peakBalance - runningBalance;
                    if (dd > maxDrawdownAmt) maxDrawdownAmt = dd;
                    decimal ddPct = Math.Round((dd / peakBalance) * 100m, 2);
                    if (ddPct > maxDrawdownPct) maxDrawdownPct = ddPct;
                }
            }

            result.WinningTrades = wins;
            result.LosingTrades = losses;
            result.BreakevenTrades = be;

            result.WinRate = Math.Round(((decimal)wins / result.TotalTrades) * 100m, 2);
            result.LossRate = Math.Round(((decimal)losses / result.TotalTrades) * 100m, 2);
            result.BreakevenRate = Math.Round(((decimal)be / result.TotalTrades) * 100m, 2);

            result.GrossProfit = Math.Round(grossProfit, 2);
            decimal calculatedGrossLoss = Math.Round(grossLoss, 2);
            result.GrossLoss = calculatedGrossLoss;
            result.TotalCommission = Math.Round(totalComm, 2);
            result.TotalSwap = Math.Round(totalSwap, 2);
            result.TotalFee = Math.Round(totalFee, 2);
            result.NetProfit = Math.Round(totalNet, 2);

            result.ProfitFactor = calculatedGrossLoss > 0 
                ? Math.Round(grossProfit / calculatedGrossLoss, 2) 
                : (grossProfit > 0 ? 99.99m : 0m);

            result.AverageWin = wins > 0 ? Math.Round(grossProfit / wins, 2) : 0m;
            result.AverageLoss = losses > 0 ? Math.Round(calculatedGrossLoss / losses, 2) : 0m;
            result.WinLossRatio = result.AverageLoss > 0 ? Math.Round(result.AverageWin / result.AverageLoss, 2) : (result.AverageWin > 0 ? 99.99m : 0m);

            // Mathematical Expectancy in account currency per trade
            decimal pWin = (decimal)wins / result.TotalTrades;
            decimal pLoss = (decimal)losses / result.TotalTrades;
            result.Expectancy = Math.Round((pWin * result.AverageWin) - (pLoss * result.AverageLoss), 2);

            result.TotalRMultiple = Math.Round(rList.Sum(), 2);
            result.AverageRMultiple = rList.Count > 0 ? Math.Round(rList.Average(), 2) : 0m;
            result.AveragePlannedRR = plannedRRList.Count > 0 ? Math.Round(plannedRRList.Average(), 2) : 0m;

            result.MaxConsecutiveWins = maxWinStreak;
            result.MaxConsecutiveLosses = maxLossStreak;

            result.AverageTradeDurationSeconds = durationList.Count > 0 ? Math.Round(durationList.Average(), 1) : 0.0;
            result.MaxDrawdownPercent = maxDrawdownPct;
            result.CurrentDrawdownPercent = peakBalance > 0 ? Math.Round(((peakBalance - runningBalance) / peakBalance) * 100m, 2) : 0m;
            result.RecoveryFactor = maxDrawdownAmt > 0 ? Math.Round(totalNet / maxDrawdownAmt, 2) : (totalNet > 0 ? 99.99m : 0m);

            return result;
        }

        /// <summary>
        /// Calculates ATR-based dynamic stop loss price.
        /// TradeType: 1 = Buy/Long, 2 = Sell/Short.
        /// </summary>
        public static decimal CalculateAtrStopLoss(decimal entryPrice, decimal atr, decimal atrMultiplier, byte tradeType)
        {
            decimal slDistance = atr * Math.Max(0.1m, atrMultiplier);
            return tradeType == 1
                ? Math.Round(entryPrice - slDistance, 5)
                : Math.Round(entryPrice + slDistance, 5);
        }

        /// <summary>
        /// Calculates Take Profit price based on entry, stop loss, and configured Risk-to-Reward ratio.
        /// </summary>
        public static decimal CalculateTakeProfit(decimal entryPrice, decimal stopLoss, decimal riskRewardRatio, byte tradeType)
        {
            decimal slDistance = Math.Abs(entryPrice - stopLoss);
            decimal tpDistance = slDistance * Math.Max(0.5m, riskRewardRatio);
            return tradeType == 1
                ? Math.Round(entryPrice + tpDistance, 5)
                : Math.Round(entryPrice - tpDistance, 5);
        }

        /// <summary>
        /// Calculates institutional lot size using account equity, risk %, stop loss distance, and instrument contract specification.
        /// </summary>
        public static decimal CalculateInstitutionalPositionSize(decimal accountEquity, decimal riskPercent, decimal entryPrice, decimal stopLoss, string symbol)
        {
            if (accountEquity <= 0 || riskPercent <= 0) return 0.01m;

            decimal slDistance = Math.Abs(entryPrice - stopLoss);
            if (slDistance <= 0) return 0.01m;

            decimal riskAmountDollars = accountEquity * (riskPercent / 100m);
            decimal contractSize = GetDefaultContractSize(symbol);

            if (contractSize <= 0)
            {
                return 0m; // Specification unavailable: do not fabricate arbitrary numbers
            }

            decimal rawLotSize = riskAmountDollars / (slDistance * contractSize);
            return Math.Max(0.01m, Math.Round(rawLotSize, 2));
        }

        /// <summary>
        /// Institutional Hard Risk Lock sentinel evaluating daily loss limits, consecutive losses, and max exposure.
        /// Strictly controls internal workflows and simulated trades, maintaining the Zero Live Execution policy.
        /// </summary>
        public static RiskLockEvaluation EvaluateHardRiskLock(
            decimal startingDailyEquity,
            decimal currentEquity,
            decimal maxDailyLossPercent,
            int consecutiveLosses = 0,
            int maxConsecutiveLosses = 3,
            int currentOpenPositions = 0,
            int maxOpenPositions = 5)
        {
            var eval = new RiskLockEvaluation();

            if (startingDailyEquity > 0 && maxDailyLossPercent > 0)
            {
                decimal ddPct = CalculateDrawdownPercent(startingDailyEquity, currentEquity);
                eval.CurrentDailyDrawdownPercent = ddPct;

                if (ddPct >= maxDailyLossPercent)
                {
                    eval.IsLocked = true;
                    eval.BreachType = "DAILY_LOSS_LIMIT";
                    eval.LockReason = $"CRITICAL RISK LOCK: Daily loss limit breached ({ddPct:F2}% >= {maxDailyLossPercent:F2}% threshold). Simulated trading halted until next trading session.";
                    return eval;
                }
            }

            if (maxConsecutiveLosses > 0 && consecutiveLosses >= maxConsecutiveLosses)
            {
                eval.IsLocked = true;
                eval.BreachType = "CONSECUTIVE_LOSS_LIMIT";
                eval.LockReason = $"RISK CIRCUIT BREAKER: Maximum consecutive loss limit reached ({consecutiveLosses} losses). Cooling-off period enforced.";
                return eval;
            }

            if (maxOpenPositions > 0 && currentOpenPositions >= maxOpenPositions)
            {
                eval.IsLocked = true;
                eval.BreachType = "MAX_OPEN_POSITIONS";
                eval.LockReason = $"EXPOSURE GUARD: Maximum open position limit reached ({currentOpenPositions}/{maxOpenPositions}). New orders blocked.";
                return eval;
            }

            return eval;
        }
    }

    public class RiskLockEvaluation
    {
        public bool IsLocked { get; set; }
        public string LockReason { get; set; }
        public string BreachType { get; set; } = "NONE";
        public decimal CurrentDailyDrawdownPercent { get; set; }
        public bool CanExecuteSimulatedTrade => !IsLocked;
    }
}
