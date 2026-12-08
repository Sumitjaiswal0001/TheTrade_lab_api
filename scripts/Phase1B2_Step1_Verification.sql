-- ============================================================================
-- SCRIPT: Phase1B2_Step1_Verification.sql
-- DESCRIPTION: Verification script for Phase 1B.2 Step 1 Migration
--              - Validates table existence and column specifications
--              - Validates primary keys, foreign keys, unique constraints, and indexes
--              - Validates legacy strategy backfill records and audit trails
-- AUTHOR: Quantitative Systems & ASP.NET Security Architect
-- DATE: November 18, 2026
-- TARGET: SQL Server 2019 / Express (.\SQLEXPRESS01)
-- ============================================================================

SET NOCOUNT ON;

PRINT '============================================================================';
PRINT 'PHASE 1B.2 STEP 1 MIGRATION VERIFICATION AUDIT';
PRINT 'DATABASE: ' + DB_NAME();
PRINT 'SERVER:   ' + @@SERVERNAME;
PRINT 'TIMESTAMP:' + CONVERT(NVARCHAR(30), SYSUTCDATETIME(), 120) + ' UTC';
PRINT '============================================================================';

-- 1. Table existence check
SELECT 
    t.name AS TableName,
    t.create_date AS CreatedDate,
    p.rows AS RowCounts
FROM sys.tables t
INNER JOIN sys.partitions p ON t.object_id = p.object_id AND p.index_id IN (0, 1)
WHERE t.name IN ('Strategy', 'StrategyVersion', 'StrategyRule', 'StrategyVersionAudit', 'StrategyInterpretationLog')
ORDER BY t.name;

-- 2. Check ActiveVersionId column on dbo.Strategy
SELECT 
    c.COLUMN_NAME, 
    c.DATA_TYPE, 
    c.IS_NULLABLE
FROM INFORMATION_SCHEMA.COLUMNS c
WHERE c.TABLE_NAME = 'Strategy' AND c.COLUMN_NAME = 'ActiveVersionId';

-- 3. Check Foreign Keys on new tables
SELECT 
    fk.name AS ForeignKeyName,
    OBJECT_NAME(fk.parent_object_id) AS ParentTable,
    COL_NAME(fkc.parent_object_id, fkc.parent_column_id) AS ParentColumn,
    OBJECT_NAME(fk.referenced_object_id) AS ReferencedTable,
    COL_NAME(fkc.referenced_object_id, fkc.referenced_column_id) AS ReferencedColumn
FROM sys.foreign_keys fk
INNER JOIN sys.foreign_key_columns fkc ON fk.object_id = fkc.constraint_object_id
WHERE fk.parent_object_id IN (
    OBJECT_ID('dbo.Strategy'),
    OBJECT_ID('dbo.StrategyVersion'),
    OBJECT_ID('dbo.StrategyRule'),
    OBJECT_ID('dbo.StrategyVersionAudit'),
    OBJECT_ID('dbo.StrategyInterpretationLog')
)
ORDER BY ParentTable, ForeignKeyName;

-- 4. Check Unique Constraints & Indexes
SELECT 
    i.name AS IndexName,
    OBJECT_NAME(i.object_id) AS TableName,
    i.is_primary_key AS IsPK,
    i.is_unique AS IsUnique,
    i.has_filter AS IsFiltered,
    COL_NAME(ic.object_id, ic.column_id) AS ColumnName
FROM sys.indexes i
INNER JOIN sys.index_columns ic ON i.object_id = ic.object_id AND i.index_id = ic.index_id
WHERE i.object_id IN (
    OBJECT_ID('dbo.Strategy'),
    OBJECT_ID('dbo.StrategyVersion'),
    OBJECT_ID('dbo.StrategyRule'),
    OBJECT_ID('dbo.StrategyVersionAudit'),
    OBJECT_ID('dbo.StrategyInterpretationLog')
)
ORDER BY TableName, IndexName, ic.key_ordinal;

-- 5. Backfilled StrategyVersion validation
SELECT 
    sv.StrategyVersionId,
    sv.StrategyId,
    s.Name AS StrategyName,
    sv.VersionNumber,
    sv.LifecycleState,
    sv.PrimaryTimeframe,
    sv.MaxRiskPerTradePercent,
    sv.TargetRMultiple,
    sv.CreatedBy,
    sv.CreatedAtUtc,
    LEN(sv.LegacyEntryRules) AS EntryRulesLength,
    LEN(sv.LegacyExitRules) AS ExitRulesLength,
    LEN(sv.LegacyRiskRules) AS RiskRulesLength
FROM dbo.StrategyVersion sv
INNER JOIN dbo.Strategy s ON sv.StrategyId = s.StrategyId
ORDER BY sv.StrategyId, sv.VersionNumber;

-- 6. Audit Trail validation
SELECT 
    a.AuditId,
    a.StrategyVersionId,
    a.FromState,
    a.ToState,
    a.ActionBy,
    a.ActionAtUtc,
    a.ReasonOrNote
FROM dbo.StrategyVersionAudit a
ORDER BY a.AuditId;

PRINT '============================================================================';
PRINT 'END OF VERIFICATION AUDIT';
PRINT '============================================================================';
