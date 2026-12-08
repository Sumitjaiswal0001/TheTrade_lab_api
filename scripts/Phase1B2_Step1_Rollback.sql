-- ============================================================================
-- SCRIPT: Phase1B2_Step1_Rollback.sql
-- DESCRIPTION: Rollback script for Phase 1B.2 Step 1 Migration
--              - Removes FK_Strategy_ActiveVersion and IX_Strategy_ActiveVersionId
--              - Drops ActiveVersionId column from dbo.Strategy
--              - Drops dbo.StrategyRule
--              - Drops dbo.StrategyVersionAudit
--              - Drops dbo.StrategyInterpretationLog
--              - Drops dbo.StrategyVersion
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

    PRINT '>>> Starting Phase 1B.2 Step 1 Rollback...';

    -- 1. Drop foreign key on dbo.Strategy(ActiveVersionId)
    IF EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Strategy_ActiveVersion' AND parent_object_id = OBJECT_ID('dbo.Strategy'))
    BEGIN
        PRINT '>>> Dropping foreign key FK_Strategy_ActiveVersion...';
        ALTER TABLE dbo.Strategy DROP CONSTRAINT FK_Strategy_ActiveVersion;
    END

    -- 2. Drop index on dbo.Strategy(ActiveVersionId)
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Strategy_ActiveVersionId' AND object_id = OBJECT_ID('dbo.Strategy'))
    BEGIN
        PRINT '>>> Dropping index IX_Strategy_ActiveVersionId...';
        DROP INDEX IX_Strategy_ActiveVersionId ON dbo.Strategy;
    END

    -- 3. Drop column ActiveVersionId from dbo.Strategy
    IF COL_LENGTH('dbo.Strategy', 'ActiveVersionId') IS NOT NULL
    BEGIN
        PRINT '>>> Dropping column ActiveVersionId from dbo.Strategy...';
        ALTER TABLE dbo.Strategy DROP COLUMN ActiveVersionId;
    END

    -- 4. Drop child tables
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

    -- 5. Drop dbo.StrategyVersion
    IF OBJECT_ID('dbo.StrategyVersion', 'U') IS NOT NULL
    BEGIN
        PRINT '>>> Dropping table dbo.StrategyVersion...';
        DROP TABLE dbo.StrategyVersion;
    END

    COMMIT TRANSACTION;
    PRINT '>>> Phase 1B.2 Step 1 Rollback completed successfully.';
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    DECLARE @ErrMsg NVARCHAR(4000) = ERROR_MESSAGE(),
            @ErrSeverity INT = ERROR_SEVERITY(),
            @ErrState INT = ERROR_STATE();
    PRINT '>>> ERROR during rollback: ' + @ErrMsg;
    RAISERROR(@ErrMsg, @ErrSeverity, @ErrState);
END CATCH;
