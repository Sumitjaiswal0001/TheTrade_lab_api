using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Entity;
using System.Linq;
using Project;

namespace ProjectAPI.Services.StrategyGuardian
{
    public class LifecycleTransitionResult
    {
        public bool IsSuccess { get; set; }
        public string ErrorCode { get; set; }
        public string Message { get; set; }
        public string FromState { get; set; }
        public string ToState { get; set; }
        public int StrategyVersionId { get; set; }
        public int StrategyId { get; set; }
        public StrategyValidationResult ValidationResult { get; set; }

        public static LifecycleTransitionResult Success(int strategyId, int versionId, string fromState, string toState, string message = null)
        {
            return new LifecycleTransitionResult
            {
                IsSuccess = true,
                StrategyId = strategyId,
                StrategyVersionId = versionId,
                FromState = fromState,
                ToState = toState,
                Message = message ?? $"Successfully transitioned from {fromState} to {toState}."
            };
        }

        public static LifecycleTransitionResult Failure(string errorCode, string message, int strategyId = 0, int versionId = 0, StrategyValidationResult validationResult = null)
        {
            return new LifecycleTransitionResult
            {
                IsSuccess = false,
                ErrorCode = errorCode,
                Message = message,
                StrategyId = strategyId,
                StrategyVersionId = versionId,
                ValidationResult = validationResult
            };
        }
    }

    public interface IStrategyVersionLifecycleService
    {
        LifecycleTransitionResult TransitionState(int strategyVersionId, string targetState, int actorStaffLoginId, string reasonOrNote = null, string clientIp = null, bool isSuperAdmin = false);
        LifecycleTransitionResult ActivateVersion(int strategyId, int strategyVersionId, int actorStaffLoginId, string reasonOrNote = null, string clientIp = null, bool isSuperAdmin = false);
        LifecycleTransitionResult PauseActiveVersion(int strategyId, int actorStaffLoginId, string reasonOrNote = null, string clientIp = null, bool isSuperAdmin = false);
        bool CanModifyRules(int strategyVersionId, out string failureReason);
        LifecycleTransitionResult UpdateRules(int strategyVersionId, IEnumerable<StrategyRule> newRules, int actorStaffLoginId, bool isSuperAdmin = false);
    }

    public class StrategyVersionLifecycleService : IStrategyVersionLifecycleService
    {
        private readonly Func<MyTradeLabContext> _contextFactory;
        private readonly IStrategyRuleValidator _validator;

        public StrategyVersionLifecycleService(Func<MyTradeLabContext> contextFactory = null, IStrategyRuleValidator validator = null)
        {
            _contextFactory = contextFactory ?? (() => new MyTradeLabContext());
            _validator = validator ?? StrategyRuleValidator.Instance;
        }

        public static readonly string StateDraft = "DRAFT";
        public static readonly string StatePendingReview = "PENDING_REVIEW";
        public static readonly string StateApproved = "APPROVED";
        public static readonly string StateActive = "ACTIVE";
        public static readonly string StateSuperseded = "SUPERSEDED";
        public static readonly string StatePaused = "PAUSED";
        public static readonly string StateArchived = "ARCHIVED";
        public static readonly string StateLegacyReviewRequired = "LEGACY_REVIEW_REQUIRED";

        // Permitted direct state transitions
        private static readonly Dictionary<string, HashSet<string>> AllowedTransitions =
            new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
            {
                { StateDraft, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { StatePendingReview, StateArchived } },
                { StatePendingReview, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { StateApproved, StateDraft, StateArchived } },
                { StateApproved, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { StateActive, StateArchived } },
                { StateActive, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { StatePaused, StateSuperseded } },
                { StatePaused, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { StateActive, StateArchived } },
                { StateSuperseded, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { } }, // Terminal
                { StateArchived, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { } }, // Terminal
                { StateLegacyReviewRequired, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { } } // Terminal legacy: must clone/create new version
            };

        public LifecycleTransitionResult TransitionState(int strategyVersionId, string targetState, int actorStaffLoginId, string reasonOrNote = null, string clientIp = null, bool isSuperAdmin = false)
        {
            if (strategyVersionId <= 0)
                return LifecycleTransitionResult.Failure("INVALID_ID", "StrategyVersionId must be greater than zero.");

            if (actorStaffLoginId <= 0)
                return LifecycleTransitionResult.Failure("UNAUTHORIZED", "Actor must be an authenticated user.");

            if (string.IsNullOrWhiteSpace(targetState))
                return LifecycleTransitionResult.Failure("INVALID_TARGET_STATE", "Target lifecycle state is required.");

            targetState = targetState.Trim().ToUpperInvariant();

            using (var db = _contextFactory())
            {
                var version = db.StrategyVersions
                    .Include(v => v.Strategy)
                    .Include(v => v.Rules)
                    .FirstOrDefault(v => v.StrategyVersionId == strategyVersionId);

                if (version == null)
                    return LifecycleTransitionResult.Failure("NOT_FOUND", $"StrategyVersion with ID {strategyVersionId} not found.", versionId: strategyVersionId);

                var strategy = version.Strategy;
                if (strategy == null)
                    return LifecycleTransitionResult.Failure("STRATEGY_NOT_FOUND", "Associated Strategy record not found.", versionId: strategyVersionId);

                // Ownership verification
                if (!isSuperAdmin && strategy.CreatedBy.HasValue && strategy.CreatedBy.Value != actorStaffLoginId)
                {
                    return LifecycleTransitionResult.Failure("FORBIDDEN", "Access Denied: You do not own this strategy.", strategy.StrategyId, strategyVersionId);
                }

                string currentState = (version.LifecycleState ?? string.Empty).Trim().ToUpperInvariant();

                // Check terminal legacy state
                if (currentState == StateLegacyReviewRequired)
                {
                    return LifecycleTransitionResult.Failure("LEGACY_IMMUTABLE",
                        "Strategy version is in LEGACY_REVIEW_REQUIRED. Legacy versions cannot transition directly. Please create a new version through the approved strategy creation workflow.",
                        strategy.StrategyId, strategyVersionId);
                }

                // Check legal transition matrix
                if (!AllowedTransitions.TryGetValue(currentState, out var legalNextStates) || !legalNextStates.Contains(targetState))
                {
                    return LifecycleTransitionResult.Failure("ILLEGAL_TRANSITION",
                        $"Transition from '{currentState}' to '{targetState}' is not permitted by lifecycle policy.",
                        strategy.StrategyId, strategyVersionId);
                }

                // If moving to PENDING_REVIEW, deterministic validation MUST pass
                if (targetState == StatePendingReview)
                {
                    var valResult = _validator.ValidateVersion(version);
                    if (!valResult.IsValid)
                    {
                        return LifecycleTransitionResult.Failure("VALIDATION_FAILED",
                            $"Cannot submit for review: Strategy version has {valResult.Errors.Count} validation error(s).",
                            strategy.StrategyId, strategyVersionId, valResult);
                    }
                }

                // If moving to ACTIVE, route to ActivateVersion for atomic pointer management
                if (targetState == StateActive)
                {
                    return ActivateVersion(strategy.StrategyId, strategyVersionId, actorStaffLoginId, reasonOrNote, clientIp, isSuperAdmin);
                }

                // Execute transition inside atomic transaction
                using (var tx = db.Database.BeginTransaction(IsolationLevel.ReadCommitted))
                {
                    try
                    {
                        version.LifecycleState = targetState;
                        version.UpdatedBy = actorStaffLoginId;
                        version.UpdatedAtUtc = DateTime.UtcNow;

                        if (targetState == StateApproved)
                        {
                            version.ApprovedBy = actorStaffLoginId;
                            version.ApprovedAtUtc = DateTime.UtcNow;
                        }

                        // Write audit record
                        var audit = new StrategyVersionAudit
                        {
                            StrategyVersionId = strategyVersionId,
                            FromState = currentState,
                            ToState = targetState,
                            ActionBy = actorStaffLoginId,
                            ActionAtUtc = DateTime.UtcNow,
                            ReasonOrNote = reasonOrNote ?? $"Transitioned from {currentState} to {targetState}",
                            ClientIp = clientIp
                        };
                        db.StrategyVersionAudits.Add(audit);

                        db.SaveChanges();
                        tx.Commit();

                        return LifecycleTransitionResult.Success(strategy.StrategyId, strategyVersionId, currentState, targetState);
                    }
                    catch (Exception ex)
                    {
                        tx.Rollback();
                        return LifecycleTransitionResult.Failure("TRANSACTION_FAILED", $"Lifecycle transition failed: {ex.Message}", strategy.StrategyId, strategyVersionId);
                    }
                }
            }
        }

        public LifecycleTransitionResult ActivateVersion(int strategyId, int strategyVersionId, int actorStaffLoginId, string reasonOrNote = null, string clientIp = null, bool isSuperAdmin = false)
        {
            if (strategyId <= 0 || strategyVersionId <= 0)
                return LifecycleTransitionResult.Failure("INVALID_ID", "StrategyId and StrategyVersionId must be positive.");

            if (actorStaffLoginId <= 0)
                return LifecycleTransitionResult.Failure("UNAUTHORIZED", "Actor must be an authenticated user.");

            using (var db = _contextFactory())
            {
                using (var tx = db.Database.BeginTransaction(IsolationLevel.RepeatableRead))
                {
                    try
                    {
                        var strategy = db.Strategies.FirstOrDefault(s => s.StrategyId == strategyId);
                        if (strategy == null)
                            return LifecycleTransitionResult.Failure("STRATEGY_NOT_FOUND", $"Strategy with ID {strategyId} not found.", strategyId, strategyVersionId);

                        // Ownership validation
                        if (!isSuperAdmin && strategy.CreatedBy.HasValue && strategy.CreatedBy.Value != actorStaffLoginId)
                        {
                            return LifecycleTransitionResult.Failure("FORBIDDEN", "Access Denied: You do not own this strategy.", strategyId, strategyVersionId);
                        }

                        var targetVersion = db.StrategyVersions
                            .Include(v => v.Rules)
                            .FirstOrDefault(v => v.StrategyVersionId == strategyVersionId);

                        if (targetVersion == null)
                            return LifecycleTransitionResult.Failure("VERSION_NOT_FOUND", $"StrategyVersion with ID {strategyVersionId} not found.", strategyId, strategyVersionId);

                        // Verify target version belongs to this strategy
                        if (targetVersion.StrategyId != strategyId)
                        {
                            return LifecycleTransitionResult.Failure("VERSION_MISMATCH",
                                $"Version {strategyVersionId} belongs to Strategy {targetVersion.StrategyId}, not Strategy {strategyId}.",
                                strategyId, strategyVersionId);
                        }

                        string currentTargetState = (targetVersion.LifecycleState ?? string.Empty).Trim().ToUpperInvariant();

                        // Only APPROVED or PAUSED versions can become ACTIVE
                        if (currentTargetState != StateApproved && currentTargetState != StatePaused)
                        {
                            return LifecycleTransitionResult.Failure("ILLEGAL_ACTIVATION_STATE",
                                $"Only versions in APPROVED or PAUSED state can be activated. Current state is '{currentTargetState}'.",
                                strategyId, strategyVersionId);
                        }

                        // Re-run deterministic rule validation to guarantee execution integrity
                        var valResult = _validator.ValidateVersion(targetVersion);
                        if (!valResult.IsValid)
                        {
                            return LifecycleTransitionResult.Failure("VALIDATION_FAILED",
                                $"Cannot activate: Version has {valResult.Errors.Count} rule validation error(s).",
                                strategyId, strategyVersionId, valResult);
                        }

                        if (valResult.UnsupportedRules.Count > 0)
                        {
                            return LifecycleTransitionResult.Failure("UNSUPPORTED_RULES",
                                $"Cannot activate: Version contains unsupported rule types: {string.Join(", ", valResult.UnsupportedRules)}.",
                                strategyId, strategyVersionId, valResult);
                        }

                        // Find existing active version for this Strategy, if any
                        var existingActive = db.StrategyVersions
                            .Where(v => v.StrategyId == strategyId && v.LifecycleState == StateActive && v.StrategyVersionId != strategyVersionId)
                            .ToList();

                        var nowUtc = DateTime.UtcNow;

                        // Supersede existing active version(s) for this strategy
                        foreach (var prevActive in existingActive)
                        {
                            prevActive.LifecycleState = StateSuperseded;
                            prevActive.SupersededAtUtc = nowUtc;
                            prevActive.UpdatedBy = actorStaffLoginId;
                            prevActive.UpdatedAtUtc = nowUtc;

                            db.StrategyVersionAudits.Add(new StrategyVersionAudit
                            {
                                StrategyVersionId = prevActive.StrategyVersionId,
                                FromState = StateActive,
                                ToState = StateSuperseded,
                                ActionBy = actorStaffLoginId,
                                ActionAtUtc = nowUtc,
                                ReasonOrNote = $"Superseded by activation of Version {targetVersion.VersionNumber} (ID: {strategyVersionId}).",
                                ClientIp = clientIp
                            });
                        }

                        // Activate target version
                        targetVersion.LifecycleState = StateActive;
                        targetVersion.ActivatedAtUtc = nowUtc;
                        targetVersion.UpdatedBy = actorStaffLoginId;
                        targetVersion.UpdatedAtUtc = nowUtc;

                        // Update Strategy.ActiveVersionId pointer atomically
                        strategy.ActiveVersionId = targetVersion.StrategyVersionId;
                        strategy.UpdatedBy = actorStaffLoginId;
                        strategy.UpdatedDate = nowUtc;

                        // Write audit record for activation
                        db.StrategyVersionAudits.Add(new StrategyVersionAudit
                        {
                            StrategyVersionId = targetVersion.StrategyVersionId,
                            FromState = currentTargetState,
                            ToState = StateActive,
                            ActionBy = actorStaffLoginId,
                            ActionAtUtc = nowUtc,
                            ReasonOrNote = reasonOrNote ?? $"Strategy Version {targetVersion.VersionNumber} activated.",
                            ClientIp = clientIp
                        });

                        db.SaveChanges();
                        tx.Commit();

                        return LifecycleTransitionResult.Success(strategyId, strategyVersionId, currentTargetState, StateActive,
                            $"Strategy Version {targetVersion.VersionNumber} successfully activated.");
                    }
                    catch (Exception ex)
                    {
                        tx.Rollback();
                        return LifecycleTransitionResult.Failure("ACTIVATION_FAILED", $"Activation transaction failed: {ex.Message}", strategyId, strategyVersionId);
                    }
                }
            }
        }

        public LifecycleTransitionResult PauseActiveVersion(int strategyId, int actorStaffLoginId, string reasonOrNote = null, string clientIp = null, bool isSuperAdmin = false)
        {
            if (strategyId <= 0)
                return LifecycleTransitionResult.Failure("INVALID_ID", "StrategyId must be positive.");

            if (actorStaffLoginId <= 0)
                return LifecycleTransitionResult.Failure("UNAUTHORIZED", "Actor must be an authenticated user.");

            using (var db = _contextFactory())
            {
                using (var tx = db.Database.BeginTransaction(IsolationLevel.ReadCommitted))
                {
                    try
                    {
                        var strategy = db.Strategies.FirstOrDefault(s => s.StrategyId == strategyId);
                        if (strategy == null)
                            return LifecycleTransitionResult.Failure("STRATEGY_NOT_FOUND", $"Strategy with ID {strategyId} not found.", strategyId);

                        // Ownership validation
                        if (!isSuperAdmin && strategy.CreatedBy.HasValue && strategy.CreatedBy.Value != actorStaffLoginId)
                        {
                            return LifecycleTransitionResult.Failure("FORBIDDEN", "Access Denied: You do not own this strategy.", strategyId);
                        }

                        if (!strategy.ActiveVersionId.HasValue)
                        {
                            return LifecycleTransitionResult.Failure("NO_ACTIVE_VERSION", "No active version is currently assigned to this strategy.", strategyId);
                        }

                        int activeVersionId = strategy.ActiveVersionId.Value;
                        var activeVersion = db.StrategyVersions.FirstOrDefault(v => v.StrategyVersionId == activeVersionId);

                        if (activeVersion == null)
                        {
                            // Clear corrupted pointer if version missing
                            strategy.ActiveVersionId = null;
                            db.SaveChanges();
                            tx.Commit();
                            return LifecycleTransitionResult.Failure("ACTIVE_VERSION_MISSING", "ActiveVersion record was missing. Pointer cleared.", strategyId, activeVersionId);
                        }

                        var nowUtc = DateTime.UtcNow;

                        // Pause version
                        activeVersion.LifecycleState = StatePaused;
                        activeVersion.UpdatedBy = actorStaffLoginId;
                        activeVersion.UpdatedAtUtc = nowUtc;

                        // Clear strategy active version pointer
                        strategy.ActiveVersionId = null;
                        strategy.UpdatedBy = actorStaffLoginId;
                        strategy.UpdatedDate = nowUtc;

                        // Write audit row
                        db.StrategyVersionAudits.Add(new StrategyVersionAudit
                        {
                            StrategyVersionId = activeVersion.StrategyVersionId,
                            FromState = StateActive,
                            ToState = StatePaused,
                            ActionBy = actorStaffLoginId,
                            ActionAtUtc = nowUtc,
                            ReasonOrNote = reasonOrNote ?? "Strategy paused by user.",
                            ClientIp = clientIp
                        });

                        db.SaveChanges();
                        tx.Commit();

                        return LifecycleTransitionResult.Success(strategyId, activeVersionId, StateActive, StatePaused, "Active strategy successfully paused.");
                    }
                    catch (Exception ex)
                    {
                        tx.Rollback();
                        return LifecycleTransitionResult.Failure("PAUSE_FAILED", $"Pause transaction failed: {ex.Message}", strategyId);
                    }
                }
            }
        }

        public bool CanModifyRules(int strategyVersionId, out string failureReason)
        {
            failureReason = null;
            if (strategyVersionId <= 0)
            {
                failureReason = "Invalid strategy version ID.";
                return false;
            }

            using (var db = _contextFactory())
            {
                var version = db.StrategyVersions.FirstOrDefault(v => v.StrategyVersionId == strategyVersionId);
                if (version == null)
                {
                    failureReason = $"StrategyVersion with ID {strategyVersionId} not found.";
                    return false;
                }

                string state = (version.LifecycleState ?? string.Empty).Trim().ToUpperInvariant();
                if (state != StateDraft)
                {
                    failureReason = $"Rules cannot be modified when version is in '{state}' state. Only DRAFT versions are editable.";
                    return false;
                }

                return true;
            }
        }

        public LifecycleTransitionResult UpdateRules(int strategyVersionId, IEnumerable<StrategyRule> newRules, int actorStaffLoginId, bool isSuperAdmin = false)
        {
            if (strategyVersionId <= 0)
                return LifecycleTransitionResult.Failure("INVALID_ID", "StrategyVersionId must be positive.");

            if (actorStaffLoginId <= 0)
                return LifecycleTransitionResult.Failure("UNAUTHORIZED", "Actor must be an authenticated user.");

            using (var db = _contextFactory())
            {
                var version = db.StrategyVersions
                    .Include(v => v.Strategy)
                    .Include(v => v.Rules)
                    .FirstOrDefault(v => v.StrategyVersionId == strategyVersionId);

                if (version == null)
                    return LifecycleTransitionResult.Failure("VERSION_NOT_FOUND", $"StrategyVersion with ID {strategyVersionId} not found.", versionId: strategyVersionId);

                var strategy = version.Strategy;
                if (!isSuperAdmin && strategy != null && strategy.CreatedBy.HasValue && strategy.CreatedBy.Value != actorStaffLoginId)
                {
                    return LifecycleTransitionResult.Failure("FORBIDDEN", "Access Denied: You do not own this strategy.", strategy.StrategyId, strategyVersionId);
                }

                string state = (version.LifecycleState ?? string.Empty).Trim().ToUpperInvariant();
                if (state != StateDraft)
                {
                    return LifecycleTransitionResult.Failure("RULE_IMMUTABILITY_VIOLATION",
                        $"Rules cannot be modified when version is in '{state}' state. Only DRAFT versions can be modified.",
                        strategy?.StrategyId ?? 0, strategyVersionId);
                }

                using (var tx = db.Database.BeginTransaction(IsolationLevel.ReadCommitted))
                {
                    try
                    {
                        // Remove existing rules
                        var existingRules = db.StrategyRules.Where(r => r.StrategyVersionId == strategyVersionId).ToList();
                        db.StrategyRules.RemoveRange(existingRules);

                        // Add new rules
                        if (newRules != null)
                        {
                            int sequence = 1;
                            foreach (var r in newRules)
                            {
                                r.StrategyVersionId = strategyVersionId;
                                if (r.EvaluationOrder == 0)
                                {
                                    r.EvaluationOrder = sequence;
                                }
                                db.StrategyRules.Add(r);
                                sequence++;
                            }
                        }

                        version.UpdatedBy = actorStaffLoginId;
                        version.UpdatedAtUtc = DateTime.UtcNow;

                        db.SaveChanges();
                        tx.Commit();

                        return LifecycleTransitionResult.Success(strategy?.StrategyId ?? 0, strategyVersionId, state, state, "Rules updated successfully.");
                    }
                    catch (Exception ex)
                    {
                        tx.Rollback();
                        return LifecycleTransitionResult.Failure("RULE_UPDATE_FAILED", $"Failed to update rules: {ex.Message}", strategy?.StrategyId ?? 0, strategyVersionId);
                    }
                }
            }
        }
    }
}
