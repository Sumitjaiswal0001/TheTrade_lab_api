using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Threading.Tasks;
using Project;
using Project.AiTraderClone;
using ProjectAPI.Models.MarketData;
using ProjectAPI.Services.Alerts;

namespace ProjectAPI.Services.AiTraderClone
{
    public class GuardianMonitorPositionInput
    {
        public string Source { get; set; }
        public string Symbol { get; set; }
        public string Direction { get; set; } // BUY / SELL
        public decimal EntryPrice { get; set; }
        public decimal CurrentPrice { get; set; }
        public decimal? StopLoss { get; set; }
        public decimal? TakeProfit { get; set; }
        public decimal UnrealizedPnl { get; set; }
        public decimal? LiquidationPrice { get; set; }
    }

    /// <summary>
    /// Module 6: AI Trade Monitor / Strategy Guardian.
    /// Monitors open trades read-only using market structure, strategy invalidation checks,
    /// liquidity exit risk, missing SL / liquidation proximity, audits completed trades,
    /// and dispatches deduplicated Dashboard / In-App / Browser alert payloads.
    /// Zero order placement, modification, or cancellation.
    /// </summary>
    public class AiTradeMonitorGuardianService
    {
        private static readonly Lazy<AiTradeMonitorGuardianService> _instance =
            new Lazy<AiTradeMonitorGuardianService>(() => new AiTradeMonitorGuardianService());

        public static AiTradeMonitorGuardianService Instance => _instance.Value;

        private readonly IndependentMarketIntelligenceService _marketIntel;
        private readonly AlertNotificationDispatcherService _dispatcher;
        private readonly AiTradingMemoryStore _memoryStore;

        public AiTradeMonitorGuardianService(
            IndependentMarketIntelligenceService marketIntel = null,
            AlertNotificationDispatcherService dispatcher = null,
            AiTradingMemoryStore memoryStore = null)
        {
            _marketIntel = marketIntel ?? IndependentMarketIntelligenceService.Instance;
            _dispatcher = dispatcher ?? AlertNotificationDispatcherService.Instance;
            _memoryStore = memoryStore ?? AiTradingMemoryStore.Instance;
        }

        public async Task<GuardianMonitorReportDto> MonitorForCallerAsync(
            int callerId,
            bool isSuperAdmin,
            int? tradingAccountId = null,
            bool dispatchNotifications = true,
            IDictionary<string, IndependentMarketAnalysisDto> precomputedMarketMap = null)
        {
            ExecutionGuard.AssertExecutionProhibited();

            var inputs = new List<GuardianMonitorPositionInput>();
            var recentClosed = new List<Trade>();

            try
            {
                using (var db = new MyTradeLabContext())
                {
                    var accQuery = db.TradingAccounts.Where(a => (isSuperAdmin || a.CreatedBy == callerId) && a.Status == 1);
                    if (tradingAccountId.HasValue && tradingAccountId.Value > 0)
                    {
                        accQuery = accQuery.Where(a => a.TradingAccountId == tradingAccountId.Value);
                    }
                    var accIds = await accQuery.Select(a => a.TradingAccountId).ToListAsync().ConfigureAwait(false);

                    if (accIds.Count > 0)
                    {
                        // 1. Live Delta positions
                        var deltaPos = await db.DeltaExchangePositions
                            .Where(p => accIds.Contains(p.TradingAccountId) && p.Size != 0)
                            .ToListAsync()
                            .ConfigureAwait(false);
                        foreach (var dp in deltaPos)
                        {
                            inputs.Add(new GuardianMonitorPositionInput
                            {
                                Source = "DeltaExchange",
                                Symbol = dp.ProductSymbol,
                                Direction = dp.Size >= 0 ? "BUY" : "SELL",
                                EntryPrice = dp.EntryPrice,
                                CurrentPrice = dp.MarkPrice > 0 ? dp.MarkPrice : dp.EntryPrice,
                                UnrealizedPnl = dp.UnrealizedPnl,
                                LiquidationPrice = dp.LiquidationPrice
                            });
                        }

                        // 2. Live MT5 open positions
                        var mt5Pos = await db.Mt5Positions
                            .Where(p => accIds.Contains(p.TradingAccountId) && p.Volume != 0)
                            .ToListAsync()
                            .ConfigureAwait(false);
                        foreach (var mp in mt5Pos)
                        {
                            bool isBuy = string.Equals(mp.PositionType, "POSITION_TYPE_BUY", StringComparison.OrdinalIgnoreCase) ||
                                         string.Equals(mp.PositionType, "BUY", StringComparison.OrdinalIgnoreCase);
                            inputs.Add(new GuardianMonitorPositionInput
                            {
                                Source = "MT5",
                                Symbol = mp.Symbol,
                                Direction = isBuy ? "BUY" : "SELL",
                                EntryPrice = mp.OpenPrice,
                                CurrentPrice = mp.CurrentPrice > 0 ? mp.CurrentPrice : mp.OpenPrice,
                                StopLoss = mp.StopLoss,
                                TakeProfit = mp.TakeProfit,
                                UnrealizedPnl = mp.FloatingProfit
                            });
                        }

                        // 3. Open Journal Trades not yet represented above
                        var allTrades = await db.Trades
                            .Where(t => accIds.Contains(t.TradingAccountId) && t.Status != 0)
                            .OrderByDescending(t => t.CloseTime ?? t.OpenTime)
                            .Take(250)
                            .ToListAsync()
                            .ConfigureAwait(false);

                        var openJournalList = new List<(Trade Trade, GuardianMonitorPositionInput Pos)>();
                        foreach (var ot in allTrades.Where(TradeReconciliationEngine.IsOpenTrade))
                        {
                            bool alreadyListed = inputs.Any(i => string.Equals(i.Symbol, ot.Symbol, StringComparison.OrdinalIgnoreCase));
                            if (!alreadyListed)
                            {
                                var pos = new GuardianMonitorPositionInput
                                {
                                    Source = "Journal",
                                    Symbol = ot.Symbol,
                                    Direction = ot.TradeType == 2 ? "SELL" : "BUY",
                                    EntryPrice = ot.OpenPrice,
                                    CurrentPrice = ot.OpenPrice,
                                    StopLoss = ot.StopLoss,
                                    TakeProfit = ot.TakeProfit,
                                    UnrealizedPnl = 0m
                                };
                                inputs.Add(pos);
                                openJournalList.Add((ot, pos));
                            }
                        }

                        recentClosed = allTrades.Where(TradeReconciliationEngine.IsCompletedTrade).Take(20).ToList();

                        // Fetch read-only market structure per distinct open symbol (or reuse consistent snapshot)
                        var marketMapEarly = precomputedMarketMap != null
                            ? new Dictionary<string, IndependentMarketAnalysisDto>(precomputedMarketMap, StringComparer.OrdinalIgnoreCase)
                            : new Dictionary<string, IndependentMarketAnalysisDto>(StringComparer.OrdinalIgnoreCase);

                        foreach (var sym in inputs.Select(i => i.Symbol).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct())
                        {
                            if (!marketMapEarly.ContainsKey(sym) || marketMapEarly[sym] == null)
                            {
                                marketMapEarly[sym] = await _marketIntel.AnalyzeInstrumentAsync(sym, "M15").ConfigureAwait(false);
                            }
                        }

                        // Enrich open journal & live positions with real live market price & floating PnL from consistent snapshot
                        foreach (var pair in openJournalList)
                        {
                            if (marketMapEarly.TryGetValue(pair.Pos.Symbol, out var mkt) && mkt != null && mkt.HasSufficientData && mkt.CurrentPrice > 0m)
                            {
                                pair.Pos.CurrentPrice = mkt.CurrentPrice;
                                decimal delta = pair.Pos.Direction == "SELL"
                                    ? (pair.Pos.EntryPrice - mkt.CurrentPrice)
                                    : (mkt.CurrentPrice - pair.Pos.EntryPrice);
                                decimal contract = RiskEngine.GetDefaultContractSize(pair.Pos.Symbol);
                                decimal vol = pair.Trade.RemainingVolume.HasValue && pair.Trade.RemainingVolume.Value > 0m
                                    ? pair.Trade.RemainingVolume.Value
                                    : pair.Trade.Volume;
                                pair.Pos.UnrealizedPnl = Math.Round(delta * vol * contract, 2);
                            }
                        }

                        return await MonitorPositionsAsync(inputs, recentClosed, marketMapEarly, dispatchNotifications, callerId).ConfigureAwait(false);
                    }
                }
            }
            catch { }

            return await MonitorPositionsAsync(inputs, recentClosed, precomputedMarketMap ?? new Dictionary<string, IndependentMarketAnalysisDto>(StringComparer.OrdinalIgnoreCase), dispatchNotifications, callerId).ConfigureAwait(false);
        }

        public async Task<GuardianMonitorReportDto> MonitorPositionsAsync(
            IEnumerable<GuardianMonitorPositionInput> openPositions,
            IEnumerable<Trade> recentCompletedTrades = null,
            IDictionary<string, IndependentMarketAnalysisDto> marketAnalysisBySymbol = null,
            bool dispatchNotifications = true,
            int callerId = 0)
        {
            ExecutionGuard.AssertExecutionProhibited();

            var report = new GuardianMonitorReportDto
            {
                IsReadOnly = ExecutionGuard.IsExecutionProhibited,
                MonitoredAtUtc = DateTime.UtcNow
            };

            var openList = (openPositions ?? Enumerable.Empty<GuardianMonitorPositionInput>()).ToList();
            report.OpenTradesMonitored = openList.Count;

            foreach (var pos in openList)
            {
                string dir = (pos.Direction ?? "BUY").Trim().ToUpperInvariant();
                if (dir == "LONG") dir = "BUY";
                if (dir == "SHORT") dir = "SELL";

                IndependentMarketAnalysisDto market = null;
                if (marketAnalysisBySymbol != null && !string.IsNullOrWhiteSpace(pos.Symbol))
                {
                    marketAnalysisBySymbol.TryGetValue(pos.Symbol, out market);
                }

                var alert = EvaluateOpenPosition(pos, dir, market);
                report.OpenTradeAlerts.Add(alert);

                if (alert.StrategyInvalidated || alert.StructureShiftDetected)
                {
                    report.InvalidationAlertsCount++;
                }

                if (dispatchNotifications && (alert.HealthStatus == "INVALIDATION_RISK" || alert.HealthStatus == "CRITICAL" || alert.HealthStatus == "CAUTION"))
                {
                    var prefs = new AlertNotificationPreferences
                    {
                        SoundEnabled = true,
                        BrowserNotification = true
                    };
                    var disp = await _dispatcher.DispatchAlertAsync(
                        alert.AlertId,
                        alert.Symbol,
                        alert.CurrentPrice,
                        string.Join(" | ", alert.Warnings),
                        prefs).ConfigureAwait(false);
                    alert.DispatchedInApp = disp.Deliveries.Any(d => d.Channel == AlertChannel.InApp && d.Status == DeliveryStatus.Delivered);
                    alert.DispatchedBrowserReady = disp.Deliveries.Any(d => d.Channel == AlertChannel.BrowserNotification);

                    if (callerId > 0)
                    {
                        string alertType = alert.StrategyInvalidated
                            ? "SETUP_INVALIDATED"
                            : (alert.StructureShiftDetected
                                ? "STRUCTURE_CHANGE"
                                : (!alert.StopLoss.HasValue || alert.StopLoss.Value <= 0m ? "MISSING_STOP_LOSS" : "RISK_WARNING"));
                        _memoryStore.RecordLiveAlertIfChanged(callerId, new LiveAiAlertEventDto
                        {
                            AlertType = alertType,
                            Severity = alert.HealthStatus == "CRITICAL" ? "CRITICAL" : "WARNING",
                            Symbol = alert.Symbol,
                            Timeframe = market?.Timeframe ?? "M15",
                            TriggerPrice = alert.CurrentPrice,
                            ConditionFingerprint = $"{alert.Symbol}|{dir}|{alert.HealthStatus}|{string.Join(";", alert.Warnings)}",
                            Message = string.Join(" | ", alert.Warnings)
                        });
                    }
                }
            }

            foreach (var t in (recentCompletedTrades ?? Enumerable.Empty<Trade>()).Take(10))
            {
                report.RecentCompletedAudits.Add(AuditCompletedTrade(t));
            }

            if (report.OpenTradeAlerts.Any(a => a.HealthStatus == "CRITICAL")) report.OverallStatus = "DANGER";
            else if (report.OpenTradeAlerts.Any(a => a.HealthStatus == "INVALIDATION_RISK" || a.HealthStatus == "CAUTION")) report.OverallStatus = "CAUTION";
            else report.OverallStatus = "SAFE";

            return report;
        }

        private static GuardianTradeAlertDto EvaluateOpenPosition(
            GuardianMonitorPositionInput pos,
            string dir,
            IndependentMarketAnalysisDto market)
        {
            decimal? currentR = null;
            if (pos.StopLoss.HasValue && pos.StopLoss.Value > 0m && pos.EntryPrice > 0m && pos.CurrentPrice > 0m)
            {
                decimal riskDist = Math.Abs(pos.EntryPrice - pos.StopLoss.Value);
                if (riskDist > 0m)
                {
                    decimal move = dir == "SELL" ? (pos.EntryPrice - pos.CurrentPrice) : (pos.CurrentPrice - pos.EntryPrice);
                    currentR = Math.Round(move / riskDist, 2);
                }
            }

            var alert = new GuardianTradeAlertDto
            {
                AlertId = $"GUARD_{pos.Source}_{pos.Symbol}_{dir}",
                Source = pos.Source,
                Symbol = pos.Symbol,
                Direction = dir,
                EntryPrice = pos.EntryPrice,
                CurrentPrice = pos.CurrentPrice,
                StopLoss = pos.StopLoss,
                TakeProfit = pos.TakeProfit,
                UnrealizedPnl = pos.UnrealizedPnl,
                CurrentRMultiple = currentR,
                InvalidationLevel = pos.StopLoss ?? market?.InvalidationLevel,
                DataSource = market?.DataSource ?? pos.Source,
                MarketTimestampUtc = market?.LatestLtfTimestampUtc,
                HealthStatus = "HEALTHY",
                SuggestedAction = "HOLD"
            };

            if (market != null && market.IsDataStale)
            {
                alert.Warnings.Add($"Market feed stale ({market.LastCandleAgeSeconds / 60}m old) — structure evaluation uses latest closed bar.");
            }

            // 1. Missing Stop Loss / Invalidation level
            if (!pos.StopLoss.HasValue || pos.StopLoss.Value <= 0m)
            {
                alert.Warnings.Add("No Stop Loss attached to open trade record — downside tail risk is unprotected.");
                alert.HealthStatus = "CAUTION";
                alert.SuggestedAction = "TIGHTEN_SL";
            }
            else
            {
                bool slBreached = (dir == "BUY" && pos.CurrentPrice > 0m && pos.CurrentPrice <= pos.StopLoss.Value) ||
                                  (dir == "SELL" && pos.CurrentPrice > 0m && pos.CurrentPrice >= pos.StopLoss.Value);
                if (slBreached)
                {
                    alert.StrategyInvalidated = true;
                    alert.Warnings.Add($"Price ({pos.CurrentPrice:0.####}) has breached strategy invalidation SL ({pos.StopLoss.Value:0.####}).");
                    alert.HealthStatus = "CRITICAL";
                    alert.SuggestedAction = "REVIEW_EXIT";
                }
            }

            // 2. Liquidation proximity check
            if (pos.LiquidationPrice.HasValue && pos.LiquidationPrice.Value > 0m && pos.CurrentPrice > 0m)
            {
                decimal distPct = Math.Abs(pos.CurrentPrice - pos.LiquidationPrice.Value) / pos.CurrentPrice * 100m;
                if (distPct <= 4.0m)
                {
                    alert.Warnings.Add($"Liquidation level ({pos.LiquidationPrice.Value:0.##}) is only {distPct:0.##}% away.");
                    alert.HealthStatus = "CRITICAL";
                    alert.SuggestedAction = "REVIEW_EXIT";
                }
            }

            // 3. SMC Market Structure Shift & Liquidity Exit Risk
            if (market != null && market.HasSufficientData)
            {
                alert.SupportingEvidence.Add($"Market Bias: {market.IndependentMarketBias} | HTF {market.HigherTimeframe}: {market.HigherTimeframeBias}");

                bool oppositeShift = (dir == "BUY" && market.IndependentMarketBias == "BEARISH") ||
                                     (dir == "SELL" && market.IndependentMarketBias == "BULLISH");

                var opposingChoch = market.KeyZones.FirstOrDefault(z =>
                    z.ZoneType == "CHOCH" &&
                    ((dir == "BUY" && z.Direction == "BEARISH") || (dir == "SELL" && z.Direction == "BULLISH")));

                if (oppositeShift || opposingChoch != null)
                {
                    alert.StructureShiftDetected = true;
                    alert.StrategyInvalidated = true;
                    alert.Warnings.Add(opposingChoch != null
                        ? $"Opposing {opposingChoch.Direction} CHoCH detected @ {opposingChoch.Midpoint:0.####} against your {dir} position."
                        : $"Independent market structure shifted {market.IndependentMarketBias} against open {dir} trade.");
                    if (alert.HealthStatus != "CRITICAL") alert.HealthStatus = "INVALIDATION_RISK";
                    alert.SuggestedAction = "REVIEW_EXIT";
                }

                // Liquidity exit risk: opposing BSL for Longs, opposing SSL for Shorts within 0.25%
                var targetPool = market.KeyZones.FirstOrDefault(z =>
                    (dir == "BUY" && z.ZoneType == "BUYSIDELIQUIDITY") ||
                    (dir == "SELL" && z.ZoneType == "SELLSIDELIQUIDITY"));

                if (targetPool != null && pos.CurrentPrice > 0m)
                {
                    decimal distPct = Math.Abs(targetPool.Midpoint - pos.CurrentPrice) / pos.CurrentPrice * 100m;
                    if (distPct <= 0.35m && pos.UnrealizedPnl > 0m)
                    {
                        alert.LiquidityExitRiskDetected = true;
                        alert.Warnings.Add($"Approaching opposing liquidity pool ({targetPool.ZoneType} @ {targetPool.Midpoint:0.####}, {distPct:0.##}% away) — sweep reversal risk.");
                        if (alert.HealthStatus == "HEALTHY") alert.HealthStatus = "CAUTION";
                        if (alert.SuggestedAction == "HOLD") alert.SuggestedAction = "PARTIAL_PROFIT";
                    }
                }
            }

            if (alert.Warnings.Count == 0)
            {
                alert.SupportingEvidence.Add("Structure remains supportive and risk limits are intact.");
            }

            return alert;
        }

        public static CompletedTradeAuditDto AuditCompletedTrade(Trade trade)
        {
            var findings = new List<string>();
            int score = 90;

            if (!trade.StopLoss.HasValue || trade.StopLoss.Value <= 0m)
            {
                findings.Add("Executed without hard Stop Loss.");
                score -= 25;
            }
            if (trade.RMultiple.HasValue && trade.RMultiple.Value <= -1.5m)
            {
                findings.Add($"Loss reached {trade.RMultiple.Value:0.##}R (> 1.5R planned risk).");
                score -= 20;
            }
            if (!string.IsNullOrWhiteSpace(trade.MistakeTags) && !trade.MistakeTags.Equals("DISCIPLINED", StringComparison.OrdinalIgnoreCase))
            {
                findings.Add($"Behavioral tags flagged: {trade.MistakeTags}.");
                score -= 15;
            }
            if (trade.NetProfit > 0m && (!trade.RMultiple.HasValue || trade.RMultiple.Value >= 1.5m))
            {
                findings.Add("Captured target cleanly with disciplined risk profile.");
            }
            if (findings.Count == 0)
            {
                findings.Add("Clean execution aligned with risk rules.");
            }

            return new CompletedTradeAuditDto
            {
                TradeId = trade.TradeId,
                Symbol = trade.Symbol,
                Direction = trade.TradeType == 2 ? "SELL" : "BUY",
                NetProfit = Math.Round(trade.NetProfit, 2),
                RMultiple = trade.RMultiple,
                AdherenceScore = Math.Max(0, Math.Min(100, score)),
                AuditFindings = findings,
                CloseTimeUtc = trade.CloseTime
            };
        }
    }
}
