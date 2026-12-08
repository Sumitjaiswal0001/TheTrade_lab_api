using System;
using System.Threading.Tasks;
using ProjectAPI.Models.StrategyAstModel;
using ProjectAPI.Services.StrategyArchitect;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class AiStrategyArchitectTests
    {
        [Fact]
        public async Task CompileNaturalLanguageAsync_ValidatesInputAndGeneratesAst()
        {
            var architect = new AiStrategyArchitect();
            string prompt = "Buy XAUUSD when the 15-minute trend is bullish, price retraces to EMA 20, RSI remains above 50 and place stop below the recent swing low and target 2R.";

            var result = await architect.CompileNaturalLanguageAsync(prompt, "XAUUSD", "M15");

            Assert.True(result.IsSuccess);
            Assert.NotNull(result.StrategyAst);
            Assert.Equal("LONG", result.StrategyAst.Direction);
            Assert.Equal("XAUUSD", result.StrategyAst.Symbol);
            Assert.Equal("M15", result.StrategyAst.Timeframe);
            Assert.NotEmpty(result.StrategyAst.EntryConditions);
            Assert.Equal("SWING_LOW", result.StrategyAst.StopLossRule.Type);
            Assert.Equal(2.0m, result.StrategyAst.TakeProfitRule.Value);
        }

        [Fact]
        public async Task CompileNaturalLanguageAsync_RejectsEmptyPrompt()
        {
            var architect = new AiStrategyArchitect();
            var result = await architect.CompileNaturalLanguageAsync("", "XAUUSD", "M15");

            Assert.False(result.IsSuccess);
            Assert.NotEmpty(result.Errors);
            Assert.Contains("Strategy description cannot be empty.", result.Errors[0]);
        }

        [Fact]
        public void ValidateStrategyAst_FailsWhenMissingRequiredFields()
        {
            var architect = new AiStrategyArchitect();
            var invalidAst = new StrategyAst
            {
                Symbol = "",
                Timeframe = "",
                EntryConditions = null
            };

            var result = architect.ValidateStrategyAst(invalidAst);

            Assert.False(result.IsSuccess);
            Assert.Contains(result.Errors, e => e.Contains("Symbol"));
            Assert.Contains(result.Errors, e => e.Contains("Timeframe"));
        }
    }
}
