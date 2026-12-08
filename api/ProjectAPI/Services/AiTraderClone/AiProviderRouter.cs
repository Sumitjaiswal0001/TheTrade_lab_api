using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Project;
using Project.AiTraderClone;
using ProjectAPI.Services.Gemini;

namespace ProjectAPI.Services.AiTraderClone
{
    /// <summary>
    /// Provider-independent abstraction for interpreting deterministic trading calculations.
    /// Deterministic math (P&L, R:R, indicators, SMC structure, historical stats) is ALWAYS
    /// computed in C# first; providers strictly interpret and explain verified metrics.
    /// </summary>
    public interface IAiInterpreterProvider
    {
        string ProviderName { get; }
        bool IsAvailable { get; }
        Task<(bool Success, string ResponseText, string ModelUsed, string ErrorMessage)> GenerateInterpretationAsync(
            string systemInstruction,
            string groundedFactsPrompt,
            int callerId,
            int? accountScopeId = null,
            double temperature = 0.2,
            bool skipCache = false,
            TimeSpan? cacheDuration = null);
    }

    public class GeminiInterpreterProvider : IAiInterpreterProvider
    {
        private readonly IAiGateway _gateway;

        public GeminiInterpreterProvider(IAiGateway gateway = null)
        {
            _gateway = gateway ?? GeminiAiGateway.Instance;
        }

        public string ProviderName => "GoogleGemini";

        public bool IsAvailable
        {
            get
            {
                string key = Project.Security.SecretConfigurationResolver.GetSecret("GEMINI_API_KEY", "GeminiApiKey");
                return !string.IsNullOrWhiteSpace(key);
            }
        }

        public async Task<(bool Success, string ResponseText, string ModelUsed, string ErrorMessage)> GenerateInterpretationAsync(
            string systemInstruction,
            string groundedFactsPrompt,
            int callerId,
            int? accountScopeId = null,
            double temperature = 0.2,
            bool skipCache = false,
            TimeSpan? cacheDuration = null)
        {
            ExecutionGuard.AssertExecutionProhibited();

            if (!IsAvailable)
            {
                return (false, null, "unconfigured", "Gemini API key not configured.");
            }

            var req = new GatewayExecutionRequest
            {
                SystemInstruction = systemInstruction,
                UserPrompt = groundedFactsPrompt,
                Model = "gemini-2.5-flash",
                FallbackModel = "gemini-flash-lite-latest",
                CallerId = callerId,
                AccountScopeId = accountScopeId,
                Temperature = temperature,
                TimeoutSeconds = 20,
                ResponseMimeType = "application/json",
                SkipCache = skipCache,
                CacheDuration = cacheDuration
            };

            var res = await _gateway.ExecuteAsync(req).ConfigureAwait(false);
            if (res != null && res.IsSuccess && !string.IsNullOrWhiteSpace(res.ResponseText))
            {
                return (true, res.ResponseText, res.ModelUsed ?? "gemini-2.5-flash", null);
            }

            return (false, null, res?.ModelUsed ?? "gemini", res?.ErrorMessage ?? "Gemini provider call did not succeed.");
        }
    }

    /// <summary>
    /// Routes interpretation tasks across configured providers with a deterministic zero-cost fallback
    /// so analysis never fails silently and never fabricates ungrounded data.
    /// </summary>
    public class AiProviderRouter
    {
        private static readonly Lazy<AiProviderRouter> _instance = new Lazy<AiProviderRouter>(() => new AiProviderRouter());
        public static AiProviderRouter Instance => _instance.Value;

        private readonly IAiInterpreterProvider _primaryProvider;
        private int _totalAiCalls = 0;
        private int _cacheHits = 0;
        private int _marketSnapshotCacheHits = 0;
        private long _estimatedPromptTokens = 0;
        private long _estimatedCompletionTokens = 0;
        private long _estimatedTokensSaved = 0;

        public AiProviderRouter(IAiInterpreterProvider primaryProvider = null)
        {
            _primaryProvider = primaryProvider ?? new GeminiInterpreterProvider();
        }

        public bool IsPrimaryAvailable => _primaryProvider.IsAvailable;
        public string ActiveProviderSummary => _primaryProvider.IsAvailable
            ? $"{_primaryProvider.ProviderName} + DeterministicQuant"
            : "DeterministicQuant (Zero-Cost Offline Mode)";

        public void RecordMarketSnapshotCacheHit(long savedTokensEstimate = 400)
        {
            Interlocked.Increment(ref _marketSnapshotCacheHits);
            Interlocked.Add(ref _estimatedTokensSaved, Math.Max(0, savedTokensEstimate));
        }

        public AiTelemetrySnapshotDto GetTelemetrySnapshot()
        {
            return new AiTelemetrySnapshotDto
            {
                TotalAiCalls = Volatile.Read(ref _totalAiCalls),
                CacheHits = Volatile.Read(ref _cacheHits),
                MarketSnapshotCacheHits = Volatile.Read(ref _marketSnapshotCacheHits),
                EstimatedPromptTokens = Interlocked.Read(ref _estimatedPromptTokens),
                EstimatedCompletionTokens = Interlocked.Read(ref _estimatedCompletionTokens),
                EstimatedTokensSavedByCache = Interlocked.Read(ref _estimatedTokensSaved)
            };
        }

        public async Task<string> TryExplainWithAiAsync(
            string systemInstruction,
            string groundedFactsPrompt,
            int callerId,
            string providerPreference = "auto",
            int? accountScopeId = null,
            TimeSpan? cacheDuration = null)
        {
            ExecutionGuard.AssertExecutionProhibited();

            if (string.Equals(providerPreference, "deterministic", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (!_primaryProvider.IsAvailable)
            {
                return null;
            }

            // Control token usage by keeping grounded facts payload compact
            string trimmedPrompt = groundedFactsPrompt ?? "";
            if (trimmedPrompt.Length > 3500)
            {
                trimmedPrompt = trimmedPrompt.Substring(0, 3500);
            }
            long promptTokEst = Math.Max(1, trimmedPrompt.Length / 4);

            var res = await _primaryProvider.GenerateInterpretationAsync(
                systemInstruction,
                trimmedPrompt,
                callerId,
                accountScopeId,
                0.2,
                skipCache: !cacheDuration.HasValue,
                cacheDuration: cacheDuration).ConfigureAwait(false);

            if (res.Success)
            {
                Interlocked.Increment(ref _totalAiCalls);
                if (res.ModelUsed != null && res.ModelUsed.IndexOf("Cached", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Interlocked.Increment(ref _cacheHits);
                    Interlocked.Add(ref _estimatedTokensSaved, promptTokEst);
                }
                else
                {
                    Interlocked.Add(ref _estimatedPromptTokens, promptTokEst);
                    Interlocked.Add(ref _estimatedCompletionTokens, Math.Max(1, (res.ResponseText?.Length ?? 0) / 4));
                }
            }

            return res.Success ? res.ResponseText : null;
        }
    }
}
