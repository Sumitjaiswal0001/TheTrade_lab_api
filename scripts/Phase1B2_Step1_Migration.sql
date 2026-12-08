-- ============================================================================
-- SCRIPT: Phase1B2_Step1_Migration.sql
-- DESCRIPTION: Additive schema migration for MyTradeLab AI Strategy Guardian
--              - Adds ActiveVersionId to dbo.Strategy
--              - Creates dbo.StrategyVersion (immutable rule snapshots)
--              - Creates dbo.StrategyRule (normalized indicator/structure rules)
--              - Creates dbo.StrategyVersionAudit (immutable audit log)
--              - Creates dbo.StrategyInterpretationLog (Gemini AI interpretation log)
--              - Backfills legacy strategies as Version 1 ('LEGACY_REVIEW_REQUIRED')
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

    PRINT '>>> Starting Phase 1B.2 Step 1 Migration...';

    -- ------------------------------------------------------------------------
    -- 1. ADD ActiveVersionId COLUMN TO dbo.Strategy
    -- ------------------------------------------------------------------------
    IF COL_LENGTH('dbo.Strategy', 'ActiveVersionId') IS NULL
    BEGIN
        PRINT '>>> Adding ActiveVersionId column to dbo.Strategy...';
        EXEC(N'ALTER TABLE dbo.Strategy ADD ActiveVersionId INT NULL;');
    END
    ELSE
    BEGIN
        PRINT '>>> Column ActiveVersionId already exists on dbo.Strategy. Skipping.';
    END

    -- ------------------------------------------------------------------------
    -- 2. CREATE dbo.StrategyVersion TABLE
    -- ------------------------------------------------------------------------
    IF OBJECT_ID('dbo.StrategyVersion', 'U') IS NULL
    BEGIN
        PRINT '>>> Creating table dbo.StrategyVersion...';
        CREATE TABLE dbo.StrategyVersion (
            StrategyVersionId           INT IDENTITY(1,1) NOT NULL,
            StrategyId                  INT NOT NULL,
            VersionNumber               INT NOT NULL,
            LifecycleState              NVARCHAR(30) NOT NULL, -- DRAFT, PENDING_REVIEW, APPROVED, ACTIVE, SUPERSEDED, ARCHIVED, LEGACY_REVIEW_REQUIRED
            RuleSchemaVersion           NVARCHAR(20) NOT NULL DEFAULT('1.0'),
            TargetSymbolsJson           NVARCHAR(500) NOT NULL DEFAULT('[]'),
            PrimaryTimeframe            NVARCHAR(50) NOT NULL,
            HigherTimeframe             NVARCHAR(50) NULL,
            DirectionBias               NVARCHAR(30) NOT NULL DEFAULT('BIDIRECTIONAL'), -- LONG, SHORT, BIDIRECTIONAL
            MaxRiskPerTradePercent      DECIMAL(5,2) NULL,
            TargetRMultiple             DECIMAL(5,2) NULL,
            StopLossRuleJson            NVARCHAR(MAX) NULL,
            TakeProfitRuleJson          NVARCHAR(MAX) NULL,
            SessionFilterJson           NVARCHAR(500) NULL,
            InvalidationRulesJson       NVARCHAR(MAX) NULL,
            ConfluenceRequirementsJson  NVARCHAR(MAX) NULL,
            RawPrompt                   NVARCHAR(MAX) NULL,
            LegacyEntryRules            NVARCHAR(MAX) NULL,
            LegacyExitRules             NVARCHAR(MAX) NULL,
            LegacyRiskRules             NVARCHAR(MAX) NULL,
            GeminiModelUsed             NVARCHAR(100) NULL,
            InterpretationConfidence    DECIMAL(5,2) NULL,
            ApprovedBy                  INT NULL,
            ApprovedAtUtc               DATETIME2(3) NULL,
            ActivatedAtUtc              DATETIME2(3) NULL,
            SupersededAtUtc             DATETIME2(3) NULL,
            CreatedBy                   INT NULL,
            CreatedAtUtc                DATETIME2(3) NOT NULL DEFAULT(SYSUTCDATETIME()),
            UpdatedBy                   INT NULL,
            UpdatedAtUtc                DATETIME2(3) NULL,

            CONSTRAINT PK_StrategyVersion PRIMARY KEY CLUSTERED (StrategyVersionId),
            CONSTRAINT FK_StrategyVersion_Strategy FOREIGN KEY (StrategyId) REFERENCES dbo.Strategy(StrategyId),
            CONSTRAINT UQ_StrategyVersion_Strategy_VersionNumber UNIQUE NONCLUSTERED (StrategyId, VersionNumber)
        );

        CREATE NONCLUSTERED INDEX IX_StrategyVersion_Strategy_State 
        ON dbo.StrategyVersion(StrategyId, LifecycleState) 
        INCLUDE (VersionNumber, ApprovedAtUtc, ActivatedAtUtc);

        CREATE NONCLUSTERED INDEX IX_StrategyVersion_CreatedBy 
        ON dbo.StrategyVersion(CreatedBy);
    END
    ELSE
    BEGIN
        PRINT '>>> Table dbo.StrategyVersion already exists. Skipping.';
    END

    -- ------------------------------------------------------------------------
    -- 3. CREATE dbo.StrategyRule TABLE
    -- ------------------------------------------------------------------------
    IF OBJECT_ID('dbo.StrategyRule', 'U') IS NULL
    BEGIN
        PRINT '>>> Creating table dbo.StrategyRule...';
        CREATE TABLE dbo.StrategyRule (
            StrategyRuleId              INT IDENTITY(1,1) NOT NULL,
            StrategyVersionId           INT NOT NULL,
            RuleCategory                NVARCHAR(50) NOT NULL, -- HTF_BIAS, MARKET_STRUCTURE, INDICATOR_CONDITION, ENTRY_TRIGGER, EXIT_RULE, INVALIDATION
            RuleId                      NVARCHAR(50) NOT NULL,
            IndicatorOrConcept          NVARCHAR(50) NOT NULL, -- EMA, RSI, MACD, ATR, BOS, CHOCH, FVG, ORDER_BLOCK, SESSION
            Timeframe                   NVARCHAR(50) NOT NULL,
            Operator                    NVARCHAR(50) NOT NULL,
            LeftOperand                 NVARCHAR(100) NOT NULL,
            RightOperand                NVARCHAR(100) NOT NULL,
            ParametersJson              NVARCHAR(MAX) NULL,
            IsRequired                  BIT NOT NULL DEFAULT(1),
            EvaluationOrder             INT NOT NULL DEFAULT(1),
            DependencyRuleId            NVARCHAR(50) NULL,

            CONSTRAINT PK_StrategyRule PRIMARY KEY CLUSTERED (StrategyRuleId),
            CONSTRAINT FK_StrategyRule_StrategyVersion FOREIGN KEY (StrategyVersionId) REFERENCES dbo.StrategyVersion(StrategyVersionId) ON DELETE CASCADE
        );

        CREATE NONCLUSTERED INDEX IX_StrategyRule_Version_Category 
        ON dbo.StrategyRule(StrategyVersionId, RuleCategory, EvaluationOrder);
    END
    ELSE
    BEGIN
        PRINT '>>> Table dbo.StrategyRule already exists. Skipping.';
    END

    -- ------------------------------------------------------------------------
    -- 4. CREATE dbo.StrategyVersionAudit TABLE
    -- ------------------------------------------------------------------------
    IF OBJECT_ID('dbo.StrategyVersionAudit', 'U') IS NULL
    BEGIN
        PRINT '>>> Creating table dbo.StrategyVersionAudit...';
        CREATE TABLE dbo.StrategyVersionAudit (
            AuditId                     BIGINT IDENTITY(1,1) NOT NULL,
            StrategyVersionId           INT NOT NULL,
            FromState                   NVARCHAR(30) NOT NULL,
            ToState                     NVARCHAR(30) NOT NULL,
            ActionBy                    INT NULL,
            ActionAtUtc                 DATETIME2(3) NOT NULL DEFAULT(SYSUTCDATETIME()),
            ReasonOrNote                NVARCHAR(500) NULL,
            ClientIp                    NVARCHAR(50) NULL,

            CONSTRAINT PK_StrategyVersionAudit PRIMARY KEY CLUSTERED (AuditId),
            CONSTRAINT FK_StrategyVersionAudit_Version FOREIGN KEY (StrategyVersionId) REFERENCES dbo.StrategyVersion(StrategyVersionId) ON DELETE CASCADE
        );

        CREATE NONCLUSTERED INDEX IX_StrategyVersionAudit_VersionId 
        ON dbo.StrategyVersionAudit(StrategyVersionId, ActionAtUtc DESC);
    END
    ELSE
    BEGIN
        PRINT '>>> Table dbo.StrategyVersionAudit already exists. Skipping.';
    END

    -- ------------------------------------------------------------------------
    -- 5. CREATE dbo.StrategyInterpretationLog TABLE
    -- ------------------------------------------------------------------------
    IF OBJECT_ID('dbo.StrategyInterpretationLog', 'U') IS NULL
    BEGIN
        PRINT '>>> Creating table dbo.StrategyInterpretationLog...';
        CREATE TABLE dbo.StrategyInterpretationLog (
            InterpretationLogId         BIGINT IDENTITY(1,1) NOT NULL,
            StaffLoginId                INT NULL,
            RawPrompt                   NVARCHAR(MAX) NOT NULL,
            RawResponse                 NVARCHAR(MAX) NULL,
            ModelUsed                   NVARCHAR(100) NOT NULL,
            PromptTokens                INT NULL,
            CandidateTokens             INT NULL,
            ExecutionTimeMs             INT NOT NULL DEFAULT(0),
            WasSuccessful               BIT NOT NULL,
            ErrorMessage                NVARCHAR(MAX) NULL,
            CreatedAtUtc                DATETIME2(3) NOT NULL DEFAULT(SYSUTCDATETIME()),

            CONSTRAINT PK_StrategyInterpretationLog PRIMARY KEY CLUSTERED (InterpretationLogId)
        );

        CREATE NONCLUSTERED INDEX IX_StrategyInterpretationLog_Caller 
        ON dbo.StrategyInterpretationLog(StaffLoginId, CreatedAtUtc DESC);
    END
    ELSE
    BEGIN
        PRINT '>>> Table dbo.StrategyInterpretationLog already exists. Skipping.';
    END

    -- ------------------------------------------------------------------------
    -- 6. ADD INDEX & FOREIGN KEY ON dbo.Strategy(ActiveVersionId)
    -- ------------------------------------------------------------------------
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Strategy_ActiveVersionId' AND object_id = OBJECT_ID('dbo.Strategy'))
    BEGIN
        PRINT '>>> Creating index IX_Strategy_ActiveVersionId on dbo.Strategy...';
        EXEC(N'CREATE NONCLUSTERED INDEX IX_Strategy_ActiveVersionId ON dbo.Strategy(ActiveVersionId) WHERE ActiveVersionId IS NOT NULL;');
    END

    IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Strategy_ActiveVersion' AND parent_object_id = OBJECT_ID('dbo.Strategy'))
    BEGIN
        PRINT '>>> Adding foreign key FK_Strategy_ActiveVersion to dbo.Strategy...';
        EXEC(N'ALTER TABLE dbo.Strategy ADD CONSTRAINT FK_Strategy_ActiveVersion FOREIGN KEY (ActiveVersionId) REFERENCES dbo.StrategyVersion(StrategyVersionId);');
    END

    -- ------------------------------------------------------------------------
    -- 7. BACKFILL LEGACY STRATEGIES AS VERSION 1 ('LEGACY_REVIEW_REQUIRED')
    -- ------------------------------------------------------------------------
    PRINT '>>> Backfilling legacy strategies as Version 1 (LEGACY_REVIEW_REQUIRED)...';

    DECLARE @LegacyStrategies TABLE (
        StrategyId INT,
        Name NVARCHAR(100),
        Description NVARCHAR(MAX),
        Timeframe NVARCHAR(50),
        EntryRules NVARCHAR(MAX),
        ExitRules NVARCHAR(MAX),
        RiskRules NVARCHAR(MAX),
        MaxRiskPerTradePercent DECIMAL(5,2),
        TargetRMultiple DECIMAL(5,2),
        CreatedBy INT,
        CreatedDate DATETIME,
        UpdatedBy INT,
        UpdatedDate DATETIME
    );

    INSERT INTO @LegacyStrategies
    SELECT 
        s.StrategyId,
        s.Name,
        s.Description,
        s.Timeframe,
        s.EntryRules,
        s.ExitRules,
        s.RiskRules,
        s.MaxRiskPerTradePercent,
        s.TargetRMultiple,
        s.CreatedBy,
        s.CreatedDate,
        s.UpdatedBy,
        s.UpdatedDate
    FROM dbo.Strategy s
    WHERE NOT EXISTS (
        SELECT 1 FROM dbo.StrategyVersion sv 
        WHERE sv.StrategyId = s.StrategyId AND sv.VersionNumber = 1
    );

    DECLARE @CurStrategyId INT,
            @CurName NVARCHAR(100),
            @CurDesc NVARCHAR(MAX),
            @CurTf NVARCHAR(50),
            @CurEntry NVARCHAR(MAX),
            @CurExit NVARCHAR(MAX),
            @CurRisk NVARCHAR(MAX),
            @CurRiskPct DECIMAL(5,2),
            @CurTargetR DECIMAL(5,2),
            @CurCreatedBy INT,
            @CurCreatedDate DATETIME,
            @CurUpdatedBy INT,
            @CurUpdatedDate DATETIME;

    DECLARE legacy_cursor CURSOR LOCAL FAST_FORWARD FOR
    SELECT 
        StrategyId, Name, Description, Timeframe, EntryRules, ExitRules, RiskRules,
        MaxRiskPerTradePercent, TargetRMultiple, CreatedBy, CreatedDate, UpdatedBy, UpdatedDate
    FROM @LegacyStrategies;

    OPEN legacy_cursor;
    FETCH NEXT FROM legacy_cursor INTO 
        @CurStrategyId, @CurName, @CurDesc, @CurTf, @CurEntry, @CurExit, @CurRisk,
        @CurRiskPct, @CurTargetR, @CurCreatedBy, @CurCreatedDate, @CurUpdatedBy, @CurUpdatedDate;

    WHILE @@FETCH_STATUS = 0
    BEGIN
        INSERT INTO dbo.StrategyVersion (
            StrategyId,
            VersionNumber,
            LifecycleState,
            RuleSchemaVersion,
            TargetSymbolsJson,
            PrimaryTimeframe,
            HigherTimeframe,
            DirectionBias,
            MaxRiskPerTradePercent,
            TargetRMultiple,
            RawPrompt,
            LegacyEntryRules,
            LegacyExitRules,
            LegacyRiskRules,
            CreatedBy,
            CreatedAtUtc,
            UpdatedBy,
            UpdatedAtUtc
        ) VALUES (
            @CurStrategyId,
            1,
            'LEGACY_REVIEW_REQUIRED',
            '1.0',
            '[]',
            ISNULL(@CurTf, '15m'),
            NULL,
            'BIDIRECTIONAL',
            @CurRiskPct,
            @CurTargetR,
            @CurDesc,
            @CurEntry,
            @CurExit,
            @CurRisk,
            @CurCreatedBy,
            CAST(@CurCreatedDate AS DATETIME2(3)),
            @CurUpdatedBy,
            CASE WHEN @CurUpdatedDate IS NOT NULL THEN CAST(@CurUpdatedDate AS DATETIME2(3)) ELSE NULL END
        );

        DECLARE @NewVersionId INT = SCOPE_IDENTITY();

        INSERT INTO dbo.StrategyVersionAudit (
            StrategyVersionId,
            FromState,
            ToState,
            ActionBy,
            ActionAtUtc,
            ReasonOrNote,
            ClientIp
        ) VALUES (
            @NewVersionId,
            'NONE',
            'LEGACY_REVIEW_REQUIRED',
            @CurCreatedBy,
            CAST(@CurCreatedDate AS DATETIME2(3)),
            'Initial backfill from legacy dbo.Strategy into Phase 1B StrategyVersion',
            '127.0.0.1'
        );

        PRINT '>>> Backfilled StrategyId ' + CAST(@CurStrategyId AS NVARCHAR(10)) + ' (' + @CurName + ') as Version 1 (StrategyVersionId: ' + CAST(@NewVersionId AS NVARCHAR(10)) + ').';

        FETCH NEXT FROM legacy_cursor INTO 
            @CurStrategyId, @CurName, @CurDesc, @CurTf, @CurEntry, @CurExit, @CurRisk,
            @CurRiskPct, @CurTargetR, @CurCreatedBy, @CurCreatedDate, @CurUpdatedBy, @CurUpdatedDate;
    END

    CLOSE legacy_cursor;
    DEALLOCATE legacy_cursor;

    COMMIT TRANSACTION;
    PRINT '>>> Phase 1B.2 Step 1 Migration completed successfully.';
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    DECLARE @ErrMsg NVARCHAR(4000) = ERROR_MESSAGE(),
            @ErrSeverity INT = ERROR_SEVERITY(),
            @ErrState INT = ERROR_STATE();
    PRINT '>>> ERROR during migration: ' + @ErrMsg;
    RAISERROR(@ErrMsg, @ErrSeverity, @ErrState);
END CATCH;
