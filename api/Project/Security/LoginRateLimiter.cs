using System;
using System.Collections.Concurrent;
using System.Linq;

namespace Project.Security
{
    public class RateLimitStatus
    {
        public bool IsThrottled { get; set; }
        public int RemainingAttempts { get; set; }
        public TimeSpan? RetryAfter { get; set; }
        public string Message { get; set; }
    }

    public static class LoginRateLimiter
    {
        private const int MaxFailedAttempts = 5;
        private static readonly TimeSpan WindowDuration = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);
        private const int MaxTrackedEntries = 5000;

        private class AttemptRecord
        {
            public int FailedCount;
            public DateTime FirstAttemptUtc;
            public DateTime LastAttemptUtc;
            public DateTime? LockedUntilUtc;
        }

        private static readonly ConcurrentDictionary<string, AttemptRecord> _attempts =
            new ConcurrentDictionary<string, AttemptRecord>(StringComparer.OrdinalIgnoreCase);

        private static DateTime _lastPruneUtc = DateTime.UtcNow;
        private static readonly object _pruneLock = new object();

        public static RateLimitStatus CheckRateLimit(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return new RateLimitStatus { IsThrottled = false, RemainingAttempts = MaxFailedAttempts };
            }

            PruneExpiredEntriesIfNeeded();

            DateTime now = DateTime.UtcNow;
            if (_attempts.TryGetValue(key, out AttemptRecord record))
            {
                lock (record)
                {
                    if (record.LockedUntilUtc.HasValue)
                    {
                        if (now < record.LockedUntilUtc.Value)
                        {
                            TimeSpan retryAfter = record.LockedUntilUtc.Value - now;
                            return new RateLimitStatus
                            {
                                IsThrottled = true,
                                RemainingAttempts = 0,
                                RetryAfter = retryAfter,
                                Message = $"Too many failed login attempts. Please wait {Math.Ceiling(retryAfter.TotalMinutes)} minute(s) before trying again."
                            };
                        }

                        // Lockout period has elapsed: reset record
                        record.FailedCount = 0;
                        record.LockedUntilUtc = null;
                        record.FirstAttemptUtc = now;
                    }
                    else if (now - record.FirstAttemptUtc > WindowDuration)
                    {
                        // Window expired without reaching lockout: reset window
                        record.FailedCount = 0;
                        record.FirstAttemptUtc = now;
                    }

                    int remaining = Math.Max(0, MaxFailedAttempts - record.FailedCount);
                    return new RateLimitStatus
                    {
                        IsThrottled = false,
                        RemainingAttempts = remaining
                    };
                }
            }

            return new RateLimitStatus { IsThrottled = false, RemainingAttempts = MaxFailedAttempts };
        }

        public static void RecordFailedAttempt(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
                return;

            DateTime now = DateTime.UtcNow;
            _attempts.AddOrUpdate(
                key,
                k => new AttemptRecord
                {
                    FailedCount = 1,
                    FirstAttemptUtc = now,
                    LastAttemptUtc = now,
                    LockedUntilUtc = null
                },
                (k, existing) =>
                {
                    lock (existing)
                    {
                        if (existing.LockedUntilUtc.HasValue && now < existing.LockedUntilUtc.Value)
                        {
                            return existing;
                        }

                        if (now - existing.FirstAttemptUtc > WindowDuration)
                        {
                            existing.FailedCount = 1;
                            existing.FirstAttemptUtc = now;
                            existing.LockedUntilUtc = null;
                        }
                        else
                        {
                            existing.FailedCount++;
                            if (existing.FailedCount >= MaxFailedAttempts)
                            {
                                existing.LockedUntilUtc = now.Add(LockoutDuration);
                            }
                        }
                        existing.LastAttemptUtc = now;
                        return existing;
                    }
                });
        }

        public static void RecordSuccessfulLogin(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
                return;

            _attempts.TryRemove(key, out _);
        }

        public static void ResetForTesting()
        {
            _attempts.Clear();
            _lastPruneUtc = DateTime.UtcNow;
        }

        public static int TrackedEntryCount => _attempts.Count;

        private static void PruneExpiredEntriesIfNeeded()
        {
            DateTime now = DateTime.UtcNow;
            if (now - _lastPruneUtc < TimeSpan.FromMinutes(2) && _attempts.Count < MaxTrackedEntries)
                return;

            lock (_pruneLock)
            {
                if (now - _lastPruneUtc < TimeSpan.FromMinutes(2) && _attempts.Count < MaxTrackedEntries)
                    return;

                _lastPruneUtc = now;
                var keysToRemove = _attempts
                    .Where(kvp =>
                    {
                        var rec = kvp.Value;
                        if (rec.LockedUntilUtc.HasValue)
                            return now > rec.LockedUntilUtc.Value;
                        return now - rec.LastAttemptUtc > WindowDuration;
                    })
                    .Select(kvp => kvp.Key)
                    .ToList();

                foreach (var k in keysToRemove)
                {
                    _attempts.TryRemove(k, out _);
                }

                // If still over cap due to high traffic, remove oldest
                if (_attempts.Count > MaxTrackedEntries)
                {
                    var oldestKeys = _attempts
                        .OrderBy(kvp => kvp.Value.LastAttemptUtc)
                        .Take(_attempts.Count - MaxTrackedEntries)
                        .Select(kvp => kvp.Key)
                        .ToList();

                    foreach (var k in oldestKeys)
                    {
                        _attempts.TryRemove(k, out _);
                    }
                }
            }
        }
    }
}
