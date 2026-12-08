-- ============================================================================
-- SCRIPT: Phase1B2_Step1_1_Audit_FK_Remediation.sql
-- DESCRIPTION: Phase 1B.2 Step 1.1 - Strategy Guardian Production Safety Remediation
--              Replaces FK_StrategyVersionAudit_Version (ON DELETE CASCADE) with
--              ON DELETE NO ACTION to guarantee immutable audit history preservation.
--              Enforces WITH CHECK to guarantee trusted referential integrity.
-- AUTHOR: Quantitative Systems & ASP.NET Security Architect
-- DATE: November 18, 2026
-- TARGET: SQL Server 2019 / Express (SUMIT\SQLEXPRESS01)
-- DATABASE: MyTradeLab
-- ============================================================================

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRY
    BEGIN TRANSACTION;

    PRINT '============================================================================';
    PRINT 'PHASE 1B.2 STEP 1.1: AUDIT HISTORY CASCADE PROTECTION REMEDIATION';
    PRINT 'DATABASE: ' + DB_NAME();
    PRINT 'SERVER:   ' + @@SERVERNAME;
    PRINT 'TIMESTAMP:' + CONVERT(NVARCHAR(30), SYSUTCDATETIME(), 120) + ' UTC';
    PRINT '============================================================================';

    -- 1. Strict database and SQL Server instance guards (pre-execution)
    IF ISNULL(DB_NAME(), N'') <> N'MyTradeLab'
    BEGIN
        THROW 51000, 'Security guard violation: Script must be executed specifically against database [MyTradeLab].', 1;
    END;

    IF ISNULL(@@SERVERNAME, N'') <> N'SUMIT\SQLEXPRESS01'
       OR ISNULL(CONVERT(NVARCHAR(128), SERVERPROPERTY('ServerName')), N'') <> N'SUMIT\SQLEXPRESS01'
    BEGIN
        THROW 51000, 'Security guard violation: Wrong SQL Server instance. Must be [SUMIT\SQLEXPRESS01].', 1;
    END;

    -- 2. Pre-execution referential integrity & orphan check
    PRINT '>>> Step 1: Pre-execution referential integrity check...';

    DECLARE @OrphanCount INT;
    SELECT @OrphanCount = COUNT(*)
    FROM dbo.StrategyVersionAudit a
    LEFT JOIN dbo.StrategyVersion sv ON a.StrategyVersionId = sv.StrategyVersionId
    WHERE sv.StrategyVersionId IS NULL;

    IF @OrphanCount > 0
    BEGIN
        THROW 51005, 'Referential integrity error: Orphaned StrategyVersionAudit records detected. Aborting.', 1;
    END;

    PRINT '    - Pre-check passed: 0 orphaned StrategyVersionAudit records.';

    -- 3. Validate existing FK constraint existence, tables, column mapping, delete action and update action
    PRINT '>>> Step 2: Validating existing FK_StrategyVersionAudit_Version constraint...';

    IF NOT EXISTS (
        SELECT 1 
        FROM sys.foreign_keys 
        WHERE name = 'FK_StrategyVersionAudit_Version' 
          AND parent_object_id = OBJECT_ID('dbo.StrategyVersionAudit')
          AND referenced_object_id = OBJECT_ID('dbo.StrategyVersion')
    )
    BEGIN
        THROW 51003, 'Pre-check failed: Required constraint FK_StrategyVersionAudit_Version does not exist between dbo.StrategyVersionAudit and dbo.StrategyVersion. Aborting.', 1;
    END;

    -- Verify EXACTLY one FK column exists, mapping StrategyVersionId -> StrategyVersionId (composite FK rejection)
    DECLARE @FkColumnCount INT;
    DECLARE @ParentColumnName NVARCHAR(128);
    DECLARE @ReferencedColumnName NVARCHAR(128);

    SELECT 
        @FkColumnCount = COUNT(*),
        @ParentColumnName = MAX(COL_NAME(fkc.parent_object_id, fkc.parent_column_id)),
        @ReferencedColumnName = MAX(COL_NAME(fkc.referenced_object_id, fkc.referenced_column_id))
    FROM sys.foreign_keys fk
    JOIN sys.foreign_key_columns fkc ON fk.object_id = fkc.constraint_object_id
    WHERE fk.name = 'FK_StrategyVersionAudit_Version'
      AND fk.parent_object_id = OBJECT_ID('dbo.StrategyVersionAudit')
      AND fk.referenced_object_id = OBJECT_ID('dbo.StrategyVersion');

    IF @FkColumnCount <> 1
       OR @ParentColumnName <> 'StrategyVersionId'
       OR @ReferencedColumnName <> 'StrategyVersionId'
    BEGIN
        THROW 51002, 'Referential integrity check failed: Existing FK_StrategyVersionAudit_Version must be a single-column constraint mapping StrategyVersionId -> StrategyVersionId. Composite or mismatched FK detected. Aborting.', 1;
    END;

    -- Verify existing delete action is CASCADE before dropping
    DECLARE @ExistingDeleteAction NVARCHAR(60);
    SELECT @ExistingDeleteAction = delete_referential_action_desc
    FROM sys.foreign_keys
    WHERE name = 'FK_StrategyVersionAudit_Version'
      AND parent_object_id = OBJECT_ID('dbo.StrategyVersionAudit');

    IF @ExistingDeleteAction IS NULL OR @ExistingDeleteAction <> 'CASCADE'
    BEGIN
        THROW 51006, 'Pre-check failed: Existing FK_StrategyVersionAudit_Version delete action is not CASCADE. Aborting to prevent modifying unexpected state.', 1;
    END;

    -- Verify existing update action is NO_ACTION before dropping
    DECLARE @ExistingUpdateAction NVARCHAR(60);
    SELECT @ExistingUpdateAction = update_referential_action_desc
    FROM sys.foreign_keys
    WHERE name = 'FK_StrategyVersionAudit_Version'
      AND parent_object_id = OBJECT_ID('dbo.StrategyVersionAudit');

    IF @ExistingUpdateAction IS NULL OR @ExistingUpdateAction <> 'NO_ACTION'
    BEGIN
        THROW 51004, 'Pre-check failed: Existing FK_StrategyVersionAudit_Version update action is not NO_ACTION. Aborting to prevent silent update action alteration.', 1;
    END;

    PRINT '    - Pre-check passed: Target FK verified (single-column StrategyVersionId -> StrategyVersionId, DeleteAction: CASCADE, UpdateAction: NO_ACTION).';

    -- 4. Drop existing foreign key
    PRINT '>>> Step 3: Dropping existing FK_StrategyVersionAudit_Version constraint...';
    ALTER TABLE dbo.StrategyVersionAudit 
        DROP CONSTRAINT FK_StrategyVersionAudit_Version;
    PRINT '    - Dropped constraint FK_StrategyVersionAudit_Version successfully.';

    -- 5. Recreate foreign key WITH CHECK, ON DELETE NO ACTION and ON UPDATE NO ACTION
    PRINT '>>> Step 4: Recreating FK_StrategyVersionAudit_Version WITH CHECK ON DELETE NO ACTION...';
    ALTER TABLE dbo.StrategyVersionAudit WITH CHECK
        ADD CONSTRAINT FK_StrategyVersionAudit_Version 
        FOREIGN KEY (StrategyVersionId) 
        REFERENCES dbo.StrategyVersion (StrategyVersionId)
        ON DELETE NO ACTION
        ON UPDATE NO ACTION;

    PRINT '    - Recreated constraint FK_StrategyVersionAudit_Version with ON DELETE NO ACTION and ON UPDATE NO ACTION.';

    -- 6. Post-execution verification
    PRINT '>>> Step 5: Verifying new constraint state...';

    DECLARE @DeleteAction NVARCHAR(60);
    DECLARE @UpdateAction NVARCHAR(60);
    DECLARE @IsDisabled BIT;
    DECLARE @IsNotTrusted BIT;

    SELECT 
        @DeleteAction = delete_referential_action_desc,
        @UpdateAction = update_referential_action_desc,
        @IsDisabled = is_disabled,
        @IsNotTrusted = is_not_trusted
    FROM sys.foreign_keys
    WHERE name = 'FK_StrategyVersionAudit_Version'
      AND parent_object_id = OBJECT_ID('dbo.StrategyVersionAudit');

    IF @DeleteAction IS NULL
       OR @UpdateAction IS NULL
       OR @IsDisabled IS NULL
       OR @IsNotTrusted IS NULL
       OR @DeleteAction <> 'NO_ACTION'
       OR @UpdateAction <> 'NO_ACTION'
       OR @IsDisabled <> 0
       OR @IsNotTrusted <> 0
    BEGIN
        THROW 51001,
            'FK verification failed: constraint missing, disabled, untrusted, or referential action invalid.',
            1;
    END;

    PRINT '    - Delete Action: ' + @DeleteAction + ' (PASSED)';
    PRINT '    - Update Action: ' + @UpdateAction + ' (PASSED)';
    PRINT '    - Is Disabled:   ' + CAST(@IsDisabled AS NVARCHAR(5)) + ' (PASSED)';
    PRINT '    - Is Not Trusted:' + CAST(@IsNotTrusted AS NVARCHAR(5)) + ' (PASSED)';

    COMMIT TRANSACTION;
    PRINT '============================================================================';
    PRINT '>>> SUCCESS: FK_StrategyVersionAudit_Version remediation completed and committed.';
    PRINT '============================================================================';
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0
        ROLLBACK TRANSACTION;

    THROW;
END CATCH;
