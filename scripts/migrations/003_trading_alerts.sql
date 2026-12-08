-- =========================================================================
-- Migration 003: Trading Alerts and Trigger History Tables
-- Additive schema migration: creates isolated tables per StaffLoginId
-- Does not modify, alter or delete existing trade, MT5, account or user tables
-- =========================================================================
USE MyTradeLab;
SET NOCOUNT ON;

IF OBJECT_ID('dbo.TradingAlert', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[TradingAlert] (
        [AlertId] NVARCHAR(64) NOT NULL PRIMARY KEY,
        [StaffLoginId] INT NOT NULL,
        [Symbol] NVARCHAR(40) NOT NULL,
        [Timeframe] NVARCHAR(10) NOT NULL,
        [AlertType] NVARCHAR(30) NOT NULL, -- PRICE, INDICATOR, SMC, STRATEGY
        [Condition] NVARCHAR(40) NOT NULL, -- CROSSING_ABOVE, CROSSING_BELOW, etc.
        [TargetValue] DECIMAL(18, 5) NOT NULL,
        [SecondaryValue] DECIMAL(18, 5) NULL,
        [IndicatorParam] INT NULL,
        [Note] NVARCHAR(255) NULL,
        [IsRecurring] BIT NOT NULL DEFAULT 0,
        [EvaluationMode] NVARCHAR(20) NOT NULL DEFAULT 'INTRABAR',
        [Status] NVARCHAR(20) NOT NULL DEFAULT 'ACTIVE',
        [CreatedAt] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        [TriggeredAt] DATETIME2 NULL,
        [TriggerPrice] DECIMAL(18, 5) NULL,
        [TriggerEvidence] NVARCHAR(500) NULL,
        [SoundEnabled] BIT NOT NULL DEFAULT 1,
        [BrowserNotification] BIT NOT NULL DEFAULT 1,
        [DataSource] NVARCHAR(100) NULL
    );
    CREATE INDEX IX_TradingAlert_StaffLoginId ON [dbo].[TradingAlert]([StaffLoginId]);
    CREATE INDEX IX_TradingAlert_Symbol_Status ON [dbo].[TradingAlert]([Symbol], [Status]);
END

IF OBJECT_ID('dbo.TradingAlertHistory', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[TradingAlertHistory] (
        [HistoryId] BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [AlertId] NVARCHAR(64) NOT NULL,
        [StaffLoginId] INT NOT NULL,
        [TriggeredAt] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        [TriggerPrice] DECIMAL(18, 5) NOT NULL,
        [Evidence] NVARCHAR(500) NOT NULL
    );
    CREATE INDEX IX_TradingAlertHistory_StaffLoginId ON [dbo].[TradingAlertHistory]([StaffLoginId]);
END
