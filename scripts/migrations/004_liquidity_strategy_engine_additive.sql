-- =========================================================================
-- Migration 004: Liquidity Strategy Intelligence Engine (Additive Tables)
-- Strictly non-destructive. Only creates new tables and indexes if not existing.
-- Does NOT drop, alter, rename or truncate any existing tables or data.
-- =========================================================================
USE MyTradeLab;
SET NOCOUNT ON;

-- 1. Chart Drawings Table (Cloud persistence for Lightweight Charts)
IF OBJECT_ID('dbo.ChartDrawing', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[ChartDrawing] (
        [DrawingId] NVARCHAR(64) NOT NULL PRIMARY KEY,
        [StaffLoginId] INT NOT NULL,
        [Symbol] NVARCHAR(40) NOT NULL,
        [Timeframe] NVARCHAR(10) NULL,
        [DrawingType] NVARCHAR(40) NOT NULL, -- trendline, horizontalLine, rectangle, fibonacci, text, measure, longPosition, shortPosition
        [PointsJson] NVARCHAR(MAX) NOT NULL,
        [StyleJson] NVARCHAR(MAX) NOT NULL,
        [CreatedAtUtc] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        [UpdatedAtUtc] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_ChartDrawing_User_Symbol ON [dbo].[ChartDrawing]([StaffLoginId], [Symbol]);
    PRINT 'Created Table dbo.ChartDrawing';
END

-- 2. Strategy Setup Detections & Verifications
IF OBJECT_ID('dbo.StrategySetup', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[StrategySetup] (
        [SetupId] NVARCHAR(64) NOT NULL PRIMARY KEY,
        [StrategyId] INT NOT NULL,
        [StrategyVersionId] INT NULL,
        [StaffLoginId] INT NOT NULL,
        [Symbol] NVARCHAR(40) NOT NULL,
        [Timeframe] NVARCHAR(10) NOT NULL,
        [SetupType] NVARCHAR(20) NOT NULL, -- BUY, SELL, WAIT
        [ValidationStatus] NVARCHAR(30) NOT NULL, -- DETECTED, VALIDATED, CONFIRMED, INVALIDATED
        [EntryPrice] DECIMAL(18, 5) NULL,
        [StopLoss] DECIMAL(18, 5) NULL,
        [TakeProfit] DECIMAL(18, 5) NULL,
        [RiskRewardRatio] DECIMAL(10, 2) NULL,
        [SmcEvidenceJson] NVARCHAR(MAX) NULL,
        [MissingConditionsJson] NVARCHAR(MAX) NULL,
        [CandleTimestampUtc] BIGINT NOT NULL,
        [CreatedAtUtc] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_StrategySetup_User_Status ON [dbo].[StrategySetup]([StaffLoginId], [Symbol], [ValidationStatus]);
    CREATE INDEX IX_StrategySetup_Strategy_Time ON [dbo].[StrategySetup]([StrategyId], [CandleTimestampUtc]);
    PRINT 'Created Table dbo.StrategySetup';
END

-- 3. Automated Backtesting Runs & Performance
IF OBJECT_ID('dbo.BacktestRun', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[BacktestRun] (
        [BacktestRunId] NVARCHAR(64) NOT NULL PRIMARY KEY,
        [StrategyId] INT NOT NULL,
        [StrategyVersionId] INT NULL,
        [StaffLoginId] INT NOT NULL,
        [StrategyName] NVARCHAR(100) NOT NULL,
        [Symbol] NVARCHAR(40) NOT NULL,
        [Timeframe] NVARCHAR(10) NOT NULL,
        [StartDateUtc] DATETIME2 NOT NULL,
        [EndDateUtc] DATETIME2 NOT NULL,
        [InitialCapital] DECIMAL(18, 2) NOT NULL,
        [EndingCapital] DECIMAL(18, 2) NOT NULL,
        [NetProfit] DECIMAL(18, 2) NOT NULL,
        [NetProfitPercent] DECIMAL(10, 2) NOT NULL,
        [TotalTrades] INT NOT NULL,
        [WinningTrades] INT NOT NULL,
        [LosingTrades] INT NOT NULL,
        [WinRate] DECIMAL(10, 2) NOT NULL,
        [ProfitFactor] DECIMAL(10, 2) NOT NULL,
        [MaxDrawdownPercent] DECIMAL(10, 2) NOT NULL,
        [Expectancy] DECIMAL(10, 2) NOT NULL,
        [AverageRMultiple] DECIMAL(10, 2) NOT NULL,
        [ParametersJson] NVARCHAR(MAX) NULL,
        [TradesJson] NVARCHAR(MAX) NULL,
        [EquityCurveJson] NVARCHAR(MAX) NULL,
        [MonthlyBreakdownJson] NVARCHAR(MAX) NULL,
        [CreatedAtUtc] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_BacktestRun_User_Strategy ON [dbo].[BacktestRun]([StaffLoginId], [StrategyId]);
    PRINT 'Created Table dbo.BacktestRun';
END

-- 4. Daily Automated Performance Reporting
IF OBJECT_ID('dbo.DailyPerformanceReport', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[DailyPerformanceReport] (
        [ReportId] NVARCHAR(64) NOT NULL PRIMARY KEY,
        [StaffLoginId] INT NOT NULL,
        [TradingAccountId] INT NULL,
        [ReportDate] DATE NOT NULL,
        [TotalTrades] INT NOT NULL,
        [WinningTrades] INT NOT NULL,
        [LosingTrades] INT NOT NULL,
        [DailyNetProfit] DECIMAL(18, 2) NOT NULL,
        [DailyWinRate] DECIMAL(10, 2) NOT NULL,
        [AverageRMultiple] DECIMAL(10, 2) NOT NULL,
        [RiskBreached] BIT NOT NULL DEFAULT 0,
        [RuleViolationsCount] INT NOT NULL DEFAULT 0,
        [SummaryJson] NVARCHAR(MAX) NULL,
        [CreatedAtUtc] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_DailyPerformanceReport_User_Date ON [dbo].[DailyPerformanceReport]([StaffLoginId], [ReportDate]);
    PRINT 'Created Table dbo.DailyPerformanceReport';
END
