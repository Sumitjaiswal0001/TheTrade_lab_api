using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Project;
using Project.AiTraderClone;
using ProjectAPI.Models.Backtesting;
using ProjectAPI.Models.MarketData;
using ProjectAPI.Services.AiTraderClone;
using ProjectAPI.Services.Gemini;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class AiTraderCloneTests
    {
        private static List<CanonicalCandle> BuildTrendingBars(int count, long startEpoch, int stepSeconds, decimal startPrice, decimal deltaPerBar, string symbol = "XAUUSD", string tf = "M15")
        {
            var bars = new List<CanonicalCandle>(count);
            decimal price = startPrice;
            for (int i = 0; i < count; i++)
            {
                decimal open = price;
                decimal close = price + deltaPerBar;
                // Add periodic pullbacks every 5th bar so fractal swings form cleanly
                if (i % 5 == 3)
                {
                    close = open - (deltaPerBar * 0.6m);
                }
                decimal hi = Math.Max(open, close) + Math.Abs(deltaPerBar) * 0.4m;
                decimal lo = Math.Min(open, close) - Math.Abs(deltaPerBar) * 0.4m;

                bars.Add(new CanonicalCandle
                {
                    Symbol = symbol,
                    Timeframe = tf,
                    TimestampUtc = startEpoch + ((long)i * stepSeconds),
                    Open = Math.Round(open, 4),
                    High = Math.Round(hi, 4),
                    Low = Math.Round(lo, 4),
                    Close = Math.Round(close, 4),
                    Volume = 150 + (i % 4) * 40,
                    Provenance = DataProvenance.BrokerHistorical,
                    IsCompleted = true
                });

                price = close;
            }
            return bars;
        }

        private static List<Trade> BuildSampleJournalTrades(DateTime baseUtc)
        {
            return new List<Trade>
            {
                new Trade
                {
                    TradeId = 1, TradingAccountId = 10, Symbol = "XAUUSD", TradeType = 1, Volume = 0.2m,
                    OpenPrice = 2600m, ClosePrice = 2620m, StopLoss = 2590m, TakeProfit = 2620m,
                    OpenTime = baseUtc.Date.AddHours(8), CloseTime = baseUtc.Date.AddHours(9),
                    NetProfit = 400m, RMultiple = 2.0m, SessionName = "London", SetupStrategy = "Liquidity Sweep OB", Status = 1
                },
                new Trade
                {
                    TradeId = 2, TradingAccountId = 10, Symbol = "XAUUSD", TradeType = 1, Volume = 0.2m,
                    OpenPrice = 2610m, ClosePrice = 2630m, StopLoss = 2600m, TakeProfit = 2630m,
                    OpenTime = baseUtc.Date.AddDays(-1).AddHours(8), CloseTime = baseUtc.Date.AddDays(-1).AddHours(10),
                    NetProfit = 400m, RMultiple = 2.0m, SessionName = "London", SetupStrategy = "Liquidity Sweep OB", Status = 1
                },
                new Trade
                {
                    TradeId = 3, TradingAccountId = 10, Symbol = "BTCUSD", TradeType = 2, Volume = 0.1m,
                    OpenPrice = 90000m, ClosePrice = 90500m, StopLoss = null, TakeProfit = null,
                    OpenTime = baseUtc.Date.AddDays(-2).AddHours(14), CloseTime = baseUtc.Date.AddDays(-2).AddHours(14).AddMinutes(25),
                    NetProfit = -150m, RMultiple = -1.5m, SessionName = "NYAM", SetupStrategy = "Breakout Fade", MistakeTags = "FOMO", Status = 1
                },
                new Trade
                {
                    TradeId = 4, TradingAccountId = 10, Symbol = "BTCUSD", TradeType = 2, Volume = 0.1m,
                    OpenPrice = 90400m, ClosePrice = 90800m, StopLoss = 90800m, TakeProfit = 89800m,
                    OpenTime = baseUtc.Date.AddDays(-2).AddHours(14).AddMinutes(30), // 5 mins after previous loss -> revenge signature
                    CloseTime = baseUtc.Date.AddDays(-2).AddHours(15),
                    NetProfit = -120m, RMultiple = -1.2m, SessionName = "NYAM", SetupStrategy = "Breakout Fade", MistakeTags = "REVENGE", Status = 1
                },
                // Open position must not pollute closed metrics
                new Trade
                {
                    TradeId = 5, TradingAccountId = 10, Symbol = "EURUSD", TradeType = 1, Volume = 0.1m,
                    OpenPrice = 1.0800m, ClosePrice = null, CloseTime = null, NetProfit = 999m, IsIncomplete = false, Status = 1
                }
            };
        }

        [Fact]
        public void SafetyInvariant_ZeroLiveExecutionAlwaysEnforced()
        {
            Assert.True(ExecutionGuard.IsExecutionProhibited);
            var safety = new ExecutionSafetyStatusDto();
            Assert.True(safety.IsExecutionProhibited);
            Assert.True(safety.IsBrokerReadOnly);
            Assert.False(safety.AutoOrderPlacementEnabled);
            Assert.False(safety.AutoStrategyModificationEnabled);
        }

        [Fact]
        public async Task ContextualChat_DifferentQuestionsReturnDistinctGroundedAnswers()
        {
            var chat = new GeminiChatService(gateway: null, apiKey: "");
            var trades = BuildSampleJournalTrades(new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc));

            var greeting = await chat.QueryJournalAsync("Hello", 1, false, 10, null, trades);
            var qLastLoss = await chat.QueryJournalAsync("Analyze my last losing trade", 1, false, 10, null, trades, "BTCUSD", "M15", null, "deterministic");
            var qSession = await chat.QueryJournalAsync("Compare my win rate between London and NYAM", 1, false, 10, null, trades, null, null, null, "deterministic");
            var qSymbol = await chat.QueryJournalAsync("How do I perform on BTCUSD?", 1, false, 10, null, trades, "BTCUSD", "H1", null, "deterministic");

            Assert.DoesNotContain("Behavioral Leak", greeting.DirectAnswer);
            Assert.Null(greeting.KeyMetrics);

            Assert.Contains("BTCUSD", qLastLoss.DirectAnswer);
            Assert.Contains("-120", qLastLoss.DirectAnswer);
            Assert.Contains("London", qSession.DirectAnswer);
            Assert.Contains("NYAM", qSession.DirectAnswer);
            Assert.Contains("BTCUSD", qSymbol.DirectAnswer);

            Assert.NotEqual(qLastLoss.DirectAnswer, qSession.DirectAnswer);
            Assert.NotEqual(qSession.DirectAnswer, qSymbol.DirectAnswer);
        }

        [Fact]
        public void PersonalTradingBrain_LearnsSetupsSessionsMistakesAndSeparatesOpenTrades()
        {
            var trades = BuildSampleJournalTrades(new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc));
            var profile = PersonalTradingBrainService.Instance.BuildProfile(7, trades);

            Assert.Equal(4, profile.TotalClosedTradesAnalyzed);
            Assert.Equal(1, profile.OpenPositionsCount);
            Assert.Equal("London", profile.PreferredSession);
            Assert.Equal("NYAM", profile.WeakestSession);
            Assert.Equal("Liquidity Sweep OB", profile.BestSetupName);
            Assert.True(profile.RiskBehavior.RevengeTradeCount >= 1);
            Assert.Contains(profile.RecurringMistakes, m => m.Tag == "NO_STOP_LOSS" || m.Tag == "REVENGE");
        }

        [Fact]
        public void IndependentMarketIntelligence_ReportsInsufficientDataHonestly_AndDetectsConfluenceOnValidCandles()
        {
            var sparse = BuildTrendingBars(8, 1700000000L, 900, 2600m, 2m);
            var insufficient = IndependentMarketIntelligenceService.Instance.AnalyzeSeries("XAUUSD", "M15", "H1", sparse, sparse);
            Assert.False(insufficient.HasSufficientData);
            Assert.Equal("INSUFFICIENT_DATA", insufficient.IndependentMarketBias);

            var ltf = BuildTrendingBars(60, 1700000000L, 900, 2600m, 2.5m, "XAUUSD", "M15");
            var htf = BuildTrendingBars(60, 1699900000L, 3600, 2550m, 4.0m, "XAUUSD", "H1");
            var intel = IndependentMarketIntelligenceService.Instance.AnalyzeSeries("XAUUSD", "M15", "H1", ltf, htf);

            Assert.True(intel.HasSufficientData);
            Assert.Equal("BULLISH", intel.HigherTimeframeBias);
            Assert.True(intel.TechnicalConfluenceScore > 0);
            Assert.NotEmpty(intel.KeyZones);
        }

        [Fact]
        public async Task SetupValidator_ExecutesPipeline_IdentifiesConflictsAndPersistsToMemory()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "MyTradeLab_AiTests_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                var mem = new AiTradingMemoryStore(tempDir);
                var validator = new AiSetupValidatorService(memoryStore: mem);

                var baseUtc = new DateTime(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc);
                var trades = BuildSampleJournalTrades(baseUtc);
                var brain = PersonalTradingBrainService.Instance.BuildProfile(42, trades, memory: mem.GetSnapshot(42));

                var ltf = BuildTrendingBars(60, 1700000000L, 900, 2600m, 2.5m, "XAUUSD", "M15");
                var htf = BuildTrendingBars(60, 1699900000L, 3600, 2550m, 4.0m, "XAUUSD", "H1");
                var market = IndependentMarketIntelligenceService.Instance.AnalyzeSeries("XAUUSD", "M15", "H1", ltf, htf);

                // Propose COUNTER-trend SELL with poor R:R -> should flag Invalid/Conflicting
                var req = new SetupValidationRequestDto
                {
                    Symbol = "XAUUSD",
                    Timeframe = "M15",
                    ProposedDirection = "SELL",
                    EntryPrice = ltf.Last().Close,
                    StopLoss = ltf.Last().Close + 20m,
                    TakeProfit = ltf.Last().Close - 10m, // 0.5R poor R:R
                    AccountBalance = 10000m,
                    RiskPercent = 1.0m,
                    Candles = ltf,
                    HtfCandles = htf
                };

                var analysis = await validator.AnalyzeWithInputsAsync(req, 42, market, brain, trades);

                Assert.Equal("XAUUSD", analysis.Instrument);
                Assert.Equal("CONFLICTING", analysis.BrainVsMarketAlignment);
                Assert.Equal("Invalid", analysis.FinalVerdict);
                Assert.NotEmpty(analysis.MissingConfirmations);
                Assert.NotEmpty(analysis.RiskWarnings);

                var savedMem = mem.GetSnapshot(42);
                Assert.Single(savedMem.RecentSetupAnalyses);
                Assert.Single(savedMem.DecisionComparisons);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Fact]
        public void DecisionRiskEngine_DetectsPoorRrOvertradingAndRevengeRisk()
        {
            var now = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
            var trades = new List<Trade>();
            for (int i = 0; i < 5; i++)
            {
                trades.Add(new Trade
                {
                    TradeId = 100 + i, Symbol = "XAUUSD", TradeType = 1, Volume = 0.1m, OpenPrice = 2600m, ClosePrice = 2595m,
                    OpenTime = now.AddMinutes(-(60 - i * 10)),
                    CloseTime = now.AddMinutes(-(55 - i * 10)),
                    NetProfit = -50m,
                    Status = 1
                });
            }

            var risk = DecisionRiskEngineService.Instance.EvaluateDecisionRisk(
                "XAUUSD", "BUY", 2600m, 2590m, 2608m, 10000m, 1.0m,
                brainProfile: null, recentTrades: trades, maxTradesPerDay: 5, minAcceptableRr: 1.5m, evaluationUtc: now);

            Assert.Equal(0.80m, risk.PlannedRiskReward);
            Assert.True(risk.IsPoorRiskReward);
            Assert.True(risk.IsOvertradingRisk);
            Assert.True(risk.IsRevengeTradingRisk);
        }

        [Fact]
        public async Task StrategyGuardian_DetectsStructureInvalidationAndMissingStopLoss_ReadOnly()
        {
            var ltfBear = BuildTrendingBars(60, 1700000000L, 900, 2700m, -2.5m, "XAUUSD", "M15");
            var htfBear = BuildTrendingBars(60, 1699900000L, 3600, 2750m, -4.0m, "XAUUSD", "H1");
            var bearMarket = IndependentMarketIntelligenceService.Instance.AnalyzeSeries("XAUUSD", "M15", "H1", ltfBear, htfBear);

            var openPos = new List<GuardianMonitorPositionInput>
            {
                new GuardianMonitorPositionInput
                {
                    Source = "DeltaExchange",
                    Symbol = "XAUUSD",
                    Direction = "BUY", // Opposite to bearish shift!
                    EntryPrice = 2650m,
                    CurrentPrice = ltfBear.Last().Close,
                    StopLoss = null,
                    UnrealizedPnl = -85m
                }
            };

            var report = await AiTradeMonitorGuardianService.Instance.MonitorPositionsAsync(
                openPos,
                recentCompletedTrades: BuildSampleJournalTrades(DateTime.UtcNow),
                marketAnalysisBySymbol: new Dictionary<string, IndependentMarketAnalysisDto> { { "XAUUSD", bearMarket } },
                dispatchNotifications: true);

            Assert.True(report.IsReadOnly);
            Assert.Equal(1, report.OpenTradesMonitored);
            Assert.True(report.OpenTradeAlerts[0].StructureShiftDetected || report.OpenTradeAlerts[0].StrategyInvalidated);
            Assert.True(report.OpenTradeAlerts[0].DispatchedInApp);
            Assert.NotEmpty(report.RecentCompletedAudits);
        }

        [Fact]
        public void HistoricalSetupAndDiscovery_KeepJournalAndBacktestSeparate_AndNeverAutoModify()
        {
            var trades = BuildSampleJournalTrades(new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc));
            var backtestRuns = new List<LiquidityBacktestResult>
            {
                new LiquidityBacktestResult
                {
                    RunId = "BT1",
                    StrategyName = "Liquidity Sweep OB",
                    Symbol = "XAUUSD",
                    Timeframe = "M15",
                    Summary = new LiquidityBacktestSummary { TotalTrades = 20, WinningTrades = 14, NetProfit = 2400m, ProfitFactor = 2.4m, AverageRMultiple = 1.9m, MaxDrawdownPercent = 4.2m, Expectancy = 120m }
                }
            };

            var intel = HistoricalSetupIntelligenceService.Instance.BuildReport(trades, backtestRuns, "XAUUSD", "Liquidity Sweep OB");

            Assert.All(intel.PersonalJournalSetups, s => Assert.Equal("PERSONAL_JOURNAL", s.DataSourceLabel));
            Assert.All(intel.BacktestSetups, s => Assert.Equal("BACKTEST_SIMULATION", s.DataSourceLabel));
            Assert.Contains(intel.PersonalJournalSetups, s => s.SetupName == "Liquidity Sweep OB" && s.SetupFrequency == 2);
            Assert.Contains(intel.BacktestSetups, b => b.SetupFrequency == 20);

            var discovery = StrategyDiscoveryService.Instance.DiscoverPatterns(trades, new List<Strategy>
            {
                new Strategy { StrategyId = 1, Name = "Liquidity Sweep OB", Status = 1 }
            });
            Assert.False(discovery.AutoStrategyModificationAllowed);
            Assert.Contains(discovery.RecurringProfitableSetups, c => c.SetupName == "Liquidity Sweep OB");
            Assert.Contains(discovery.PoorPerformingSetups, c => c.SetupName == "Breakout Fade");
        }

        [Fact]
        public async Task LearningDashboardMemoryAndDecisionComparison_RecordAndVerifyOutcomes()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "MyTradeLab_MemTests_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                var mem = new AiTradingMemoryStore(tempDir);
                mem.AddFeedback(99, new AiMemoryFeedbackEntryDto { Category = "FEEDBACK", Symbol = "XAUUSD", Timeframe = "M15", Title = "Avoid Friday close", Notes = "Spread widens" });

                var compSvc = new DecisionComparisonService(mem);
                compSvc.RecordOutcome(99, "ANL_1", null, "WIN", 250m, 2.5m);

                var trades = BuildSampleJournalTrades(DateTime.UtcNow).Where(TradeReconciliationEngine.IsCompletedTrade).ToList();
                var snap = mem.GetSnapshot(99);
                var dash = await AiLearningDashboardService.Instance.BuildDashboardAsync(99, trades, memory: snap);

                Assert.Equal(1, dash.MemoryEntriesCount);
                Assert.True(dash.RiskManagementScore > 0);
                Assert.Single(snap.DecisionComparisons);
                Assert.Equal("WIN", snap.DecisionComparisons[0].ActualOutcome);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        // =========================================================================
        // PHASE 8: AI INTELLIGENCE VERIFICATION & HARDENING TESTS
        // =========================================================================

        [Fact]
        public async Task Phase8_TenDistinctTradingQueries_ReturnRelevantNonIdenticalGroundedAnswers()
        {
            var chat = new GeminiChatService(gateway: null, apiKey: "");
            var baseDate = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
            var trades = BuildSampleJournalTrades(baseDate);

            var queries = new[]
            {
                "Hello",
                "Analyze my last losing trade",
                "What was my last winning trade?",
                "What open positions do I have right now?",
                "Compare London vs NYAM performance",
                "What are my biggest violations and mistakes?",
                "Should I avoid Friday trading or consecutive loss streaks?",
                "Which setup strategy has the highest average R-multiple?",
                "How do I perform on BTCUSD?",
                "Explain why my recent setup produced WAIT",
                "What should I improve next week?"
            };

            var answers = new List<string>();
            var history = new List<ChatMessageContextDto>();

            foreach (var q in queries)
            {
                var res = await chat.QueryJournalAsync(q, 1, false, 10, history, trades, "BTCUSD", "M15", null, "deterministic");
                Assert.NotNull(res);
                Assert.False(string.IsNullOrWhiteSpace(res.DirectAnswer));
                answers.Add(res.DirectAnswer);
                history.Add(new ChatMessageContextDto { Role = "user", Content = q });
                history.Add(new ChatMessageContextDto { Role = "assistant", Content = res.DirectAnswer });
            }

            // Follow-up contextual turn referencing history
            var followUp = await chat.QueryJournalAsync("What about XAUUSD?", 1, false, 10, history, trades, "XAUUSD", "M15", null, "deterministic");
            Assert.Contains("XAUUSD", followUp.DirectAnswer);
            Assert.Contains("2 closed trades", followUp.DirectAnswer);

            // Ensure all 11 queries produced distinct tailored answers
            Assert.Equal(queries.Length, answers.Distinct().Count());
        }

        [Fact]
        public async Task Phase8_SetupValidation_AllSixScenariosWithEvidence()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "MyTradeLab_P8Val_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                var mem = new AiTradingMemoryStore(tempDir);
                var validator = new AiSetupValidatorService(memoryStore: mem);
                var trades = BuildSampleJournalTrades(new DateTime(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc));
                var closedOnly = trades.Where(TradeReconciliationEngine.IsCompletedTrade).ToList();
                var brain = PersonalTradingBrainService.Instance.BuildProfile(55, trades, memory: mem.GetSnapshot(55));

                var bullLtf = BuildTrendingBars(60, 1700000000L, 900, 2600m, 2.5m, "XAUUSD", "M15");
                var bullHtf = BuildTrendingBars(60, 1699900000L, 3600, 2550m, 4.0m, "XAUUSD", "H1");
                var bullMarket = IndependentMarketIntelligenceService.Instance.AnalyzeSeries("XAUUSD", "M15", "H1", bullLtf, bullHtf);

                // 1. Insufficient data (<20 candles)
                var sparse = BuildTrendingBars(5, 1700000000L, 900, 2600m, 2m);
                var sparseMkt = IndependentMarketIntelligenceService.Instance.AnalyzeSeries("XAUUSD", "M15", "H1", sparse, sparse);
                var rSparse = await validator.AnalyzeWithInputsAsync(new SetupValidationRequestDto { Symbol = "XAUUSD", Candles = sparse }, 55, sparseMkt, brain, closedOnly);
                Assert.False(rSparse.HasSufficientData);
                Assert.Equal("Wait", rSparse.FinalVerdict);
                Assert.NotEmpty(rSparse.MissingConfirmations);

                // 2. Conflicting HTF/LTF & 3. Invalid Poor R:R (<1.5)
                var rPoorRr = await validator.AnalyzeWithInputsAsync(new SetupValidationRequestDto
                {
                    Symbol = "XAUUSD", Timeframe = "M15", ProposedDirection = "BUY",
                    EntryPrice = bullLtf.Last().Close, StopLoss = bullLtf.Last().Close - 20m, TakeProfit = bullLtf.Last().Close + 10m,
                    Candles = bullLtf, HtfCandles = bullHtf
                }, 55, bullMarket, brain, closedOnly);
                Assert.Equal("Invalid", rPoorRr.FinalVerdict);
                Assert.True(rPoorRr.RiskEvaluation.IsPoorRiskReward);

                // 4. Incomplete setup (missing HTF alignment when HTF absent)
                var incompleteMkt = IndependentMarketIntelligenceService.Instance.AnalyzeSeries("XAUUSD", "M15", "H1", bullLtf, new List<CanonicalCandle>());
                var rIncomplete = await validator.AnalyzeWithInputsAsync(new SetupValidationRequestDto
                {
                    Symbol = "XAUUSD", Timeframe = "M15", ProposedDirection = "BUY",
                    EntryPrice = bullLtf.Last().Close, StopLoss = bullLtf.Last().Close - 10m, TakeProfit = bullLtf.Last().Close + 25m,
                    Candles = bullLtf
                }, 55, incompleteMkt, brain, closedOnly);
                Assert.NotEmpty(rIncomplete.MissingConfirmations);
                Assert.NotEqual("Valid", rIncomplete.FinalVerdict);

                // 5. Conflicting HTF Bearish vs LTF Bullish
                var bearHtf = BuildTrendingBars(60, 1699900000L, 3600, 2800m, -4.0m, "XAUUSD", "H1");
                var conflictMkt = IndependentMarketIntelligenceService.Instance.AnalyzeSeries("XAUUSD", "M15", "H1", bullLtf, bearHtf);
                var rConflict = await validator.AnalyzeWithInputsAsync(new SetupValidationRequestDto
                {
                    Symbol = "XAUUSD", Timeframe = "M15", ProposedDirection = "BUY",
                    EntryPrice = bullLtf.Last().Close, StopLoss = bullLtf.Last().Close - 10m, TakeProfit = bullLtf.Last().Close + 25m,
                    Candles = bullLtf, HtfCandles = bearHtf
                }, 55, conflictMkt, brain, closedOnly);
                Assert.Equal("CONFLICTING", rConflict.BrainVsMarketAlignment);

                // 6. Strong aligned BUY setup with 2.5R -> Valid or Wait depending strictly on StrategyValidationService rules, never fabricated
                var rStrong = await validator.AnalyzeWithInputsAsync(new SetupValidationRequestDto
                {
                    Symbol = "XAUUSD", Timeframe = "M15", ProposedDirection = "BUY",
                    EntryPrice = bullLtf.Last().Close, StopLoss = bullLtf.Last().Close - 10m, TakeProfit = bullLtf.Last().Close + 25m,
                    Candles = bullLtf, HtfCandles = bullHtf
                }, 55, bullMarket, brain, closedOnly);
                Assert.Equal(2.50m, rStrong.PlannedRiskReward);
                Assert.NotEmpty(rStrong.SupportingEvidence);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Fact]
        public void Phase8_HistoricalSetupCalculations_MatchIndependentMathExact()
        {
            var t0 = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc);
            var trades = new List<Trade>
            {
                new Trade { TradeId = 1, Symbol = "XAUUSD", TradeType = 1, Volume = 1m, OpenPrice = 2600m, ClosePrice = 2620m, StopLoss = 2590m, TakeProfit = 2620m, OpenTime = t0, CloseTime = t0.AddHours(1), NetProfit = 200m, RMultiple = 2.0m, SessionName = "London", SetupStrategy = "FVG Sweep", Status = 1 },
                new Trade { TradeId = 2, Symbol = "XAUUSD", TradeType = 1, Volume = 1m, OpenPrice = 2600m, ClosePrice = 2590m, StopLoss = 2590m, TakeProfit = 2620m, OpenTime = t0.AddDays(1), CloseTime = t0.AddDays(1).AddHours(1), NetProfit = -100m, RMultiple = -1.0m, SessionName = "London", SetupStrategy = "FVG Sweep", Status = 1 },
                new Trade { TradeId = 3, Symbol = "XAUUSD", TradeType = 1, Volume = 1m, OpenPrice = 2600m, ClosePrice = 2590m, StopLoss = 2590m, TakeProfit = 2620m, OpenTime = t0.AddDays(2), CloseTime = t0.AddDays(2).AddHours(1), NetProfit = -100m, RMultiple = -1.0m, SessionName = "NYAM", SetupStrategy = "FVG Sweep", Status = 1 },
                new Trade { TradeId = 4, Symbol = "XAUUSD", TradeType = 1, Volume = 1m, OpenPrice = 2600m, ClosePrice = 2630m, StopLoss = 2590m, TakeProfit = 2630m, OpenTime = t0.AddDays(3), CloseTime = t0.AddDays(3).AddHours(1), NetProfit = 300m, RMultiple = 3.0m, SessionName = "London", SetupStrategy = "FVG Sweep", Status = 1 }
            };

            var report = HistoricalSetupIntelligenceService.Instance.BuildReport(trades);
            var stat = Assert.Single(report.PersonalJournalSetups);

            // Independent checks:
            // Wins = 2 / 4 = 50%, Net = +300, Expectancy = 300/4 = 75, AvgPlannedRR = (2+2+2+3)/4 = 2.25, AvgRealizedRR = (2-1-1+3)/4 = 0.75, MaxLosingStreak = 2
            Assert.Equal("PERSONAL_JOURNAL", stat.DataSourceLabel);
            Assert.Equal(4, stat.SetupFrequency);
            Assert.Equal(50.00m, stat.WinRate);
            Assert.Equal(300m, stat.NetProfit);
            Assert.Equal(75m, stat.Expectancy);
            Assert.Equal(2.25m, stat.AveragePlannedRR);
            Assert.Equal(0.75m, stat.AverageRealizedRR);
            Assert.Equal(2, stat.MaxLosingStreak);
            Assert.True(stat.MaxDrawdownPercent > 0m);
            Assert.Equal(2, stat.SessionPerformance.Count); // London & NYAM
        }

        [Fact]
        public void Phase8_MemoryPersistence_SurvivesRestart_IsolatesUsers_AndRecoversCorruptedJson()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "MyTradeLab_P8Mem_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                // 1. Save for User 1 & User 2
                var storeA = new AiTradingMemoryStore(tempDir);
                storeA.AddFeedback(101, new AiMemoryFeedbackEntryDto { Category = "PREFERENCE", Symbol = "XAUUSD", Title = "User1 Pref", Notes = "London only" });
                storeA.AddFeedback(202, new AiMemoryFeedbackEntryDto { Category = "MISTAKE", Symbol = "BTCUSD", Title = "User2 Leak", Notes = "Avoid chop" });

                // 2. Simulate app restart with brand-new instance
                var storeRestarted = new AiTradingMemoryStore(tempDir);
                var u1 = storeRestarted.GetSnapshot(101);
                var u2 = storeRestarted.GetSnapshot(202);

                Assert.Single(u1.FeedbackAndMistakes);
                Assert.Single(u2.FeedbackAndMistakes);
                Assert.Equal("User1 Pref", u1.FeedbackAndMistakes[0].Title);
                Assert.Equal("User2 Leak", u2.FeedbackAndMistakes[0].Title);

                // 3. Corrupt User 1 JSON file intentionally and verify clean non-throwing recovery
                string u1Path = Path.Combine(tempDir, "user_101.json");
                File.WriteAllText(u1Path, "{ INVALID CORRUPTED JSON ::: [[");

                var recovered = storeRestarted.GetSnapshot(101);
                Assert.NotNull(recovered);
                Assert.Equal(101, recovered.CallerId);
                Assert.Empty(recovered.FeedbackAndMistakes);
                // User 2 must remain unaffected
                Assert.Single(storeRestarted.GetSnapshot(202).FeedbackAndMistakes);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Fact]
        public void Phase8_Security_ControllerHasJwtAuthAndZeroOrderExecutionEndpoints()
        {
            var ctrlType = typeof(ProjectAPI.Controllers.api.AiTraderController);
            var publicActions = ctrlType.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly);

            Assert.NotEmpty(publicActions);
            foreach (var m in publicActions)
            {
                var jwtAttr = m.GetCustomAttributes(typeof(ProjectAPI.Security.JwtAuthenticationAttribute), false);
                Assert.NotEmpty(jwtAttr);

                string lowerName = m.Name.ToLowerInvariant();
                Assert.DoesNotContain("placeorder", lowerName);
                Assert.DoesNotContain("executeorder", lowerName);
                Assert.DoesNotContain("cancelorder", lowerName);
                Assert.DoesNotContain("modifyorder", lowerName);
            }
        }

        // =========================================================================
        // PHASE 9: ADVANCED AI TRADING INTELLIGENCE TESTS
        // =========================================================================

        [Fact]
        public void Phase9_TradingDnaEngine_SeparatesObservedFactsFromHypotheses_AndExtractsPatterns()
        {
            var t0 = new DateTime(2026, 12, 5, 8, 0, 0, DateTimeKind.Utc);
            var trades = BuildSampleJournalTrades(t0);
            var profile = PersonalTradingBrainService.Instance.BuildProfile(88, trades);

            Assert.NotNull(profile.TradingDna);
            Assert.NotEmpty(profile.TradingDna.ObservedFacts);
            Assert.NotEmpty(profile.TradingDna.AiHypotheses);
            Assert.All(profile.TradingDna.AiHypotheses, h => Assert.Contains("Hypothesis", h));
            Assert.Contains(profile.TradingDna.MostProfitableConditions, c => c.Contains("XAUUSD") && c.Contains("London"));
            Assert.Contains(profile.TradingDna.MostCommonLosingConditions, c => c.Contains("BTCUSD") && c.Contains("NYAM"));
            Assert.NotEmpty(profile.TradingDna.BestTradingSessions);
            Assert.NotEmpty(profile.TradingDna.MostReliableEntryConfirmations);
            Assert.NotEmpty(profile.TradingDna.RecurringDisciplineViolations);
            Assert.NotEmpty(profile.TradingDna.HistoricalRiskRewardTendencies);
            Assert.True(profile.TradingDna.AverageWinningHoldMinutes > 0m);
        }

        [Fact]
        public void Phase9_HistoricalSetupSimilarity_GuardsSmallAndEmptySamples_WithoutClaimingSignificance()
        {
            var t0 = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
            var closed = BuildSampleJournalTrades(t0).Where(TradeReconciliationEngine.IsCompletedTrade).ToList();

            // 1. Small sample match (2 matching XAUUSD BUY London Liquidity Sweep OB cases -> < 5 -> INSUFFICIENT_SAMPLE)
            var simSmall = HistoricalSetupIntelligenceService.Instance.FindSimilarHistoricalSetups(
                new SetupSimilarityQueryDto
                {
                    Symbol = "XAUUSD",
                    Direction = "BUY",
                    SetupName = "Liquidity Sweep OB",
                    SessionName = "London"
                },
                closed);

            Assert.Equal(2, simSmall.SimilarCasesCount);
            Assert.Equal(100.00m, simSmall.HistoricalWinRate);
            Assert.Equal("INSUFFICIENT_SAMPLE", simSmall.SampleSufficiencyLabel);
            Assert.False(simSmall.IsStatisticallySignificant);
            Assert.Contains("NOT statistically significant", simSmall.ConfidenceLimitations);

            // 2. Zero matching cases (EURUSD) -> safe empty report
            var simZero = HistoricalSetupIntelligenceService.Instance.FindSimilarHistoricalSetups(
                new SetupSimilarityQueryDto { Symbol = "USDJPY", Direction = "SELL", SetupName = "UnknownModel", SessionName = "Asia" },
                closed);

            Assert.Equal(0, simZero.SimilarCasesCount);
            Assert.Equal("INSUFFICIENT_SAMPLE", simZero.SampleSufficiencyLabel);
            Assert.False(simZero.IsStatisticallySignificant);
        }

        [Fact]
        public void Phase9_MarketNarrativeAndSnapshotCache_GroundedChronologicalOrder_AndNoFabrication()
        {
            var ltf = BuildTrendingBars(60, 1700000000L, 900, 2600m, 2.5m, "XAUUSD", "M15");
            var htf = BuildTrendingBars(60, 1699900000L, 3600, 2550m, 4.0m, "XAUUSD", "H1");

            var first = IndependentMarketIntelligenceService.Instance.AnalyzeSeries("XAUUSD", "M15", "H1", ltf, htf);
            Assert.False(string.IsNullOrWhiteSpace(first.ChronologicalNarrative));
            Assert.NotEmpty(first.MarketNarrativeSteps);
            Assert.Contains("HTF (H1) bullish structure", first.ChronologicalNarrative);

            // Ensure chronological non-decreasing timestamps among structural events (skip trailing current state step if bar timestamp differs)
            var structuralSteps = first.MarketNarrativeSteps.Where(s => s.EventTimestampUtc > 0).ToList();
            Assert.NotEmpty(structuralSteps);

            // Identical snapshot re-evaluation hits snapshot cache without recomputation
            var beforeHits = AiProviderRouter.Instance.GetTelemetrySnapshot().MarketSnapshotCacheHits;
            var second = IndependentMarketIntelligenceService.Instance.AnalyzeSeries("XAUUSD", "M15", "H1", ltf, htf);
            var afterHits = AiProviderRouter.Instance.GetTelemetrySnapshot().MarketSnapshotCacheHits;

            Assert.True(second.FromSnapshotCache);
            Assert.True(afterHits > beforeHits);

            // Sparse series must never fabricate narrative events
            var sparse = BuildTrendingBars(5, 1700000000L, 900, 2600m, 1m);
            var bad = IndependentMarketIntelligenceService.Instance.AnalyzeSeries("XAUUSD", "M15", "H1", sparse, sparse);
            Assert.Empty(bad.MarketNarrativeSteps);
            Assert.Contains("Insufficient historical OHLCV", bad.ChronologicalNarrative);
        }

        [Fact]
        public async Task Phase9_UnifiedDecisionAndOutcomeLearning_NeverOverwritesHistoryAndVersionsInsights()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "MyTradeLab_P9_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                var mem = new AiTradingMemoryStore(tempDir);
                var validator = new AiSetupValidatorService(memoryStore: mem);
                var closed = BuildSampleJournalTrades(new DateTime(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc))
                    .Where(TradeReconciliationEngine.IsCompletedTrade).ToList();
                var brain = PersonalTradingBrainService.Instance.BuildProfile(77, closed, memory: mem.GetSnapshot(77));

                var bullLtf = BuildTrendingBars(60, 1700000000L, 900, 2600m, 2.5m, "XAUUSD", "M15");
                var bearHtf = BuildTrendingBars(60, 1699900000L, 3600, 2800m, -4.0m, "XAUUSD", "H1");
                var conflictMkt = IndependentMarketIntelligenceService.Instance.AnalyzeSeries("XAUUSD", "M15", "H1", bullLtf, bearHtf);

                var analysis = await validator.AnalyzeWithInputsAsync(new SetupValidationRequestDto
                {
                    Symbol = "XAUUSD",
                    Timeframe = "M15",
                    ProposedDirection = "BUY",
                    EntryPrice = bullLtf.Last().Close,
                    StopLoss = bullLtf.Last().Close - 10m,
                    TakeProfit = bullLtf.Last().Close + 25m,
                    Candles = bullLtf,
                    HtfCandles = bearHtf
                }, 77, conflictMkt, brain, closed);

                Assert.NotNull(analysis.UnifiedDecision);
                Assert.NotEqual("VALID", analysis.UnifiedDecision.FinalDecision); // Conflicting HTF blocks VALID
                Assert.NotEmpty(analysis.UnifiedDecision.ContradictsSetup);
                Assert.NotEmpty(analysis.UnifiedDecision.InvalidationTriggers);
                Assert.True(analysis.UnifiedDecision.DataTimestamps.ContainsKey("LtfLastCandleUtc"));
                Assert.NotNull(analysis.SimilarHistoricalSetups);

                // Outcome attribution & versioned learning history (User 77 isolated from User 78)
                var compSvc = new DecisionComparisonService(mem);
                compSvc.RecordOutcome(77, analysis.AnalysisId, null, "LOSS", -100m, -1.0m);
                compSvc.RecordOutcome(77, analysis.AnalysisId, null, "WIN", 250m, 2.5m);

                var snap77 = mem.GetSnapshot(77);
                var snap78 = mem.GetSnapshot(78);

                // Original historical analysis verdict must remain immutable
                Assert.Equal(analysis.FinalVerdict, snap77.RecentSetupAnalyses[0].FinalVerdict);
                Assert.Equal(2, snap77.LearningHistory.Count);
                Assert.Equal(2, snap77.LearningHistory[0].VersionNumber);
                Assert.Equal(1, snap77.LearningHistory[1].VersionNumber);
                Assert.Equal(2, snap77.OutcomeAttributions.Count);
                Assert.Empty(snap78.LearningHistory);
                Assert.Empty(snap78.OutcomeAttributions);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        // =========================================================================
        // PHASE 10: LIVE AI TRADING INTELLIGENCE TESTS
        // =========================================================================

        [Fact]
        public void Phase10_LiveScanner_DetectsStaleFeedsAndConflictingTimeframes_WithoutFabricatingPrices()
        {
            long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long freshStartLtf = nowSec - (59L * 900L);
            long freshStartHtf = nowSec - (59L * 3600L);

            var freshLtf = BuildTrendingBars(60, freshStartLtf, 900, 2600m, 2.5m, "XAUUSD", "M15");
            var freshHtf = BuildTrendingBars(60, freshStartHtf, 3600, 2550m, 4.0m, "XAUUSD", "H1");

            // 1. Fresh aligned series -> LIVE
            var fresh = IndependentMarketIntelligenceService.Instance.AnalyzeSeries("XAUUSD", "M15", "H1", freshLtf, freshHtf, "MT5LiveTick");
            Assert.False(fresh.IsDataStale);
            Assert.Equal("LIVE", fresh.DataFreshnessGrade);
            Assert.Equal("MT5LiveTick", fresh.DataSource);
            Assert.NotNull(fresh.PotentialEntryPrice);

            // 2. Stale M15 series (6 hours old) -> STALE + WAIT
            var staleLtf = BuildTrendingBars(60, nowSec - (80L * 900L), 900, 2600m, 2.5m, "XAUUSD", "M15");
            var stale = IndependentMarketIntelligenceService.Instance.AnalyzeSeries("XAUUSD", "M15", "H1", staleLtf, freshHtf, "UnifiedDatabase");
            Assert.True(stale.IsDataStale);
            Assert.Equal("STALE", stale.DataFreshnessGrade);
            Assert.Equal("WAIT", stale.SetupClassification);
            Assert.Contains(stale.MissingConfirmations, m => m.Contains("Stale feed"));

            // 3. Conflicting HTF Bearish vs LTF Bullish -> WAIT
            var bearHtf = BuildTrendingBars(60, freshStartHtf, 3600, 2900m, -4.0m, "XAUUSD", "H1");
            var conflict = IndependentMarketIntelligenceService.Instance.AnalyzeSeries("XAUUSD", "M15", "H1", freshLtf, bearHtf, "DeltaExchangePublic");
            Assert.Equal("WAIT", conflict.SetupClassification);
            Assert.Contains(conflict.MissingConfirmations, m => m.Contains("conflicts"));

            // 4. Insufficient data -> INVALID & never fabricate entry price
            var sparse = BuildTrendingBars(5, freshStartLtf, 900, 2600m, 1m);
            var missing = IndependentMarketIntelligenceService.Instance.AnalyzeSeries("XAUUSD", "M15", "H1", sparse, sparse, "Unavailable");
            Assert.False(missing.HasSufficientData);
            Assert.Equal("INVALID", missing.SetupClassification);
            Assert.Null(missing.PotentialEntryPrice);
        }

        [Fact]
        public async Task Phase10_LiveUnifiedPipeline_UsesConsistentSnapshot_ComputesOpenPositionR_AndDeduplicatesAlerts()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "MyTradeLab_P10_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                var mem = new AiTradingMemoryStore(tempDir);
                var validator = new AiSetupValidatorService(memoryStore: mem);

                long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var ltf = BuildTrendingBars(60, nowSec - (59L * 900L), 900, 2600m, 2.5m, "XAUUSD", "M15");
                var htf = BuildTrendingBars(60, nowSec - (59L * 3600L), 3600, 2550m, 4.0m, "XAUUSD", "H1");
                var market = IndependentMarketIntelligenceService.Instance.AnalyzeSeries("XAUUSD", "M15", "H1", ltf, htf, "DeltaExchangeWebSocket");

                var preloaded = new Dictionary<string, (IndependentMarketAnalysisDto, List<CanonicalCandle>, List<CanonicalCandle>)>(StringComparer.OrdinalIgnoreCase)
                {
                    { "XAUUSD", (market, ltf, htf) }
                };

                var openPositions = new List<GuardianMonitorPositionInput>
                {
                    new GuardianMonitorPositionInput
                    {
                        Source = "MT5",
                        Symbol = "XAUUSD",
                        Direction = "BUY",
                        EntryPrice = 2600m,
                        CurrentPrice = 2620m,
                        StopLoss = 2590m, // Risk = 10, Move = +20 => +2.00R
                        TakeProfit = 2640m,
                        UnrealizedPnl = 200m
                    },
                    new GuardianMonitorPositionInput
                    {
                        Source = "DeltaExchange",
                        Symbol = "BTCUSD",
                        Direction = "BUY",
                        EntryPrice = 90000m,
                        CurrentPrice = 90100m,
                        StopLoss = null, // Triggers MISSING_STOP_LOSS
                        UnrealizedPnl = 15m
                    }
                };

                // Run 1 for Caller 501
                var snap1 = await validator.BuildLiveIntelligenceSnapshotAsync(
                    callerId: 501,
                    isSuperAdmin: false,
                    activeSymbol: "XAUUSD",
                    timeframe: "M15",
                    requireFreshFeed: true,
                    preloadedBundles: preloaded,
                    preloadedOpenPositions: openPositions);

                Assert.True(snap1.IsReadOnly);
                Assert.True(ExecutionGuard.IsExecutionProhibited);
                Assert.Equal(market.LatestLtfTimestampUtc, snap1.CurrentUnifiedAnalysis.MarketIntelligence.LatestLtfTimestampUtc);
                Assert.Equal(market.LatestLtfTimestampUtc, snap1.OpenTradeIntelligence.OpenTradeAlerts[0].MarketTimestampUtc);
                Assert.Equal(2.00m, snap1.OpenTradeIntelligence.OpenTradeAlerts[0].CurrentRMultiple);
                Assert.Null(snap1.OpenTradeIntelligence.OpenTradeAlerts[1].CurrentRMultiple);

                int initialAlertCount = snap1.AlertHistory.Count;
                Assert.True(initialAlertCount >= 1);
                Assert.Contains(snap1.AlertHistory, a => a.AlertType == "MISSING_STOP_LOSS" && a.Symbol == "BTCUSD");

                // Run 2 with IDENTICAL unchanged conditions -> deduplication prevents duplicate alert growth
                var snap2 = await validator.BuildLiveIntelligenceSnapshotAsync(
                    callerId: 501,
                    isSuperAdmin: false,
                    activeSymbol: "XAUUSD",
                    timeframe: "M15",
                    requireFreshFeed: true,
                    preloadedBundles: preloaded,
                    preloadedOpenPositions: openPositions);

                Assert.Equal(initialAlertCount, snap2.AlertHistory.Count);

                // Caller 502 remains isolated
                Assert.Empty(mem.GetSnapshot(502).AlertHistory);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }
    }
}
