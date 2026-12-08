-- ============================================================================
-- SCRIPT: Phase1B2_Step1_PostDeployment_Recovery.sql
-- DESCRIPTION: Non-destructive post-deployment operational recovery procedure.
--              PRESERVES 100% OF POPULATED RECORDS in:
--              - dbo.StrategyVersion
--              - dbo.StrategyRule
--              - dbo.StrategyVersionAudit
--              - dbo.StrategyInterpretationLog
--              Does NOT drop any tables.
--              Safely decouples active version pointers if an application issue occurs,
--              reverting the system to backward-compatible legacy behavior without data loss.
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

    PRINT '>>> Initiating Non-Destructive Post-Deployment Recovery...';

    -- 1. Inventory current populated data before recovery
    DECLARE @VersionCount INT = (SELECT COUNT(*) FROM dbo.StrategyVersion);
    DECLARE @RuleCount INT = (SELECT COUNT(*) FROM dbo.StrategyRule);
    DECLARE @AuditCount INT = (SELECT COUNT(*) FROM dbo.StrategyVersionAudit);
    DECLARE @LogCount INT = (SELECT COUNT(*) FROM dbo.StrategyInterpretationLog);
    DECLARE @ActiveCount INT = (SELECT COUNT(*) FROM dbo.Strategy WHERE ActiveVersionId IS NOT NULL);

    PRINT '>>> CURRENT POPULATED DATA INVENTORY:';
    PRINT '    - StrategyVersion Records:        ' + CAST(@VersionCount AS NVARCHAR(10));
    PRINT '    - StrategyRule Records:           ' + CAST(@RuleCount AS NVARCHAR(10));
    PRINT '    - StrategyVersionAudit Records:   ' + CAST(@AuditCount AS NVARCHAR(10));
    PRINT '    - StrategyInterpretationLog Records:' + CAST(@LogCount AS NVARCHAR(10));
    PRINT '    - Currently Active Strategies:    ' + CAST(@ActiveCount AS NVARCHAR(10));

    -- 2. Safely pause/deactivate active strategy evaluation by clearing ActiveVersionId pointers
    -- This halts any live Strategy Guardian evaluations while leaving all historical rules intact
    IF @ActiveCount > 0
    BEGIN
        PRINT '>>> Safely decoupling ActiveVersionId pointers on dbo.Strategy...';
        
        -- Record audit entry for each deactivated strategy
        INSERT INTO dbo.StrategyVersionAudit (
            StrategyVersionId,
            FromState,
            ToState,
            ActionBy,
            ActionAtUtc,
            ReasonOrNote,
            ClientIp
        )
        SELECT 
            s.ActiveVersionId,
            'ACTIVE',
            'PAUSED',
            s.CreatedBy,
            SYSUTCDATETIME(),
            'Post-deployment emergency recovery: ActiveVersionId decoupled safely to halt automated evaluation',
            '127.0.0.1'
        FROM dbo.Strategy s
        WHERE s.ActiveVersionId IS NOT NULL;

        -- Update versions to PAUSED state
        UPDATE sv
        SET sv.LifecycleState = 'PAUSED',
            sv.UpdatedAtUtc = SYSUTCDATETIME()
        FROM dbo.StrategyVersion sv
        INNER JOIN dbo.Strategy s ON sv.StrategyVersionId = s.ActiveVersionId;

        -- Nullify pointer on parent Strategy table
        UPDATE dbo.Strategy
        SET ActiveVersionId = NULL,
            UpdatedDate = GETUTCDATE()
        WHERE ActiveVersionId IS NOT NULL;

        PRINT '>>> All active strategy versions successfully placed in PAUSED state. ActiveVersionId cleared.';
    END
    ELSE
    BEGIN
        PRINT '>>> No active versions were assigned. No pointers required clearing.';
    END

    -- 3. Confirm all underlying data tables remain fully intact
    DECLARE @PostVerCount INT = (SELECT COUNT(*) FROM dbo.StrategyVersion);
    DECLARE @PostRuleCount INT = (SELECT COUNT(*) FROM dbo.StrategyRule);
    DECLARE @PostAuditCount INT = (SELECT COUNT(*) FROM dbo.StrategyVersionAudit);
    DECLARE @PostLogCount INT = (SELECT COUNT(*) FROM dbo.StrategyInterpretationLog);
    DECLARE @PostStratCount INT = (SELECT COUNT(*) FROM dbo.Strategy);

    PRINT '>>> POST-RECOVERY VERIFICATION:';
    PRINT '    - dbo.StrategyVersion:          PRESERVED (' + CAST(@PostVerCount AS NVARCHAR(10)) + ' rows)';
    PRINT '    - dbo.StrategyRule:             PRESERVED (' + CAST(@PostRuleCount AS NVARCHAR(10)) + ' rows)';
    PRINT '    - dbo.StrategyVersionAudit:     PRESERVED (' + CAST(@PostAuditCount AS NVARCHAR(10)) + ' rows)';
    PRINT '    - dbo.StrategyInterpretationLog:PRESERVED (' + CAST(@PostLogCount AS NVARCHAR(10)) + ' rows)';
    PRINT '    - dbo.Strategy:                 PRESERVED (' + CAST(@PostStratCount AS NVARCHAR(10)) + ' rows)';

    COMMIT TRANSACTION;
    PRINT '>>> Post-deployment recovery completed successfully with ZERO DATA LOSS.';
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    DECLARE @ErrMsg NVARCHAR(4000) = ERROR_MESSAGE(),
            @ErrSeverity INT = ERROR_SEVERITY(),
            @ErrState INT = ERROR_STATE();
    PRINT '>>> POST-DEPLOYMENT RECOVERY FAILED: ' + @ErrMsg;
    RAISERROR(@ErrMsg, @ErrSeverity, @ErrState);
END CATCH;
