using System;
using Project;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class ExecutionGuardTests
    {
        [Fact]
        public void IsExecutionProhibited_InvariantIsAlwaysTrue()
        {
            Assert.True(ExecutionGuard.IsExecutionProhibited);
        }

        [Fact]
        public void AssertExecutionProhibited_DoesNotThrow()
        {
            // Should succeed without exception
            var ex = Record.Exception(() => ExecutionGuard.AssertExecutionProhibited());
            Assert.Null(ex);
        }

        [Fact]
        public void ThrowIfExecutionAttempted_AlwaysThrowsNotSupportedException()
        {
            var ex = Assert.Throws<NotSupportedException>(() =>
            {
                ExecutionGuard.ThrowIfExecutionAttempted("PlaceOrder(BUY 1.0 XAUUSD)");
            });

            Assert.Contains("EXECUTION DENIED", ex.Message);
            Assert.Contains("PlaceOrder", ex.Message);
        }
    }
}
