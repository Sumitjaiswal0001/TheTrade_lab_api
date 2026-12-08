-- =========================================================================
-- Migration 005: MyTradeLab AI Trader Clone (Additive Persistence Tables)
-- STATUS: PENDING EXPLICIT USER APPROVAL — DO NOT AUTO-EXECUTE
-- Strictly additive. Does NOT alter, drop, truncate, or delete any existing
-- Trade, Strategy, TradingAccount, or Journal tables or rows.
-- =========================================================================
USE [MyTradeLab];
SET NOCOUNT ON;

-- 1. Structured AI Trading Memory (Preferences, Mistakes, Feedback, Rule Notes)
IF OBJECT_ID('dbo.AiTradingMemory', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[AiTradingMemory] (
        [MemoryId] NVARCHAR(64) NOT NULL PRIMARY KEY,
        [StaffLoginId] INT NOT NULL,
        [Category] NVARCHAR(40) NOT NULL, -- PREFERENCE, MISTAKE, FEEDBACK, DECISION, RULE_NOTE
        [Symbol] NVARCHAR(40) NULL,
        [Timeframe] NVARCHAR(16) NULL,
        [Title] NVARCHAR(200) NOT NULL,
        [Notes] NVARCHAR(MAX) NULL,
        [OutcomeTag] NVARCHAR(64) NULL,
        [CreatedAtUtc] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_AiTradingMemory_User_Cat ON [dbo].[AiTradingMemory]([StaffLoginId], [Category], [CreatedAtUtc] DESC);
END

-- 2. Structured AI Setup Analysis Log (Section 4 Step 13 persistence)
IF OBJECT_ID('dbo.AiSetupAnalysisLog', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[AiSetupAnalysisLog] (
        [AnalysisId] NVARCHAR(64) NOT NULL PRIMARY KEY,
        [StaffLoginId] INT NOT NULL,
        [TradingAccountId] INT NULL,
        [Symbol] NVARCHAR(40) NOT NULL,
        [Timeframe] NVARCHAR(16) NOT NULL,
        [HigherTimeframe] NVARCHAR(16) NULL,
        [HigherTimeframeBias] NVARCHAR(30) NULL,
        [IndependentMarketBias] NVARCHAR(30) NULL,
        [IdentifiedSetup] NVARCHAR(150) NULL,
        [Direction] NVARCHAR(16) NULL,
        [SuggestedEntry] DECIMAL(18, 5) NULL,
        [SuggestedStopLoss] DECIMAL(18, 5) NULL,
        [PlannedRiskReward] DECIMAL(10, 2) NULL,
        [PersonalCompatibilityScore] INT NOT NULL DEFAULT 0,
        [FinalVerdict] NVARCHAR(20) NOT NULL, -- Valid, Invalid, Wait
        [Confidence] INT NOT NULL DEFAULT 0,
        [PayloadJson] NVARCHAR(MAX) NOT NULL,
        [GeneratedAtUtc] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_AiSetupAnalysisLog_User_Symbol ON [dbo].[AiSetupAnalysisLog]([StaffLoginId], [Symbol], [GeneratedAtUtc] DESC);
END

-- 3. AI vs User Decision Comparison & Outcome Audit (Module 10 & Step 14)
IF OBJECT_ID('dbo.AiDecisionComparison', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[AiDecisionComparison] (
        [ComparisonId] NVARCHAR(64) NOT NULL PRIMARY KEY,
        [StaffLoginId] INT NOT NULL,
        [TradeId] INT NULL,
        [AnalysisId] NVARCHAR(64) NULL,
        [Symbol] NVARCHAR(40) NOT NULL,
        [Timeframe] NVARCHAR(30) NULL,
        [DecisionTimeUtc] DATETIME2 NOT NULL,
        [ActualDecision] NVARCHAR(150) NOT NULL,
        [PersonalBrainRecommendation] NVARCHAR(150) NULL,
        [IndependentMarketBias] NVARCHAR(100) NULL,
        [ActualOutcome] NVARCHAR(100) NULL,
        [RealizedNetProfit] DECIMAL(18, 2) NULL,
        [RealizedRMultiple] DECIMAL(10, 2) NULL,
        [AgreementStatus] NVARCHAR(40) NULL, -- FULL_AGREEMENT, PARTIAL_AGREEMENT, DIVERGENT
        [AgreementRationale] NVARCHAR(MAX) NULL,
        [WasOutcomeAlignedWithAi] BIT NULL,
        [UpdatedAtUtc] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_AiDecisionComparison_User_Time ON [dbo].[AiDecisionComparison]([StaffLoginId], [DecisionTimeUtc] DESC);
END
