-- ============================================================================
-- SCRIPT: 20261122_AuditStrategyActiveVersionIdIntegrity.sql
-- DESCRIPTION: Audits and enforces referential integrity between dbo.Strategy 
--              and dbo.StrategyVersion.
-- RULES:
-- 1. Verifies that s.ActiveVersionId points to an existing StrategyVersion record.
-- 2. Verifies that sv.StrategyId == s.StrategyId (no cross-strategy linking).
-- 3. If ActiveVersionId is NULL or invalid, resolves to the active/latest version
--    belonging to that strategy.
-- 4. Never assumes StrategyId == StrategyVersionId.
-- ============================================================================

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

PRINT 'Starting Strategy ActiveVersionId integrity audit...';

-- 1. Identify any discrepancies or orphaned pointers
SELECT 
    s.StrategyId,
    s.Name AS StrategyName,
    s.ActiveVersionId,
    sv.StrategyVersionId AS ResolvedVersionId,
    sv.StrategyId AS VersionStrategyId,
    sv.VersionNumber,
    sv.LifecycleState,
    CASE 
        WHEN s.ActiveVersionId IS NULL THEN 'MISSING_ACTIVE_VERSION'
        WHEN sv.StrategyVersionId IS NULL THEN 'ORPHANED_VERSION_REFERENCE'
        WHEN sv.StrategyId <> s.StrategyId THEN 'CROSS_STRATEGY_MISMATCH'
        ELSE 'VALID_INTEGRITY'
    END AS IntegrityStatus
FROM dbo.Strategy s
LEFT JOIN dbo.StrategyVersion sv ON s.ActiveVersionId = sv.StrategyVersionId;

-- 2. Safely correct any strategies with NULL or mismatched ActiveVersionId
-- Resolves to the latest valid StrategyVersion belonging to that specific Strategy.
UPDATE s
SET s.ActiveVersionId = latestVer.StrategyVersionId
FROM dbo.Strategy s
CROSS APPLY (
    SELECT TOP 1 sv.StrategyVersionId
    FROM dbo.StrategyVersion sv
    WHERE sv.StrategyId = s.StrategyId
    ORDER BY 
        CASE WHEN sv.LifecycleState = 'ACTIVE' THEN 0 ELSE 1 END,
        sv.VersionNumber DESC,
        sv.CreatedAtUtc DESC
) latestVer
WHERE s.ActiveVersionId IS NULL 
   OR NOT EXISTS (
       SELECT 1 FROM dbo.StrategyVersion sv2 
       WHERE sv2.StrategyVersionId = s.ActiveVersionId 
         AND sv2.StrategyId = s.StrategyId
   );

PRINT 'Strategy ActiveVersionId integrity audit completed successfully.';
