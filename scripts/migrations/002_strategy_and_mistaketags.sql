-- =========================================================================
-- Migration: 002_strategy_and_mistaketags.sql
-- Description: Additive Strategy table and Trade.MistakeTags column for Gemini AI
-- Safe, additive migration. Preserves all existing tables and data.
-- =========================================================================

USE [MyTradeLab];
GO

-- 1. Create Strategy table if not exists
IF NOT EXISTS (SELECT * FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = 'Strategy')
BEGIN
    PRINT 'Creating Strategy table...';
    CREATE TABLE [dbo].[Strategy] (
        [StrategyId] INT IDENTITY(1,1) NOT NULL,
        [Name] NVARCHAR(100) NOT NULL,
        [Description] NVARCHAR(MAX) NULL,
        [Timeframe] NVARCHAR(50) NULL,
        [EntryRules] NVARCHAR(MAX) NULL,
        [ExitRules] NVARCHAR(MAX) NULL,
        [RiskRules] NVARCHAR(MAX) NULL,
        [MaxRiskPerTradePercent] DECIMAL(5,2) NULL,
        [TargetRMultiple] DECIMAL(5,2) NULL,
        [Status] TINYINT NOT NULL DEFAULT (1),
        [CreatedBy] INT NULL,
        [CreatedDate] DATETIME NOT NULL DEFAULT (GETUTCDATE()),
        [UpdatedBy] INT NULL,
        [UpdatedDate] DATETIME NULL,
        CONSTRAINT [PK_Strategy] PRIMARY KEY CLUSTERED ([StrategyId] ASC)
    );
    CREATE NONCLUSTERED INDEX [IX_Strategy_Name] ON [dbo].[Strategy] ([Name] ASC);
    PRINT 'Strategy table created successfully.';
END
ELSE
BEGIN
    PRINT 'Strategy table already exists.';
END
GO

-- 2. Add StrategyId FK to Trade table if not exists
IF NOT EXISTS (SELECT * FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'Trade' AND COLUMN_NAME = 'StrategyId')
BEGIN
    PRINT 'Adding StrategyId to Trade table...';
    ALTER TABLE [dbo].[Trade] ADD [StrategyId] INT NULL;
    ALTER TABLE [dbo].[Trade] ADD CONSTRAINT [FK_Trade_Strategy] FOREIGN KEY ([StrategyId]) REFERENCES [dbo].[Strategy] ([StrategyId]);
    CREATE NONCLUSTERED INDEX [IX_Trade_StrategyId] ON [dbo].[Trade] ([StrategyId] ASC);
    PRINT 'StrategyId added to Trade successfully.';
END
ELSE
BEGIN
    PRINT 'StrategyId already exists on Trade.';
END
GO

-- 3. Add MistakeTags column to Trade table if not exists
IF NOT EXISTS (SELECT * FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'Trade' AND COLUMN_NAME = 'MistakeTags')
BEGIN
    PRINT 'Adding MistakeTags to Trade table...';
    ALTER TABLE [dbo].[Trade] ADD [MistakeTags] NVARCHAR(500) NULL;
    PRINT 'MistakeTags added to Trade successfully.';
END
ELSE
BEGIN
    PRINT 'MistakeTags already exists on Trade.';
END
GO

-- 4. Seed baseline institutional strategies if table is empty
IF NOT EXISTS (SELECT 1 FROM [dbo].[Strategy])
BEGIN
    PRINT 'Seeding default institutional strategies...';
    INSERT INTO [dbo].[Strategy] ([Name], [Description], [Timeframe], [EntryRules], [ExitRules], [RiskRules], [MaxRiskPerTradePercent], [TargetRMultiple], [Status], [CreatedDate])
    VALUES 
    (
        N'Fair Value Gap & Liquidity Sweep',
        N'ICT/SMC market structure strategy exploiting liquidity sweeps and fair value gap displacement.',
        N'15m / 5m',
        N'Wait for higher timeframe liquidity pool sweep (Asian High/Low or Prev Day High/Low), confirm change of character (CHoCH), enter on first retest of 5m/15m Fair Value Gap.',
        N'Take profit at opposing liquidity pool or minimum 2R. Move stop loss to breakeven only after liquidity is reached.',
        N'Maximum 1% account risk per trade. Hard stop loss placed strictly beyond the sweep swing extreme.',
        1.00,
        2.50,
        1,
        GETUTCDATE()
    ),
    (
        N'Volume Profile & POC Retest',
        N'Auction market theory strategy capitalizing on high-volume node balance and value area boundaries.',
        N'1h / 15m',
        N'Identify developing Value Area High (VAH) or Low (VAL). Enter on rejected test of POC with directional volume delta confirmation.',
        N'Scale out 50% at opposing Value Area edge, runner targeted for naked Point of Control (nPOC).',
        N'Maximum 1% account risk. Stop loss placed 5 ticks outside value area boundary.',
        1.00,
        2.00,
        1,
        GETUTCDATE()
    ),
    (
        N'London Open Breakout',
        N'Volatility expansion breakout strategy targeting Frankfurt and London liquidity surges.',
        N'15m / 5m',
        N'Mark Asian session range (00:00 - 07:00 GMT). Enter on strong impulse candle close breaking Asian high/low between 07:30 and 09:30 GMT with above-average volume.',
        N'Trail stop using 15m candle lows/highs or exit at ADR (Average Daily Range) 100% projection.',
        N'Never risk more than 1.5% account equity. Stop loss placed at Asian session midpoint.',
        1.50,
        3.00,
        1,
        GETUTCDATE()
    );
    PRINT 'Default strategies seeded.';
END
GO
