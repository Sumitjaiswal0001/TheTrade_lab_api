USE MyTradeLab_Test;

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'ChartDrawing')
CREATE TABLE dbo.ChartDrawing (
    DrawingId nvarchar(64) NOT NULL PRIMARY KEY,
    StaffLoginId int NOT NULL,
    Symbol nvarchar(40) NOT NULL,
    Timeframe nvarchar(10) NOT NULL,
    DrawingType nvarchar(30) NOT NULL,
    PointsJson nvarchar(MAX) NOT NULL,
    StyleJson nvarchar(MAX) NULL,
    CreatedAtUtc datetime2 NOT NULL,
    UpdatedAtUtc datetime2 NOT NULL
);

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'StrategySetup')
CREATE TABLE dbo.StrategySetup (
    SetupId nvarchar(64) NOT NULL PRIMARY KEY,
    StrategyId int NULL,
    StrategyVersionId int NULL,
    StaffLoginId int NOT NULL,
    Symbol nvarchar(40) NOT NULL,
    Timeframe nvarchar(10) NOT NULL,
    SetupType nvarchar(20) NOT NULL,
    ValidationStatus nvarchar(30) NOT NULL,
    EntryPrice decimal(18,5) NULL,
    StopLoss decimal(18,5) NULL,
    TakeProfit decimal(18,5) NULL,
    RiskRewardRatio decimal(10,2) NULL,
    SmcEvidenceJson nvarchar(MAX) NULL,
    MissingConditionsJson nvarchar(MAX) NULL,
    CandleTimestampUtc bigint NOT NULL,
    CreatedAtUtc datetime2 NOT NULL
);

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'DailyPerformanceReport')
CREATE TABLE dbo.DailyPerformanceReport (
    ReportId nvarchar(64) NOT NULL PRIMARY KEY,
    StaffLoginId int NULL,
    TradingAccountId int NULL,
    ReportDate date NULL,
    TotalTrades int NULL,
    WinningTrades int NULL,
    LosingTrades int NULL,
    DailyNetProfit decimal(18,2) NULL,
    DailyWinRate decimal(5,2) NULL,
    AverageRMultiple decimal(8,2) NULL,
    RiskBreached bit NULL,
    RuleViolationsCount int NULL,
    SummaryJson nvarchar(MAX) NULL,
    CreatedAtUtc datetime2 NULL
);

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'BacktestRun')
CREATE TABLE dbo.BacktestRun (
    BacktestRunId nvarchar(64) NOT NULL PRIMARY KEY,
    StrategyId int NULL,
    StrategyVersionId int NULL,
    StaffLoginId int NOT NULL,
    StrategyName nvarchar(100) NULL,
    Symbol nvarchar(40) NOT NULL,
    Timeframe nvarchar(10) NOT NULL,
    StartDateUtc datetime2 NOT NULL,
    EndDateUtc datetime2 NOT NULL,
    InitialCapital decimal(18,2) NOT NULL,
    EndingCapital decimal(18,2) NOT NULL,
    NetProfit decimal(18,2) NOT NULL,
    TotalTrades int NOT NULL,
    WinningTrades int NOT NULL,
    LosingTrades int NOT NULL,
    WinRatePercent decimal(5,2) NOT NULL,
    ProfitFactor decimal(8,2) NOT NULL,
    MaxDrawdownPercent decimal(5,2) NOT NULL,
    SharpeRatio decimal(8,2) NOT NULL,
    ExecutionLogJson nvarchar(MAX) NULL,
    EquityCurveJson nvarchar(MAX) NULL,
    CreatedAtUtc datetime2 NOT NULL
);

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'ScheduledJobRun')
CREATE TABLE dbo.ScheduledJobRun (
    JobName nvarchar(100) NOT NULL PRIMARY KEY,
    LastRunUtc datetime2 NOT NULL,
    LastStatus nvarchar(50) NOT NULL,
    DetailsJson nvarchar(MAX) NULL
);
