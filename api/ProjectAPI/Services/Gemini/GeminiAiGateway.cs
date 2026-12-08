using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Project;
using Project.Security;

namespace ProjectAPI.Services.Gemini
{
    public class GeminiAiGateway : IAiGateway
    {
        private static readonly Lazy<GeminiAiGateway> _instance = new Lazy<GeminiAiGateway>(() => new GeminiAiGateway());
        public static GeminiAiGateway Instance => _instance.Value;

        private readonly HttpClient _httpClient;
        private readonly string _apiKey;
        private readonly string _primaryModel;
        private readonly string _fallbackModel;
        private readonly bool _enableFallback;
        private readonly int _maxRetries;
        private readonly int _timeoutSeconds;
        private readonly double _temperature;

        // In-memory LRU Response Cache: Key -> (Response, ExpiryUtc, LastAccessUtc)
        private static readonly ConcurrentDictionary<string, (string Response, DateTime Expiry, DateTime LastAccess)> _responseCache = 
            new ConcurrentDictionary<string, (string, DateTime, DateTime)>();
        private const int MaxCacheEntries = 500;

        // Rate limiting tracking: CallerId -> List of recent request timestamps
        private static readonly ConcurrentDictionary<int, List<DateTime>> _userRateLimits = 
            new ConcurrentDictionary<int, List<DateTime>>();

        public GeminiAiGateway(
            HttpClient httpClient = null,
            string apiKey = null,
            string primaryModel = null,
            string fallbackModel = null)
        {
            _timeoutSeconds = int.TryParse(ConfigurationManager.AppSettings["GeminiTimeoutSeconds"], out int t) ? t : 30;
            _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(_timeoutSeconds + 10) };

            _apiKey = apiKey
                ?? SecretConfigurationResolver.GetSecret("GEMINI_API_KEY", "GeminiApiKey");

            _primaryModel = primaryModel
                ?? ConfigurationManager.AppSettings["GeminiPrimaryModel"]
                ?? ConfigurationManager.AppSettings["GeminiModel"]
                ?? Environment.GetEnvironmentVariable("GEMINI_PRIMARY_MODEL")
                ?? "gemini-flash-lite-latest";

            _fallbackModel = fallbackModel
                ?? ConfigurationManager.AppSettings["GeminiFallbackModel"]
                ?? Environment.GetEnvironmentVariable("GEMINI_FALLBACK_MODEL")
                ?? "gemini-1.5-flash";

            _enableFallback = !bool.TryParse(ConfigurationManager.AppSettings["GeminiEnableFallback"], out bool ef) || ef;
            _maxRetries = int.TryParse(ConfigurationManager.AppSettings["GeminiMaxRetries"], out int mr) ? mr : 2;
            _temperature = double.TryParse(ConfigurationManager.AppSettings["GeminiTemperature"], out double temp) ? temp : 0.2;
        }

        public string PrimaryModel => _primaryModel;
        public string FallbackModel => _fallbackModel;
        public int CacheCount => _responseCache.Count;

        public void ClearCache()
        {
            _responseCache.Clear();
        }

        public bool TryGetCachedResponse(int callerId, int? accountScopeId, string model, string contentHash, out string response)
        {
            response = null;
            string key = BuildCacheKey(callerId, accountScopeId, model, contentHash);
            if (_responseCache.TryGetValue(key, out var cached) && cached.Expiry > DateTime.UtcNow)
            {
                response = cached.Response;
                return true;
            }
            return false;
        }

        public static string BuildCacheKey(int callerId, int? accountScopeId, string model, string contentHash)
        {
            return $"usr:{callerId}|acc:{accountScopeId ?? 0}|mdl:{model ?? "def"}|h:{contentHash}";
        }

        // =========================================================================
        // CORE RESILIENT GATEWAY EXECUTION
        // =========================================================================
        public async Task<GatewayExecutionResult> ExecuteAsync(GatewayExecutionRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            var sw = Stopwatch.StartNew();
            var result = new GatewayExecutionResult();

            // 1. Validate API Key Configuration
            if (string.IsNullOrWhiteSpace(_apiKey))
            {
                sw.Stop();
                result.IsSuccess = false;
                result.ErrorType = GatewayErrorType.ConfigurationMissing;
                result.ErrorMessage = "Gemini API key is not configured. Set GEMINI_API_KEY environment variable or Web.config GeminiApiKey.";
                result.ExecutionTimeMs = sw.ElapsedMilliseconds;
                return result;
            }

            // 2. Enforce Rate Limiting (per-caller window)
            if (request.CallerId > 0)
            {
                try
                {
                    EnforceRateLimit(request.CallerId, 30, 60); // 30 requests per minute
                }
                catch (InvalidOperationException ex)
                {
                    sw.Stop();
                    result.IsSuccess = false;
                    result.ErrorType = GatewayErrorType.RateLimitExceeded;
                    result.ErrorMessage = ex.Message;
                    result.StatusCode = 429;
                    result.ExecutionTimeMs = sw.ElapsedMilliseconds;
                    return result;
                }
            }

            string selectedModel = request.Model ?? _primaryModel;
            string fallbackCandidate = request.FallbackModel ?? _fallbackModel;
            int timeoutSec = request.TimeoutSeconds ?? _timeoutSeconds;
            int maxRetries = request.MaxRetries ?? _maxRetries;

            // 3. Cache Check (if caching requested and not skipped)
            string contentForHash = (request.SystemInstruction ?? "") + "|||" + (request.UserPrompt ?? JsonConvert.SerializeObject(request.ContentsPayload ?? ""));
            string contentHash = ComputeSha256(contentForHash);
            string cacheKey = BuildCacheKey(request.CallerId, request.AccountScopeId, selectedModel, contentHash);

            if (!request.SkipCache && request.CacheDuration.HasValue && request.CacheDuration.Value > TimeSpan.Zero)
            {
                if (_responseCache.TryGetValue(cacheKey, out var cached) && cached.Expiry > DateTime.UtcNow)
                {
                    sw.Stop();
                    // Update last accessed time for LRU
                    _responseCache[cacheKey] = (cached.Response, cached.Expiry, DateTime.UtcNow);
                    result.IsSuccess = true;
                    result.ResponseText = cached.Response;
                    result.ModelUsed = selectedModel + " (Cached)";
                    result.IsCached = true;
                    result.ExecutionTimeMs = sw.ElapsedMilliseconds;
                    return result;
                }
            }

            // 4. Construct Request Payload
            string jsonPayload = BuildRequestPayload(request.SystemInstruction, request.UserPrompt, request.ContentsPayload, request.Temperature ?? _temperature, request.ResponseMimeType);

            // 5. Execute with Exponential Backoff & Controlled Fallback
            string lastError = null;
            int? lastStatus = null;
            GatewayErrorType errorType = GatewayErrorType.None;
            bool isFallbackUsed = false;

            var modelsToAttempt = new List<string> { selectedModel };
            if (_enableFallback && !string.Equals(selectedModel, fallbackCandidate, StringComparison.OrdinalIgnoreCase))
            {
                modelsToAttempt.Add(fallbackCandidate);
            }

            foreach (var currentModel in modelsToAttempt)
            {
                if (currentModel != selectedModel)
                {
                    isFallbackUsed = true;
                }

                for (int attempt = 1; attempt <= maxRetries; attempt++)
                {
                    try
                    {
                        var (rawText, httpStatus, errDetail) = await SendGeminiHttpAsync(currentModel, jsonPayload, timeoutSec).ConfigureAwait(false);
                        if (!string.IsNullOrWhiteSpace(rawText))
                        {
                            sw.Stop();
                            result.IsSuccess = true;
                            result.ResponseText = rawText;
                            result.ModelUsed = currentModel;
                            result.IsFallbackUsed = isFallbackUsed;
                            result.StatusCode = httpStatus;
                            result.ExecutionTimeMs = sw.ElapsedMilliseconds;

                            // Cache valid response if duration specified
                            if (!request.SkipCache && request.CacheDuration.HasValue && request.CacheDuration.Value > TimeSpan.Zero)
                            {
                                PruneCacheIfNecessary();
                                _responseCache[cacheKey] = (rawText, DateTime.UtcNow.Add(request.CacheDuration.Value), DateTime.UtcNow);
                            }

                            return result;
                        }

                        // Empty content returned
                        lastStatus = httpStatus;
                        lastError = errDetail ?? $"Model '{currentModel}' returned empty content.";
                        errorType = GatewayErrorType.TransientError;
                    }
                    catch (TaskCanceledException)
                    {
                        lastStatus = 408;
                        lastError = $"Gemini request to '{currentModel}' timed out after {timeoutSec} seconds.";
                        errorType = GatewayErrorType.TransientError;
                    }
                    catch (HttpRequestException httpEx)
                    {
                        lastError = SanitizeErrorMessage(httpEx.Message);
                        if (lastError.Contains("400"))
                        {
                            errorType = GatewayErrorType.InvalidRequest;
                            lastStatus = 400;
                            // Do not retry 400 client error
                            break;
                        }
                        if (lastError.Contains("401") || lastError.Contains("403"))
                        {
                            errorType = GatewayErrorType.AuthenticationFailed;
                            lastStatus = 401;
                            // Do not retry auth error
                            break;
                        }
                        if (lastError.Contains("429"))
                        {
                            errorType = GatewayErrorType.RateLimitExceeded;
                            lastStatus = 429;
                        }
                        else
                        {
                            errorType = GatewayErrorType.TransientError;
                            lastStatus = 503;
                        }
                    }
                    catch (Exception ex)
                    {
                        lastError = SanitizeErrorMessage(ex.Message);
                        errorType = GatewayErrorType.TransientError;
                    }

                    // Retry backoff for transient errors if attempts remain
                    if (attempt < maxRetries && (errorType == GatewayErrorType.TransientError || errorType == GatewayErrorType.RateLimitExceeded))
                    {
                        await Task.Delay(attempt * 1000).ConfigureAwait(false); // 1s, 2s backoff
                    }
                }

                // If non-retryable client error, stop trying other models
                if (errorType == GatewayErrorType.InvalidRequest || errorType == GatewayErrorType.AuthenticationFailed)
                {
                    break;
                }
            }

            sw.Stop();
            result.IsSuccess = false;
            result.ErrorType = errorType;
            result.ErrorMessage = lastError ?? "Gemini API request failed across all candidate attempts.";
            result.StatusCode = lastStatus;
            result.ExecutionTimeMs = sw.ElapsedMilliseconds;
            return result;
        }

        private async Task<(string rawText, int statusCode, string errorDetail)> SendGeminiHttpAsync(string model, string jsonPayload, int timeoutSec)
        {
            string cleanKey = _apiKey.Trim();
            if (cleanKey.StartsWith("Google Gemini", StringComparison.OrdinalIgnoreCase))
            {
                cleanKey = cleanKey.Substring("Google Gemini".Length).Trim();
            }

            string url = $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent";

            using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSec)))
            using (var requestMessage = new HttpRequestMessage(HttpMethod.Post, url))
            {
                requestMessage.Headers.Add("x-goog-api-key", cleanKey);
                requestMessage.Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

                using (var response = await _httpClient.SendAsync(requestMessage, cts.Token).ConfigureAwait(false))
                {
                    string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    int statusCode = (int)response.StatusCode;

                    if (!response.IsSuccessStatusCode)
                    {
                        throw new HttpRequestException($"HTTP {statusCode} ({response.ReasonPhrase}): {SanitizeErrorMessage(body)}");
                    }

                    string text = ExtractTextFromResponse(body);
                    return (text, statusCode, null);
                }
            }
        }

        // =========================================================================
        // 1. AI CHART TERMINAL: SMC/ICT, Market Direction & Setup Explanation
        // =========================================================================
        public async Task<AiChartAnalysisResponseDto> AnalyzeChartAsync(AiChartAnalysisRequestDto request, int callerId)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            var sw = Stopwatch.StartNew();

            string systemPrompt = 
                "You are an elite quantitative market structure and ICT/SMC institutional analyst. " +
                "You evaluate candlestick data, EMAs, RSI, MACD, and market regime without emotion. " +
                "Determine market bias (Bullish/Bearish/Neutral), trend strength, volatility, and identify SMC structures: " +
                "BOS (Break of Structure), CHoCH (Change of Character), Order Blocks (OB), Fair Value Gaps (FVG), " +
                "Liquidity Sweeps, and Premium/Discount zones. " +
                "Evaluate matched and missing conditions against strategy rules, and cite explicit invalidation levels. " +
                "Respond STRICTLY in valid JSON matching the requested schema. Never invent unverifiable historical levels.";

            var userPrompt = BuildChartAnalysisPrompt(request);

            var execReq = new GatewayExecutionRequest
            {
                SystemInstruction = systemPrompt,
                UserPrompt = userPrompt,
                Model = _primaryModel,
                FallbackModel = _fallbackModel,
                CallerId = callerId,
                Temperature = _temperature,
                TimeoutSeconds = _timeoutSeconds,
                SkipCache = true // Dynamic market charts are time-sensitive; do not cache stale prices
            };

            var execRes = await ExecuteAsync(execReq).ConfigureAwait(false);
            sw.Stop();

            if (!execRes.IsSuccess || string.IsNullOrWhiteSpace(execRes.ResponseText))
            {
                // Deterministic Fallback if model fails
                return ParseChartAnalysisJson(null, request);
            }

            var result = ParseChartAnalysisJson(execRes.ResponseText, request);
            result.Model = execRes.ModelUsed;
            result.IsFallbackModelUsed = execRes.IsFallbackUsed;
            result.ExecutionTimeMs = sw.ElapsedMilliseconds;
            return result;
        }

        public async Task<AiChartQuestionResponseDto> AskChartQuestionAsync(AiChartQuestionRequestDto request, int callerId)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (string.IsNullOrWhiteSpace(request.Question))
            {
                request.Question = "What is the primary market structure, trend direction, and key invalidation level?";
            }

            string systemPrompt =
                "You are an institutional trading coach and quantitative market structure specialist. " +
                "Answer the trader's specific question using the provided symbol, timeframe, recent OHLC candles, and indicators. " +
                "Cite exact price levels, swing points, and structural evidence. Do not provide vague or generic disclaimers. " +
                "Respond strictly in valid JSON with: Question, Answer, MarketStructureSummary, SpecificEvidence (array of strings), KeyPriceLevels (array of numbers), InvalidationLevel.";

            var sb = new StringBuilder();
            sb.AppendLine($"USER QUESTION: {request.Question}");
            sb.AppendLine($"INSTRUMENT: {request.Symbol} | TIMEFRAME: {request.Timeframe} | CURRENT PRICE: {request.CurrentPrice}");
            if (!string.IsNullOrWhiteSpace(request.ActiveStrategyName))
            {
                sb.AppendLine($"ACTIVE STRATEGY: {request.ActiveStrategyName}");
            }
            AppendCandleAndIndicatorSummary(sb, request.Candles, request.Indicators);

            var execReq = new GatewayExecutionRequest
            {
                SystemInstruction = systemPrompt,
                UserPrompt = sb.ToString(),
                Model = _primaryModel,
                FallbackModel = _fallbackModel,
                CallerId = callerId,
                Temperature = _temperature,
                TimeoutSeconds = _timeoutSeconds,
                SkipCache = true
            };

            var execRes = await ExecuteAsync(execReq).ConfigureAwait(false);
            return ParseChartQuestionJson(execRes.ResponseText, request.Question, execRes.ModelUsed ?? _primaryModel);
        }

        // =========================================================================
        // 2. AI STRATEGY RESEARCH ASSISTANT
        // =========================================================================
        public async Task<AiStrategyResearchResponseDto> ResearchStrategyAsync(AiStrategyResearchRequestDto request, int callerId)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            string systemPrompt =
                "You are an institutional quantitative researcher specializing in algorithmic trading strategy development. " +
                "Transform the trader's natural language requirements into a rigorous, non-curve-fitted algorithmic strategy. " +
                "Define precise EntryRules, ExitRules, SuggestedFilters, and InvalidationCriteria. " +
                "Flag potential overfitting risks. Remind the trader that all drafts must be tested and approved before deployment. " +
                "Respond strictly in valid JSON matching the schema.";

            var sb = new StringBuilder();
            sb.AppendLine($"ACTION: {request.ActionType ?? "DRAFT_NEW"}");
            sb.AppendLine($"TARGET MARKET: {request.TargetSymbol} | TIMEFRAME: {request.TargetTimeframe}");
            sb.AppendLine($"TRADER PROMPT: {request.NaturalLanguageDescription}");
            if (!string.IsNullOrWhiteSpace(request.ExistingStrategyJson))
            {
                sb.AppendLine($"EXISTING STRATEGY CONFIG: {request.ExistingStrategyJson}");
            }
            if (!string.IsNullOrWhiteSpace(request.BacktestMetricsJson))
            {
                sb.AppendLine($"BACKTEST METRICS FOR OPTIMIZATION: {request.BacktestMetricsJson}");
            }

            var execReq = new GatewayExecutionRequest
            {
                SystemInstruction = systemPrompt,
                UserPrompt = sb.ToString(),
                Model = _primaryModel,
                FallbackModel = _fallbackModel,
                CallerId = callerId,
                Temperature = _temperature,
                TimeoutSeconds = _timeoutSeconds,
                CacheDuration = TimeSpan.FromMinutes(5) // Strategy research drafts are safe to cache per user
            };

            var execRes = await ExecuteAsync(execReq).ConfigureAwait(false);
            return ParseStrategyResearchJson(execRes.ResponseText, request, execRes.ModelUsed ?? _primaryModel);
        }

        // =========================================================================
        // 3. BACKTEST REPORT AI EXPLANATION
        // =========================================================================
        public async Task<AiBacktestExplanationResponseDto> ExplainBacktestAsync(AiBacktestExplanationRequestDto request, int callerId)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (request.Metrics == null) throw new ArgumentException("Backtest metrics are required.");

            string systemPrompt =
                "You are an institutional risk officer and quantitative backtest auditor. " +
                "Review the deterministic backtest results provided. " +
                "Explain the true statistical edge: Win Rate, Profit Factor, Expectancy, and Maximum Drawdown. " +
                "Identify weaknesses (e.g. poor long/short parity, high streak dependency, low trade count). " +
                "Assess overfitting risk. NEVER invent or alter the provided financial numbers. " +
                "Respond strictly in valid JSON matching the schema.";

            var m = request.Metrics;
            var sb = new StringBuilder();
            sb.AppendLine("DETERMINISTIC BACKTEST METRICS (SOURCE OF TRUTH):");
            sb.AppendLine($"Strategy: {m.StrategyName} | Symbol: {m.Symbol} | Timeframe: {m.Timeframe}");
            sb.AppendLine($"Initial Capital: ${m.InitialCapital:N2} | Final Balance: ${m.FinalBalance:N2} | Net Profit: ${m.NetProfit:N2} ({m.ReturnPercent:N2}%)");
            sb.AppendLine($"Total Trades: {m.TotalTrades} (Wins: {m.WinningTrades}, Losses: {m.LosingTrades}, Win Rate: {m.WinRate:N1}%)");
            sb.AppendLine($"Profit Factor: {m.ProfitFactor:N2} | Expectancy: ${m.Expectancy:N2} | Average R: {m.AverageRMultiple:N2}R");
            sb.AppendLine($"Max Drawdown: ${m.MaxDrawdownAmount:N2} ({m.MaxDrawdownPercent:N2}%) | Max Consecutive Losses: {m.MaxConsecutiveLosses}");
            sb.AppendLine($"Long Win Rate: {m.LongTradesWinRate:N1}% | Short Win Rate: {m.ShortTradesWinRate:N1}%");
            if (!string.IsNullOrWhiteSpace(request.SpecificQuestion))
            {
                sb.AppendLine($"SPECIFIC TRADER QUESTION: {request.SpecificQuestion}");
            }

            var execReq = new GatewayExecutionRequest
            {
                SystemInstruction = systemPrompt,
                UserPrompt = sb.ToString(),
                Model = _primaryModel,
                FallbackModel = _fallbackModel,
                CallerId = callerId,
                Temperature = _temperature,
                TimeoutSeconds = _timeoutSeconds,
                CacheDuration = TimeSpan.FromMinutes(10) // Static backtests safe to cache per caller
            };

            var execRes = await ExecuteAsync(execReq).ConfigureAwait(false);
            return ParseBacktestExplanationJson(execRes.ResponseText, m, execRes.ModelUsed ?? _primaryModel);
        }

        // =========================================================================
        // 4. DELEGATED JOURNAL, TRADE & DEBRIEF SERVICES
        // =========================================================================
        public Task<AiChatResponseDto> QueryJournalAsync(
            string userPrompt, 
            int callerId, 
            bool isSuperAdmin, 
            int? accountId = null, 
            List<ChatMessageContextDto> conversationHistory = null)
        {
            return GeminiChatService.Instance.QueryJournalAsync(userPrompt, callerId, isSuperAdmin, accountId, conversationHistory);
        }

        public Task<AiTradeReviewDto> AnalyzeTradeAsync(Trade trade, Strategy strategy, int callerId = 0)
        {
            return GeminiAiService.Instance.AnalyzeTradeAsync(trade, strategy);
        }

        public Task<AiWeeklyDebriefDto> GenerateWeeklyDebriefAsync(List<Trade> weeklyTrades, decimal currentDrawdown, int callerId = 0)
        {
            return GeminiAiService.Instance.GenerateWeeklyDebriefAsync(weeklyTrades, currentDrawdown);
        }

        // =========================================================================
        // 5. GATEWAY STATUS & HEALTH PROBE
        // =========================================================================
        public async Task<AiGatewayStatusDto> GetGatewayStatusAsync()
        {
            var status = new AiGatewayStatusDto
            {
                Provider = "Google Gemini",
                PrimaryModel = _primaryModel,
                FallbackModel = _fallbackModel,
                FallbackEnabled = _enableFallback,
                MaxRetries = _maxRetries,
                RequestTimeoutSeconds = _timeoutSeconds,
                ApiKeyConfigured = !string.IsNullOrWhiteSpace(_apiKey)
            };

            if (!status.ApiKeyConfigured) return status;

            // Probe primary model
            try
            {
                var sw1 = Stopwatch.StartNew();
                var req1 = new GatewayExecutionRequest
                {
                    UserPrompt = "Ping",
                    Model = _primaryModel,
                    TimeoutSeconds = 8,
                    SkipCache = true
                };
                var res1 = await ExecuteAsync(req1).ConfigureAwait(false);
                sw1.Stop();
                status.PrimaryModelActive = res1.IsSuccess;
                status.PrimaryModelLatencyMs = sw1.ElapsedMilliseconds;
            }
            catch
            {
                status.PrimaryModelActive = false;
            }

            // Probe fallback model
            try
            {
                var sw2 = Stopwatch.StartNew();
                var req2 = new GatewayExecutionRequest
                {
                    UserPrompt = "Ping",
                    Model = _fallbackModel,
                    TimeoutSeconds = 8,
                    SkipCache = true
                };
                var res2 = await ExecuteAsync(req2).ConfigureAwait(false);
                sw2.Stop();
                status.FallbackModelActive = res2.IsSuccess;
                status.FallbackModelLatencyMs = sw2.ElapsedMilliseconds;
            }
            catch
            {
                status.FallbackModelActive = false;
            }

            return status;
        }

        // =========================================================================
        // HELPERS, CACHE PRUNING & PARSERS
        // =========================================================================

        private static string ComputeSha256(string raw)
        {
            using (var sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(raw ?? ""));
                var sb = new StringBuilder(bytes.Length * 2);
                foreach (byte b in bytes) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        private static void EnforceRateLimit(int callerId, int maxRequests, int windowSeconds)
        {
            var now = DateTime.UtcNow;
            var list = _userRateLimits.GetOrAdd(callerId, _ => new List<DateTime>());
            lock (list)
            {
                list.RemoveAll(d => (now - d).TotalSeconds > windowSeconds);
                if (list.Count >= maxRequests)
                {
                    throw new InvalidOperationException($"Rate limit exceeded ({maxRequests} requests per {windowSeconds}s). Please wait before submitting another request.");
                }
                list.Add(now);
            }
        }

        private static void PruneCacheIfNecessary()
        {
            if (_responseCache.Count < MaxCacheEntries) return;

            var now = DateTime.UtcNow;
            // 1. Remove expired
            var expiredKeys = _responseCache.Where(kv => kv.Value.Expiry <= now).Select(kv => kv.Key).ToList();
            foreach (var k in expiredKeys)
            {
                _responseCache.TryRemove(k, out _);
            }

            // 2. If still over limit, remove oldest 20% by LastAccess (LRU)
            if (_responseCache.Count >= MaxCacheEntries)
            {
                var oldestKeys = _responseCache.OrderBy(kv => kv.Value.LastAccess).Take(MaxCacheEntries / 5).Select(kv => kv.Key).ToList();
                foreach (var k in oldestKeys)
                {
                    _responseCache.TryRemove(k, out _);
                }
            }
        }

        public static string SanitizeErrorMessage(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "No error details returned.";
            string cleaned = raw;
            try
            {
                var jObj = JObject.Parse(raw);
                var message = jObj["error"]?["message"]?.ToString();
                var status = jObj["error"]?["status"]?.ToString();
                if (!string.IsNullOrWhiteSpace(message))
                {
                    cleaned = $"{status}: {message}";
                }
            }
            catch
            {
                cleaned = raw.Length > 200 ? raw.Substring(0, 200) + "..." : raw;
            }

            cleaned = Regex.Replace(cleaned, @"AIza[0-9A-Za-z-_]{35}", "[REDACTED_API_KEY]");
            cleaned = Regex.Replace(cleaned, @"(?i)(key|token|auth)=([A-Za-z0-9_\-\.]+)", "$1=[REDACTED]");
            return cleaned;
        }

        private static string ExtractTextFromResponse(string responseJson)
        {
            if (string.IsNullOrWhiteSpace(responseJson)) return null;
            try
            {
                var jObj = JObject.Parse(responseJson);
                var candidates = jObj["candidates"] as JArray;
                if (candidates != null && candidates.Count > 0)
                {
                    var parts = candidates[0]?["content"]?["parts"] as JArray;
                    if (parts != null && parts.Count > 0)
                    {
                        return parts[0]?["text"]?.ToString()?.Trim();
                    }
                }
            }
            catch {}
            return responseJson;
        }

        private static string BuildRequestPayload(string systemPrompt, string userPrompt, object contentsPayload, double temperature, string mimeType)
        {
            object finalContents = contentsPayload;
            if (finalContents == null)
            {
                finalContents = new[]
                {
                    new
                    {
                        role = "user",
                        parts = new[] { new { text = userPrompt ?? "" } }
                    }
                };
            }

            object payload;
            if (!string.IsNullOrWhiteSpace(systemPrompt))
            {
                payload = new
                {
                    system_instruction = new
                    {
                        parts = new[] { new { text = systemPrompt } }
                    },
                    contents = finalContents,
                    generationConfig = new
                    {
                        temperature = temperature,
                        responseMimeType = mimeType ?? "application/json"
                    }
                };
            }
            else
            {
                payload = new
                {
                    contents = finalContents,
                    generationConfig = new
                    {
                        temperature = temperature,
                        responseMimeType = mimeType ?? "application/json"
                    }
                };
            }

            return JsonConvert.SerializeObject(payload);
        }

        private static string BuildChartAnalysisPrompt(AiChartAnalysisRequestDto req)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"INSTRUMENT: {req.Symbol} | TIMEFRAME: {req.Timeframe} | CURRENT PRICE: {req.CurrentPrice}");
            if (!string.IsNullOrWhiteSpace(req.ActiveStrategyName))
            {
                sb.AppendLine($"ACTIVE STRATEGY: {req.ActiveStrategyName}");
                sb.AppendLine($"STRATEGY RULES: {req.ActiveStrategyRules ?? "Standard Trend-Following & Liquidity Sweeps"}");
            }
            AppendCandleAndIndicatorSummary(sb, req.Candles, req.Indicators);
            return sb.ToString();
        }

        private static void AppendCandleAndIndicatorSummary(StringBuilder sb, List<CandleContextDto> candles, ChartIndicatorsDto ind)
        {
            if (ind != null)
            {
                sb.AppendLine("TECHNICAL INDICATORS:");
                if (ind.Ema9.HasValue) sb.Append($"EMA(9): {ind.Ema9:N2} | ");
                if (ind.Ema20.HasValue) sb.Append($"EMA(20): {ind.Ema20:N2} | ");
                if (ind.Ema50.HasValue) sb.Append($"EMA(50): {ind.Ema50:N2} | ");
                if (ind.Ema200.HasValue) sb.Append($"EMA(200): {ind.Ema200:N2} | ");
                if (ind.Rsi14.HasValue) sb.Append($"RSI(14): {ind.Rsi14:N1} | ");
                if (ind.Macd.HasValue) sb.Append($"MACD: {ind.Macd:N2} (Signal: {ind.MacdSignal:N2}) | ");
                if (ind.Atr14.HasValue) sb.Append($"ATR(14): {ind.Atr14:N2}");
                sb.AppendLine();
            }

            if (candles != null && candles.Count > 0)
            {
                sb.AppendLine($"RECENT CANDLE BARS ({candles.Count} bars, Chronological):");
                int take = Math.Min(candles.Count, 30);
                var subset = candles.Skip(candles.Count - take).ToList();
                for (int i = 0; i < subset.Count; i++)
                {
                    var c = subset[i];
                    string dir = c.Close >= c.Open ? "BULL" : "BEAR";
                    sb.AppendLine($"[Bar -{subset.Count - 1 - i}] O:{c.Open:N2} H:{c.High:N2} L:{c.Low:N2} C:{c.Close:N2} ({dir})");
                }
            }
        }

        private static AiChartAnalysisResponseDto ParseChartAnalysisJson(string rawJson, AiChartAnalysisRequestDto req)
        {
            try
            {
                var clean = CleanJson(rawJson);
                var dto = JsonConvert.DeserializeObject<AiChartAnalysisResponseDto>(clean);
                if (dto != null)
                {
                    dto.Symbol = req.Symbol;
                    dto.Timeframe = req.Timeframe;
                    return dto;
                }
            }
            catch {}

            return new AiChartAnalysisResponseDto
            {
                Summary = rawJson ?? "Market structure analysis completed.",
                Symbol = req.Symbol,
                Timeframe = req.Timeframe,
                MarketBias = req.CurrentPrice > (req.Indicators?.Ema50 ?? req.CurrentPrice) ? "Bullish" : "Bearish",
                MarketRegime = "Trending",
                TrendStrength = "Moderate",
                BullishEvidence = new List<string> { $"Price trading at {req.CurrentPrice:N2}" },
                BearishEvidence = new List<string> { "Standard structural pullbacks observed" },
                Invalidation = new List<string> { "Invalidated upon break of prior swing high/low" }
            };
        }

        private static AiChartQuestionResponseDto ParseChartQuestionJson(string rawJson, string question, string model)
        {
            try
            {
                var clean = CleanJson(rawJson);
                var dto = JsonConvert.DeserializeObject<AiChartQuestionResponseDto>(clean);
                if (dto != null)
                {
                    dto.Model = model;
                    if (string.IsNullOrWhiteSpace(dto.Question)) dto.Question = question;
                    return dto;
                }
            }
            catch {}

            return new AiChartQuestionResponseDto
            {
                Question = question,
                Answer = rawJson ?? "Analysis completed based on active chart context.",
                Model = model
            };
        }

        private static AiStrategyResearchResponseDto ParseStrategyResearchJson(string rawJson, AiStrategyResearchRequestDto req, string model)
        {
            try
            {
                var clean = CleanJson(rawJson);
                var dto = JsonConvert.DeserializeObject<AiStrategyResearchResponseDto>(clean);
                if (dto != null)
                {
                    dto.Model = model;
                    dto.ActionType = req.ActionType ?? "DRAFT_NEW";
                    dto.RequiresUserApproval = true;
                    return dto;
                }
            }
            catch {}

            return new AiStrategyResearchResponseDto
            {
                ActionType = req.ActionType ?? "DRAFT_NEW",
                ResearchSummary = rawJson ?? "Strategy draft generated based on natural language specifications.",
                Model = model,
                RequiresUserApproval = true
            };
        }

        private static AiBacktestExplanationResponseDto ParseBacktestExplanationJson(string rawJson, BacktestDeterministicMetricsDto metrics, string model)
        {
            try
            {
                var clean = CleanJson(rawJson);
                var dto = JsonConvert.DeserializeObject<AiBacktestExplanationResponseDto>(clean);
                if (dto != null)
                {
                    dto.Model = model;
                    return dto;
                }
            }
            catch {}

            return new AiBacktestExplanationResponseDto
            {
                ExecutiveSummary = rawJson ?? $"Backtest analyzed across {metrics.TotalTrades} trades with Win Rate {metrics.WinRate:N1}% and Profit Factor {metrics.ProfitFactor:N2}.",
                EdgeVerdict = metrics.ProfitFactor >= 1.5m ? "StrongEdge" : (metrics.ProfitFactor >= 1.0m ? "MarginalEdge" : "NoEdge"),
                Model = model
            };
        }

        private static string CleanJson(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "{}";
            text = text.Trim();
            if (text.StartsWith("```json", StringComparison.OrdinalIgnoreCase))
            {
                text = text.Substring(7);
            }
            else if (text.StartsWith("```", StringComparison.OrdinalIgnoreCase))
            {
                text = text.Substring(3);
            }
            if (text.EndsWith("```", StringComparison.OrdinalIgnoreCase))
            {
                text = text.Substring(0, text.Length - 3);
            }
            return text.Trim();
        }
    }
}
