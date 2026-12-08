-- ============================================================================
-- SCRIPT: Phase1B2_Step1_PreDeployment_Rollback.sql
-- DESCRIPTION: Guarded pre-deployment rollback for Phase 1B.2 Step 1.
--              Permitted ONLY immediately after a failed deployment or prior
--              to any user-generated data being created.
--              ABORTS AUTOMATICALLY if user-authored versions, rules, logs,
--              or active assignments are detected.
-- AUTHOR: Quantitative Systems & ASP.NET Security Architect
-- DATE: November 18, 2026
-- TARGET: SQL Server 2019 / Express (.\SQLEXPRESS01)
-- ============================================================================

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRY
    BEGIN TRANSACTION;

    PRINT '>>> Initiating Pre-Deployment Rollback Safety Checks...';

    -- ------------------------------------------------------------------------
    -- 1. DATA SAFETY GUARDS: VERIFY NO USER DATA EXISTS
    -- ------------------------------------------------------------------------
    IF OBJECT_ID('dbo.StrategyVersion', 'U') IS NOT NULL
    BEGIN
        -- Check for user-generated versions or states beyond backfilled seeds
        IF EXISTS (
            SELECT 1 FROM dbo.StrategyVersion 
            WHERE VersionNumber > 1 
               OR StrategyId NOT IN (1, 2, 3) 
               OR LifecycleState != 'LEGACY_REVIEW_REQUIRED'
               OR CreatedBy IS NOT NULL
        )
        BEGIN
            RAISERROR('PRE-DEPLOYMENT ROLLBACK ABORTED: User-generated StrategyVersion records detected. Destructive rollback blocked.', 16, 1);
        END
    END

    IF OBJECT_ID('dbo.StrategyRule', 'U') IS NOT NULL
    BEGIN
        IF (SELECT COUNT(*) FROM dbo.StrategyRule) > 0
        BEGIN
            RAISERROR('PRE-DEPLOYMENT ROLLBACK ABORTED: StrategyRule contains populated records. Destructive rollback blocked.', 16, 1);
        END
    END

    IF OBJECT_ID('dbo.StrategyInterpretationLog', 'U') IS NOT NULL
    BEGIN
        IF (SELECT COUNT(*) FROM dbo.StrategyInterpretationLog) > 0
        BEGIN
            RAISERROR('PRE-DEPLOYMENT ROLLBACK ABORTED: StrategyInterpretationLog contains telemetry records. Destructive rollback blocked.', 16, 1);
        END
    END

    IF COL_LENGTH('dbo.Strategy', 'ActiveVersionId') IS NOT NULL
    BEGIN
        IF EXISTS (SELECT 1 FROM dbo.Strategy WHERE ActiveVersionId IS NOT NULL)
        BEGIN
            RAISERROR('PRE-DEPLOYMENT ROLLBACK ABORTED: One or more strategies have active version references. Destructive rollback blocked.', 16, 1);
        END
    END

    PRINT '>>> Safety guards passed: No user-generated data exists.';

    -- ------------------------------------------------------------------------
    -- 2. SAFE CLEANUP OF MIGRATION ARTIFACTS
    -- ------------------------------------------------------------------------

    -- Drop foreign keys referencing StrategyVersion
    IF EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Strategy_ActiveVersion_Composite' AND parent_object_id = OBJECT_ID('dbo.Strategy'))
    BEGIN
        PRINT '>>> Dropping foreign key FK_Strategy_ActiveVersion_Composite...';
        ALTER TABLE dbo.Strategy DROP CONSTRAINT FK_Strategy_ActiveVersion_Composite;
    END

    IF EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Strategy_ActiveVersion' AND parent_object_id = OBJECT_ID('dbo.Strategy'))
    BEGIN
        PRINT '>>> Dropping foreign key FK_Strategy_ActiveVersion...';
        ALTER TABLE dbo.Strategy DROP CONSTRAINT FK_Strategy_ActiveVersion;
    END

    -- Drop filtered index on dbo.Strategy(ActiveVersionId)
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Strategy_ActiveVersionId' AND object_id = OBJECT_ID('dbo.Strategy'))
    BEGIN
        PRINT '>>> Dropping index IX_Strategy_ActiveVersionId...';
        DROP INDEX IX_Strategy_ActiveVersionId ON dbo.Strategy;
    END

    -- Drop column ActiveVersionId
    IF COL_LENGTH('dbo.Strategy', 'ActiveVersionId') IS NOT NULL
    BEGIN
        PRINT '>>> Dropping column ActiveVersionId from dbo.Strategy...';
        ALTER TABLE dbo.Strategy DROP COLUMN ActiveVersionId;
    END

    -- Drop child tables
    IF OBJECT_ID('dbo.StrategyRule', 'U') IS NOT NULL
    BEGIN
        PRINT '>>> Dropping table dbo.StrategyRule...';
        DROP TABLE dbo.StrategyRule;
    END

    IF OBJECT_ID('dbo.StrategyVersionAudit', 'U') IS NOT NULL
    BEGIN
        PRINT '>>> Dropping table dbo.StrategyVersionAudit...';
        DROP TABLE dbo.StrategyVersionAudit;
    END

    IF OBJECT_ID('dbo.StrategyInterpretationLog', 'U') IS NOT NULL
    BEGIN
        PRINT '>>> Dropping table dbo.StrategyInterpretationLog...';
        DROP TABLE dbo.StrategyInterpretationLog;
    END

    -- Drop StrategyVersion
    IF OBJECT_ID('dbo.StrategyVersion', 'U') IS NOT NULL
    BEGIN
        PRINT '>>> Dropping table dbo.StrategyVersion...';
        DROP TABLE dbo.StrategyVersion;
    END

    COMMIT TRANSACTION;
    PRINT '>>> Pre-deployment rollback completed cleanly and safely.';
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    DECLARE @ErrMsg NVARCHAR(4000) = ERROR_MESSAGE(),
            @ErrSeverity INT = ERROR_SEVERITY(),
            @ErrState INT = ERROR_STATE();
    PRINT '>>> ROLLBACK FAILED OR BLOCKED: ' + @ErrMsg;
    RAISERROR(@ErrMsg, @ErrSeverity, @ErrState);
END CATCH;
