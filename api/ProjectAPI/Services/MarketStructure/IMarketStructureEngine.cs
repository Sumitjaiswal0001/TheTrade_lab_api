using System.Collections.Generic;
using ProjectAPI.Models.MarketData;
using ProjectAPI.Models.MarketStructure;

namespace ProjectAPI.Services.MarketStructure
{
    public interface IMarketStructureEngine
    {
        MarketStructureAnalysisResult Analyze(
            IEnumerable<CanonicalCandle> candles, 
            string symbol, 
            string timeframe, 
            MarketStructureConfig config = null);

        MultiTimeframeAlignment AlignMultiTimeframe(
            MarketStructureAnalysisResult htfResult, 
            MarketStructureAnalysisResult ltfResult,
            long? evaluationTimestampUtc = null);

        List<SmcEventEvidence> DetectSwings(
            List<CanonicalCandle> candles, 
            MarketStructureConfig config);

        List<SmcEventEvidence> DetectBosAndChoch(
            List<CanonicalCandle> candles, 
            List<SmcEventEvidence> swings, 
            MarketStructureConfig config);

        List<SmcEventEvidence> DetectDisplacements(
            List<CanonicalCandle> candles, 
            MarketStructureConfig config);

        List<SmcEventEvidence> DetectFairValueGaps(
            List<CanonicalCandle> candles, 
            MarketStructureConfig config);

        List<SmcEventEvidence> DetectOrderBlocks(
            List<CanonicalCandle> candles, 
            List<SmcEventEvidence> displacements, 
            List<SmcEventEvidence> breaks, 
            MarketStructureConfig config);

        List<SmcEventEvidence> DetectLiquidityPoolsAndSweeps(
            List<CanonicalCandle> candles, 
            List<SmcEventEvidence> swings, 
            MarketStructureConfig config);

        DealingRangeState ComputeDealingRange(
            List<CanonicalCandle> candles, 
            List<SmcEventEvidence> swings);
    }
}
