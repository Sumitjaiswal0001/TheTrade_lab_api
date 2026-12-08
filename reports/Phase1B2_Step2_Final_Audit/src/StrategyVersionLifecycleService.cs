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
        LifecycleTransitionResult TransitionState(int strategyVersionId, string targetState, int actorStaffLoginId, string reasonOrNote = null, string clientIp = null);
        LifecycleTransitionResult ActivateVersion(int strategyId, int strategyVersionId, int actorStaffLoginId, string reasonOrNote = null, string clientIp = null);
        LifecycleTransitionResult PauseActiveVersion(int strategyId, int actorStaffLoginId, string reasonOrNote = null, string clientIp = null);
        bool CanModifyRules(int strategyVersionId, out string failureReason);
        LifecycleTransitionResult UpdateRules(int strategyVersionId, IEnumerable<StrategyRule> newRules, int actorStaffLoginId);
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

        /// <summary>
        /// Authoritative server-side resolution of SuperAdmin role.
        /// Verifies that:
        /// 1. StaffLogin exists and has Status == 1 (active, not disabled).
        /// 2. StaffLoginRole maps to RoleId == 1 (SuperAdmin).
        /// 3. Role exists and has Status == 1 (active role).
        /// Never trusts caller-supplied parameters; authoritatively queries the database.
        /// </summary>
        private static bool ResolveServerSideSuperAdmin(MyTradeLabContext db, int actorStaffLoginId)
        {
            if (actorStaffLoginId <= 0) return false;
            try
            {
                return db.Database.SqlQuery<int>(
                    @"SELECT slr.RoleId 
                      FROM dbo.StaffLoginRole slr
                      INNER JOIN dbo.StaffLogin sl ON slr.StaffLoginId = sl.StaffLoginId
                      INNER JOIN dbo.Role r ON slr.RoleId = r.RoleId
                      WHERE slr.StaffLoginId = @p0 
                        AND slr.RoleId = 1 
                        AND sl.Status = 1 
                        AND r.Status = 1",
                    actorStaffLoginId
                ).Any();
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Validates tenant ownership and global-template access policy.
        /// Rules:
        /// 1. SuperAdmin (RoleId == 1, active account and role) has administrative oversight over all strategies.
        /// 2. Non-admin actor must have an active StaffLogin account (Status == 1).
        /// 3. If CreatedBy IS NULL, the strategy is a System Global Template. Normal users CANNOT mutate it directly.
        /// 4. If CreatedBy is non-null, only the matching owner (CreatedBy == actorStaffLoginId) can mutate it.
        /// </summary>
        private static bool ValidateStrategyAccess(MyTradeLabContext db, Strategy strategy, int actorStaffLoginId, out string failureReason)
        {
            failureReason = null;
            if (actorStaffLoginId <= 0)
            {
                failureReason = "Unauthorized: Actor ID must be positive.";
                return false;
            }

            bool isSuperAdmin = ResolveServerSideSuperAdmin(db, actorStaffLoginId);
            if (isSuperAdmin)
            {
                return true;
            }

            // Verify non-admin actor is an active staff login
            bool isActorActive = db.Database.SqlQuery<int>(
                "SELECT StaffLoginId FROM dbo.StaffLogin WHERE StaffLoginId = @p0 AND Status = 1",
                actorStaffLoginId
            ).Any();

            if (!isActorActive)
            {
                failureReason = "Access Denied: User account is inactive or disabled.";
                return false;
            }

            // Global Template Strategy (CreatedBy IS NULL):
            // Normal users are prohibited from modifying or transitioning global templates directly.
            // They must fork/clone the template into a user-owned strategy.
            if (!strategy.CreatedBy.HasValue)
            {
                failureReason = "Access Denied: Global template strategies can only be managed by administrators. Please clone this strategy to manage your own version.";
                return false;
            }

            // User-owned Strategy:
            if (strategy.CreatedBy.Value != actorStaffLoginId)
            {
                failureReason = "Access Denied: You do not own this strategy.";
                return false;
            }

            return true;
        }

        public LifecycleTransitionResult TransitionState(int strategyVersionId, string targetState, int actorStaffLoginId, string reasonOrNote = null, string clientIp = null)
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
                // Begin atomic transaction at RepeatableRead BEFORE loading state
                using (var tx = db.Database.BeginTransaction(IsolationLevel.RepeatableRead))
                {
                    try
                    {
                        // 1. Lock the StrategyVersion row exclusively to serialize concurrent state transitions
                        var lockedState = db.Database.SqlQuery<string>(
                            "SELECT LifecycleState FROM dbo.StrategyVersion WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE StrategyVersionId = @p0",
                            strategyVersionId
                        ).FirstOrDefault();

                        if (lockedState == null)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("NOT_FOUND", $"StrategyVersion with ID {strategyVersionId} not found.", versionId: strategyVersionId);
                        }

                        // 2. Load version, strategy, and rules inside the locked transaction
                        var version = db.StrategyVersions
                            .Include(v => v.Strategy)
                            .Include(v => v.Rules)
                            .FirstOrDefault(v => v.StrategyVersionId == strategyVersionId);

                        if (version == null)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("NOT_FOUND", $"StrategyVersion with ID {strategyVersionId} not found.", versionId: strategyVersionId);
                        }

                        var strategy = version.Strategy;
                        if (strategy == null)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("STRATEGY_NOT_FOUND", "Associated Strategy record not found.", versionId: strategyVersionId);
                        }

                        // 3. Ownership and Global Template policy verification
                        if (!ValidateStrategyAccess(db, strategy, actorStaffLoginId, out string accessError))
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("FORBIDDEN", accessError, strategy.StrategyId, strategyVersionId);
                        }

                        string currentState = (version.LifecycleState ?? string.Empty).Trim().ToUpperInvariant();

                        // 4. Check terminal legacy state
                        if (currentState == StateLegacyReviewRequired)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("LEGACY_IMMUTABLE",
                                "Strategy version is in LEGACY_REVIEW_REQUIRED. Legacy versions cannot transition directly. Please create a new version through the approved strategy creation workflow.",
                                strategy.StrategyId, strategyVersionId);
                        }

                        // 5. Check legal transition matrix against the locked, authoritative state
                        if (!AllowedTransitions.TryGetValue(currentState, out var legalNextStates) || !legalNextStates.Contains(targetState))
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("ILLEGAL_TRANSITION",
                                $"Transition from '{currentState}' to '{targetState}' is not permitted by lifecycle policy.",
                                strategy.StrategyId, strategyVersionId);
                        }

                        // 6. If moving to PENDING_REVIEW, deterministic validation MUST pass
                        if (targetState == StatePendingReview)
                        {
                            var valResult = _validator.ValidateVersion(version);
                            if (!valResult.IsValid)
                            {
                                tx.Rollback();
                                return LifecycleTransitionResult.Failure("VALIDATION_FAILED",
                                    $"Cannot submit for review: Strategy version has {valResult.Errors.Count} validation error(s).",
                                    strategy.StrategyId, strategyVersionId, valResult);
                            }
                        }

                        // 7. If moving to ACTIVE, hand off to ActivateVersion's specialized multi-entity transaction
                        if (targetState == StateActive)
                        {
                            tx.Rollback();
                            return ActivateVersion(strategy.StrategyId, strategyVersionId, actorStaffLoginId, reasonOrNote, clientIp);
                        }

                        // 8. Apply transition and update approval metadata
                        version.LifecycleState = targetState;
                        version.UpdatedBy = actorStaffLoginId;
                        version.UpdatedAtUtc = DateTime.UtcNow;

                        if (targetState == StateApproved)
                        {
                            version.ApprovedBy = actorStaffLoginId;
                            version.ApprovedAtUtc = DateTime.UtcNow;
                        }

                        // 9. Write audit record atomically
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
                        return LifecycleTransitionResult.Failure("TRANSACTION_FAILED", $"Lifecycle transition failed: {ex.Message}", versionId: strategyVersionId);
                    }
                }
            }
        }

        public LifecycleTransitionResult ActivateVersion(int strategyId, int strategyVersionId, int actorStaffLoginId, string reasonOrNote = null, string clientIp = null)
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
                        // 1. DETERMINISTIC CONCURRENCY SERIALIZATION:
                        // Lock the parent Strategy row exclusively with UPDLOCK, ROWLOCK, HOLDLOCK.
                        // This serializes all activation and pause operations for this Strategy.
                        var lockedStrategyId = db.Database.SqlQuery<int>(
                            "SELECT StrategyId FROM dbo.Strategy WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE StrategyId = @p0",
                            strategyId
                        ).FirstOrDefault();

                        if (lockedStrategyId == 0)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("STRATEGY_NOT_FOUND", $"Strategy with ID {strategyId} not found.", strategyId, strategyVersionId);
                        }

                        var strategy = db.Strategies.FirstOrDefault(s => s.StrategyId == strategyId);
                        if (strategy == null)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("STRATEGY_NOT_FOUND", $"Strategy with ID {strategyId} not found.", strategyId, strategyVersionId);
                        }

                        // 2. Ownership & Global Template policy verification
                        if (!ValidateStrategyAccess(db, strategy, actorStaffLoginId, out string accessError))
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("FORBIDDEN", accessError, strategyId, strategyVersionId);
                        }

                        // 3. Lock target StrategyVersion row
                        var lockedTargetState = db.Database.SqlQuery<string>(
                            "SELECT LifecycleState FROM dbo.StrategyVersion WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE StrategyVersionId = @p0",
                            strategyVersionId
                        ).FirstOrDefault();

                        if (lockedTargetState == null)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("VERSION_NOT_FOUND", $"StrategyVersion with ID {strategyVersionId} not found.", strategyId, strategyVersionId);
                        }

                        var targetVersion = db.StrategyVersions
                            .Include(v => v.Rules)
                            .FirstOrDefault(v => v.StrategyVersionId == strategyVersionId);

                        if (targetVersion == null)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("VERSION_NOT_FOUND", $"StrategyVersion with ID {strategyVersionId} not found.", strategyId, strategyVersionId);
                        }

                        // 4. Verify target version belongs to this strategy
                        if (targetVersion.StrategyId != strategyId)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("VERSION_MISMATCH",
                                $"Version {strategyVersionId} belongs to Strategy {targetVersion.StrategyId}, not Strategy {strategyId}.",
                                strategyId, strategyVersionId);
                        }

                        string currentTargetState = (targetVersion.LifecycleState ?? string.Empty).Trim().ToUpperInvariant();

                        // 5. Only APPROVED or PAUSED versions can become ACTIVE
                        if (currentTargetState != StateApproved && currentTargetState != StatePaused)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("ILLEGAL_ACTIVATION_STATE",
                                $"Only versions in APPROVED or PAUSED state can be activated. Current state is '{currentTargetState}'.",
                                strategyId, strategyVersionId);
                        }

                        // 6. Re-run deterministic rule validation
                        var valResult = _validator.ValidateVersion(targetVersion);
                        if (!valResult.IsValid)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("VALIDATION_FAILED",
                                $"Cannot activate: Version has {valResult.Errors.Count} rule validation error(s).",
                                strategyId, strategyVersionId, valResult);
                        }

                        if (valResult.UnsupportedRules.Count > 0)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("UNSUPPORTED_RULES",
                                $"Cannot activate: Version contains unsupported rule types: {string.Join(", ", valResult.UnsupportedRules)}.",
                                strategyId, strategyVersionId, valResult);
                        }

                        var nowUtc = DateTime.UtcNow;

                        // 7. Find any existing active version(s) for this Strategy and supersede them
                        var existingActive = db.StrategyVersions
                            .Where(v => v.StrategyId == strategyId && v.LifecycleState == StateActive && v.StrategyVersionId != strategyVersionId)
                            .ToList();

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

                        // 8. Activate target version
                        targetVersion.LifecycleState = StateActive;
                        targetVersion.ActivatedAtUtc = nowUtc;
                        targetVersion.UpdatedBy = actorStaffLoginId;
                        targetVersion.UpdatedAtUtc = nowUtc;

                        // 9. Update Strategy.ActiveVersionId pointer atomically
                        strategy.ActiveVersionId = targetVersion.StrategyVersionId;
                        strategy.UpdatedBy = actorStaffLoginId;
                        strategy.UpdatedDate = nowUtc;

                        // 10. Write audit record for activation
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

        public LifecycleTransitionResult PauseActiveVersion(int strategyId, int actorStaffLoginId, string reasonOrNote = null, string clientIp = null)
        {
            if (strategyId <= 0)
                return LifecycleTransitionResult.Failure("INVALID_ID", "StrategyId must be positive.");

            if (actorStaffLoginId <= 0)
                return LifecycleTransitionResult.Failure("UNAUTHORIZED", "Actor must be an authenticated user.");

            using (var db = _contextFactory())
            {
                using (var tx = db.Database.BeginTransaction(IsolationLevel.RepeatableRead))
                {
                    try
                    {
                        // 1. Lock parent strategy exclusively to serialize concurrent operations
                        var lockedStrategyId = db.Database.SqlQuery<int>(
                            "SELECT StrategyId FROM dbo.Strategy WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE StrategyId = @p0",
                            strategyId
                        ).FirstOrDefault();

                        if (lockedStrategyId == 0)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("STRATEGY_NOT_FOUND", $"Strategy with ID {strategyId} not found.", strategyId);
                        }

                        var strategy = db.Strategies.FirstOrDefault(s => s.StrategyId == strategyId);
                        if (strategy == null)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("STRATEGY_NOT_FOUND", $"Strategy with ID {strategyId} not found.", strategyId);
                        }

                        // 2. Ownership & Global Template policy verification
                        if (!ValidateStrategyAccess(db, strategy, actorStaffLoginId, out string accessError))
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("FORBIDDEN", accessError, strategyId);
                        }

                        if (!strategy.ActiveVersionId.HasValue)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("NO_ACTIVE_VERSION", "No active version is currently assigned to this strategy.", strategyId);
                        }

                        int activeVersionId = strategy.ActiveVersionId.Value;

                        // Lock the active version row
                        var lockedActiveState = db.Database.SqlQuery<string>(
                            "SELECT LifecycleState FROM dbo.StrategyVersion WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE StrategyVersionId = @p0",
                            activeVersionId
                        ).FirstOrDefault();

                        var activeVersion = db.StrategyVersions.FirstOrDefault(v => v.StrategyVersionId == activeVersionId);

                        if (activeVersion == null)
                        {
                            strategy.ActiveVersionId = null;
                            db.SaveChanges();
                            tx.Commit();
                            return LifecycleTransitionResult.Failure("ACTIVE_VERSION_MISSING", "ActiveVersion record was missing. Pointer cleared.", strategyId, activeVersionId);
                        }

                        var nowUtc = DateTime.UtcNow;

                        // 3. Pause active version
                        activeVersion.LifecycleState = StatePaused;
                        activeVersion.UpdatedBy = actorStaffLoginId;
                        activeVersion.UpdatedAtUtc = nowUtc;

                        // 4. Clear strategy active version pointer
                        strategy.ActiveVersionId = null;
                        strategy.UpdatedBy = actorStaffLoginId;
                        strategy.UpdatedDate = nowUtc;

                        // 5. Write audit row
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

        public LifecycleTransitionResult UpdateRules(int strategyVersionId, IEnumerable<StrategyRule> newRules, int actorStaffLoginId)
        {
            if (strategyVersionId <= 0)
                return LifecycleTransitionResult.Failure("INVALID_ID", "StrategyVersionId must be positive.");

            if (actorStaffLoginId <= 0)
                return LifecycleTransitionResult.Failure("UNAUTHORIZED", "Actor must be an authenticated user.");

            using (var db = _contextFactory())
            {
                // 1. Begin atomic transaction BEFORE checking authoritative state
                using (var tx = db.Database.BeginTransaction(IsolationLevel.RepeatableRead))
                {
                    try
                    {
                        // 2. Lock the StrategyVersion row exclusively with UPDLOCK, ROWLOCK, HOLDLOCK
                        var lockedVersionState = db.Database.SqlQuery<string>(
                            "SELECT LifecycleState FROM dbo.StrategyVersion WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE StrategyVersionId = @p0",
                            strategyVersionId
                        ).FirstOrDefault();

                        if (lockedVersionState == null)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("VERSION_NOT_FOUND", $"StrategyVersion with ID {strategyVersionId} not found.", versionId: strategyVersionId);
                        }

                        // 3. Load version, strategy, and rules inside the locked transaction
                        var version = db.StrategyVersions
                            .Include(v => v.Strategy)
                            .Include(v => v.Rules)
                            .FirstOrDefault(v => v.StrategyVersionId == strategyVersionId);

                        if (version == null)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("VERSION_NOT_FOUND", $"StrategyVersion with ID {strategyVersionId} not found.", versionId: strategyVersionId);
                        }

                        var strategy = version.Strategy;
                        if (strategy == null)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("STRATEGY_NOT_FOUND", "Associated Strategy record not found.", versionId: strategyVersionId);
                        }

                        // 4. Ownership & Global Template policy verification
                        if (!ValidateStrategyAccess(db, strategy, actorStaffLoginId, out string accessError))
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("FORBIDDEN", accessError, strategy.StrategyId, strategyVersionId);
                        }

                        // 5. Verify authoritative state is still DRAFT inside the locked transaction
                        string state = (version.LifecycleState ?? string.Empty).Trim().ToUpperInvariant();
                        if (state != StateDraft)
                        {
                            tx.Rollback();
                            return LifecycleTransitionResult.Failure("RULE_IMMUTABILITY_VIOLATION",
                                $"Rules cannot be modified when version is in '{state}' state. Only DRAFT versions can be modified.",
                                strategy.StrategyId, strategyVersionId);
                        }

                        // 6. Delete existing rules and insert replacement rules
                        var existingRules = db.StrategyRules.Where(r => r.StrategyVersionId == strategyVersionId).ToList();
                        db.StrategyRules.RemoveRange(existingRules);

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

                        return LifecycleTransitionResult.Success(strategy.StrategyId, strategyVersionId, state, state, "Rules updated successfully.");
                    }
                    catch (Exception ex)
                    {
                        tx.Rollback();
                        return LifecycleTransitionResult.Failure("RULE_UPDATE_FAILED", $"Failed to update rules: {ex.Message}", versionId: strategyVersionId);
                    }
                }
            }
        }
    }
}
