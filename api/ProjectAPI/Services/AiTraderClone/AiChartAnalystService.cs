using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Project;
using Project.AiTraderClone;
using ProjectAPI.Models.MarketData;

namespace ProjectAPI.Services.AiTraderClone
{
    /// <summary>
    /// Module 3: AI Chart Analyst.
    /// Integrates directly with the chart terminal to analyze selected instrument & timeframe,
    /// current + historical candles, HTF/LTF confluence, BOS/CHOCH/FVG/OB/Liquidity Sweeps,
    /// important price levels, and returns the structured Section 5 chart-analysis report.
    /// </summary>
    public class AiChartAnalystService
    {
        private static readonly Lazy<AiChartAnalystService> _instance =
            new Lazy<AiChartAnalystService>(() => new AiChartAnalystService());

        public static AiChartAnalystService Instance => _instance.Value;

        private readonly AiSetupValidatorService _setupValidator;

        public AiChartAnalystService(AiSetupValidatorService setupValidator = null)
        {
            _setupValidator = setupValidator ?? AiSetupValidatorService.Instance;
        }

        public async Task<AiStructuredSetupAnalysisDto> AnalyzeChartTerminalAsync(
            AiChartAnalysisRequest chartRequest,
            int callerId,
            bool isSuperAdmin)
        {
            ExecutionGuard.AssertExecutionProhibited();

            chartRequest = chartRequest ?? new AiChartAnalysisRequest();
            string tf = IndependentMarketIntelligenceService.NormalizeTf(chartRequest.Timeframe);

            var canonical = (chartRequest.RecentCandles ?? new List<CandleBarSimple>())
                .Where(c => c != null && c.Close > 0m && c.High >= c.Low)
                .OrderBy(c => c.Time)
                .Select(c => new CanonicalCandle
                {
                    Symbol = (chartRequest.Symbol ?? "XAUUSD").Trim().ToUpperInvariant(),
                    Timeframe = tf,
                    TimestampUtc = c.Time,
                    Open = c.Open,
                    High = c.High,
                    Low = c.Low,
                    Close = c.Close,
                    Volume = c.Volume ?? 100m,
                    Provenance = DataProvenance.BrokerHistorical,
                    IsCompleted = true
                })
                .ToList();

            var valReq = new SetupValidationRequestDto
            {
                Symbol = chartRequest.Symbol,
                Timeframe = tf,
                TradingAccountId = chartRequest.TradingAccountId,
                AccountBalance = chartRequest.AccountBalance > 0m ? chartRequest.AccountBalance : 10000m,
                RiskPercent = chartRequest.RiskPercent > 0m ? chartRequest.RiskPercent : 1.0m,
                Candles = canonical,
                UseAiNarrative = true
            };

            return await _setupValidator.ValidateAndAnalyzeForCallerAsync(valReq, callerId, isSuperAdmin).ConfigureAwait(false);
        }
    }
}
