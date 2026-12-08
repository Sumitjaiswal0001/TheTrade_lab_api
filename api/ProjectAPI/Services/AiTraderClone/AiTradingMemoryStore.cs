using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Project.AiTraderClone;

namespace ProjectAPI.Services.AiTraderClone
{
    /// <summary>
    /// Module 9: AI Trading Memory Store.
    /// Maintains isolated structured knowledge per user (StaffLoginId) covering preferences,
    /// strategy snapshots, mistakes, feedback, previous setup analyses, and decision comparisons.
    /// Stores safely in App_Data JSON files without mutating SQL trade/journal schemas.
    /// </summary>
    public class AiTradingMemoryStore
    {
        private static readonly Lazy<AiTradingMemoryStore> _instance = new Lazy<AiTradingMemoryStore>(() => new AiTradingMemoryStore());
        public static AiTradingMemoryStore Instance => _instance.Value;

        private readonly string _baseDirectory;
        private readonly ConcurrentDictionary<int, object> _locks = new ConcurrentDictionary<int, object>();

        public AiTradingMemoryStore(string baseDirectory = null)
        {
            if (!string.IsNullOrWhiteSpace(baseDirectory))
            {
                _baseDirectory = baseDirectory;
            }
            else
            {
                string appData = null;
                try
                {
                    appData = AppDomain.CurrentDomain.GetData("DataDirectory") as string;
                }
                catch { }

                if (string.IsNullOrWhiteSpace(appData))
                {
                    appData = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "App_Data");
                }
                _baseDirectory = Path.Combine(appData, "AiTraderMemory");
            }
        }

        private object GetLock(int callerId) => _locks.GetOrAdd(callerId, _ => new object());

        private string GetFilePath(int callerId)
        {
            return Path.Combine(_baseDirectory, $"user_{callerId}.json");
        }

        public AiTradingMemorySnapshotDto GetSnapshot(int callerId)
        {
            if (callerId <= 0)
            {
                return new AiTradingMemorySnapshotDto { CallerId = callerId };
            }

            lock (GetLock(callerId))
            {
                string path = GetFilePath(callerId);
                if (!File.Exists(path))
                {
                    return new AiTradingMemorySnapshotDto { CallerId = callerId };
                }

                try
                {
                    string json = File.ReadAllText(path);
                    var parsed = JsonConvert.DeserializeObject<AiTradingMemorySnapshotDto>(json);
                    if (parsed != null)
                    {
                        parsed.CallerId = callerId;
                        parsed.FeedbackAndMistakes = parsed.FeedbackAndMistakes ?? new List<AiMemoryFeedbackEntryDto>();
                        parsed.RecentSetupAnalyses = parsed.RecentSetupAnalyses ?? new List<AiStructuredSetupAnalysisDto>();
                        parsed.DecisionComparisons = parsed.DecisionComparisons ?? new List<DecisionComparisonItemDto>();
                        parsed.StrategyVersionSummaries = parsed.StrategyVersionSummaries ?? new List<string>();
                        parsed.OutcomeAttributions = parsed.OutcomeAttributions ?? new List<OutcomeAttributionDto>();
                        parsed.LearningHistory = parsed.LearningHistory ?? new List<LearningVersionEntryDto>();
                        parsed.AlertHistory = parsed.AlertHistory ?? new List<LiveAiAlertEventDto>();
                        return parsed;
                    }
                }
                catch
                {
                    // Corrupted file fallback returns clean snapshot without throwing
                }

                return new AiTradingMemorySnapshotDto { CallerId = callerId };
            }
        }

        private void SaveSnapshot(AiTradingMemorySnapshotDto snapshot)
        {
            if (snapshot == null || snapshot.CallerId <= 0) return;

            lock (GetLock(snapshot.CallerId))
            {
                Directory.CreateDirectory(_baseDirectory);
                snapshot.LastUpdatedUtc = DateTime.UtcNow;
                string path = GetFilePath(snapshot.CallerId);
                string tmpPath = path + ".tmp";
                string json = JsonConvert.SerializeObject(snapshot, Formatting.Indented);
                File.WriteAllText(tmpPath, json);
                File.Copy(tmpPath, path, overwrite: true);
                File.Delete(tmpPath);
            }
        }

        public void SaveBrainProfile(int callerId, PersonalTradingProfileDto profile, List<string> strategySummaries = null)
        {
            if (callerId <= 0 || profile == null) return;
            lock (GetLock(callerId))
            {
                var snap = GetSnapshot(callerId);
                snap.LatestBrainProfile = profile;
                if (strategySummaries != null)
                {
                    snap.StrategyVersionSummaries = strategySummaries;
                }
                SaveSnapshot(snap);
            }
        }

        public AiMemoryFeedbackEntryDto AddFeedback(int callerId, AiMemoryFeedbackEntryDto entry)
        {
            if (callerId <= 0) throw new ArgumentException("CallerId must be positive.", nameof(callerId));
            if (entry == null) throw new ArgumentNullException(nameof(entry));

            entry.EntryId = string.IsNullOrWhiteSpace(entry.EntryId)
                ? Guid.NewGuid().ToString("N").Substring(0, 12)
                : entry.EntryId;
            entry.Category = string.IsNullOrWhiteSpace(entry.Category) ? "FEEDBACK" : entry.Category.Trim().ToUpperInvariant();
            entry.Title = (entry.Title ?? "").Trim();
            entry.Notes = (entry.Notes ?? "").Trim();
            entry.Symbol = (entry.Symbol ?? "").Trim().ToUpperInvariant();
            entry.Timeframe = (entry.Timeframe ?? "").Trim().ToUpperInvariant();
            entry.CreatedAtUtc = entry.CreatedAtUtc == default ? DateTime.UtcNow : entry.CreatedAtUtc;

            lock (GetLock(callerId))
            {
                var snap = GetSnapshot(callerId);
                snap.FeedbackAndMistakes.Insert(0, entry);
                if (snap.FeedbackAndMistakes.Count > 200)
                {
                    snap.FeedbackAndMistakes = snap.FeedbackAndMistakes.Take(200).ToList();
                }
                SaveSnapshot(snap);
            }

            return entry;
        }

        public void RecordSetupAnalysis(int callerId, AiStructuredSetupAnalysisDto analysis)
        {
            if (callerId <= 0 || analysis == null) return;

            lock (GetLock(callerId))
            {
                var snap = GetSnapshot(callerId);
                snap.RecentSetupAnalyses.RemoveAll(a => string.Equals(a.AnalysisId, analysis.AnalysisId, StringComparison.OrdinalIgnoreCase));
                snap.RecentSetupAnalyses.Insert(0, analysis);
                if (snap.RecentSetupAnalyses.Count > 100)
                {
                    snap.RecentSetupAnalyses = snap.RecentSetupAnalyses.Take(100).ToList();
                }
                SaveSnapshot(snap);
            }
        }

        public DecisionComparisonItemDto RecordOrUpdateDecisionComparison(int callerId, DecisionComparisonItemDto item)
        {
            if (callerId <= 0 || item == null) return item;

            if (string.IsNullOrWhiteSpace(item.ComparisonId))
            {
                item.ComparisonId = Guid.NewGuid().ToString("N").Substring(0, 12);
            }
            if (item.DecisionTimeUtc == default)
            {
                item.DecisionTimeUtc = DateTime.UtcNow;
            }

            lock (GetLock(callerId))
            {
                var snap = GetSnapshot(callerId);
                int idx = snap.DecisionComparisons.FindIndex(c =>
                    string.Equals(c.ComparisonId, item.ComparisonId, StringComparison.OrdinalIgnoreCase) ||
                    (item.TradeId.HasValue && c.TradeId == item.TradeId.Value) ||
                    (!string.IsNullOrWhiteSpace(item.AnalysisId) && string.Equals(c.AnalysisId, item.AnalysisId, StringComparison.OrdinalIgnoreCase)));

                if (idx >= 0)
                {
                    snap.DecisionComparisons[idx] = item;
                }
                else
                {
                    snap.DecisionComparisons.Insert(0, item);
                }

                snap.DecisionComparisons = snap.DecisionComparisons.Take(150).ToList();

                SaveSnapshot(snap);
            }

            return item;
        }

        /// <summary>
        /// Phase 9: Appends immutable outcome attribution and increments versioned learning history
        /// without overwriting historical setup analyses.
        /// </summary>
        public OutcomeAttributionDto AppendOutcomeAttributionAndLearningVersion(
            int callerId,
            OutcomeAttributionDto attribution,
            string triggerEvent = "OUTCOME_ATTRIBUTION",
            PersonalTradingProfileDto latestBrain = null)
        {
            if (callerId <= 0 || attribution == null) return attribution;

            lock (GetLock(callerId))
            {
                var snap = GetSnapshot(callerId);
                snap.OutcomeAttributions.Insert(0, attribution);
                if (snap.OutcomeAttributions.Count > 200)
                {
                    snap.OutcomeAttributions = snap.OutcomeAttributions.Take(200).ToList();
                }

                int nextVersion = snap.LearningHistory.Count > 0 ? snap.LearningHistory.Max(v => v.VersionNumber) + 1 : 1;
                var profile = latestBrain ?? snap.LatestBrainProfile;
                snap.LearningHistory.Insert(0, new LearningVersionEntryDto
                {
                    VersionNumber = nextVersion,
                    RecordedAtUtc = DateTime.UtcNow,
                    ClosedTradesSampled = profile?.TotalClosedTradesAnalyzed ?? snap.OutcomeAttributions.Count,
                    WinRate = profile?.OverallWinRate ?? 0m,
                    Expectancy = profile?.ExpectancyPerTrade ?? 0m,
                    RiskDisciplineScore = profile?.RiskBehavior?.RiskDisciplineScore ?? 0,
                    TriggerEvent = triggerEvent,
                    KeyInsight = attribution.DerivedInsight
                });
                if (snap.LearningHistory.Count > 200)
                {
                    snap.LearningHistory = snap.LearningHistory.Take(200).ToList();
                }

                SaveSnapshot(snap);
            }

            return attribution;
        }

        /// <summary>
        /// Phase 10: Records a live AI alert only when the condition fingerprint changed
        /// since the previous alert for the same (Symbol, AlertType), preventing repetitive alert spam.
        /// </summary>
        public LiveAiAlertEventDto RecordLiveAlertIfChanged(int callerId, LiveAiAlertEventDto alert)
        {
            if (callerId <= 0 || alert == null) return alert;

            alert.Symbol = (alert.Symbol ?? "").Trim().ToUpperInvariant();
            alert.Timeframe = (alert.Timeframe ?? "").Trim().ToUpperInvariant();
            alert.AlertType = (alert.AlertType ?? "INFO").Trim().ToUpperInvariant();
            alert.Severity = string.IsNullOrWhiteSpace(alert.Severity) ? "INFO" : alert.Severity.Trim().ToUpperInvariant();
            alert.ConditionFingerprint = (alert.ConditionFingerprint ?? alert.Message ?? "").Trim();
            if (alert.CreatedAtUtc == default) alert.CreatedAtUtc = DateTime.UtcNow;

            lock (GetLock(callerId))
            {
                var snap = GetSnapshot(callerId);
                var latestSame = snap.AlertHistory.FirstOrDefault(a =>
                    string.Equals(a.Symbol, alert.Symbol, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(a.AlertType, alert.AlertType, StringComparison.OrdinalIgnoreCase));

                if (latestSame != null &&
                    string.Equals(latestSame.ConditionFingerprint, alert.ConditionFingerprint, StringComparison.OrdinalIgnoreCase))
                {
                    alert.WasDeduplicated = true;
                    return alert;
                }

                alert.WasDeduplicated = false;
                snap.AlertHistory.Insert(0, alert);
                if (snap.AlertHistory.Count > 200)
                {
                    snap.AlertHistory = snap.AlertHistory.Take(200).ToList();
                }

                SaveSnapshot(snap);
            }

            return alert;
        }
    }
}
