using System;

namespace Project
{
    /// <summary>
    /// Architectural invariant guard enforcing the Zero Live Execution policy.
    /// MyTradeLab is strictly a journaling, analytics, charting, and risk-management application.
    /// Live order routing, automated order execution, and broker order modification are strictly prohibited.
    /// </summary>
    public static class ExecutionGuard
    {
        public const bool IsExecutionProhibited = true;
        public const string PolicyStatement = "MyTradeLab operates strictly in read-only and analytical mode. Live trade execution and broker order routing are prohibited by architecture.";

        /// <summary>
        /// Asserts the invariant that live execution capability is prohibited.
        /// </summary>
        public static void AssertExecutionProhibited()
        {
            if (!IsExecutionProhibited)
            {
                throw new InvalidOperationException("CRITICAL RISK VIOLATION: Execution prohibition invariant has been compromised.");
            }
        }

        /// <summary>
        /// Guards against any attempted broker order execution or order routing action.
        /// </summary>
        public static void ThrowIfExecutionAttempted(string requestedAction)
        {
            throw new NotSupportedException(
                $"EXECUTION DENIED: The action '{requestedAction}' is prohibited. " +
                "MyTradeLab enforces a strict read-only / analytical invariant. No live orders may be placed or routed."
            );
        }
    }
}
