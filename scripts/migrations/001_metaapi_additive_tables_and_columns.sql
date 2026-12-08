-- ==============================================================================
-- MyTradeLab: Additive Migration for MT5 MetaApi Cloud Integration
-- STRICTLY ADDITIVE: NO DROP, NO TRUNCATE, IDEMPOTENT EXECUTION
-- ==============================================================================

USE MyTradeLab;
SET NOCOUNT ON;

-- 1. Additive columns to TradingAccount
IF COL_LENGTH('dbo.TradingAccount', 'Provider') IS NULL
BEGIN
    ALTER TABLE [dbo].[TradingAccount] ADD [Provider] NVARCHAR(50) NOT NULL DEFAULT 'Local';
END

IF COL_LENGTH('dbo.TradingAccount', 'MetaApiAccountId') IS NULL
BEGIN
    ALTER TABLE [dbo].[TradingAccount] ADD [MetaApiAccountId] NVARCHAR(100) NULL;
END

IF COL_LENGTH('dbo.TradingAccount', 'Platform') IS NULL
BEGIN
    ALTER TABLE [dbo].[TradingAccount] ADD [Platform] NVARCHAR(20) NOT NULL DEFAULT 'MT5';
END

IF COL_LENGTH('dbo.TradingAccount', 'Leverage') IS NULL
BEGIN
    ALTER TABLE [dbo].[TradingAccount] ADD [Leverage] INT NULL DEFAULT 100;
END

IF COL_LENGTH('dbo.TradingAccount', 'Margin') IS NULL
BEGIN
    ALTER TABLE [dbo].[TradingAccount] ADD [Margin] DECIMAL(18,2) NOT NULL DEFAULT 0;
END

IF COL_LENGTH('dbo.TradingAccount', 'FreeMargin') IS NULL
BEGIN
    ALTER TABLE [dbo].[TradingAccount] ADD [FreeMargin] DECIMAL(18,2) NOT NULL DEFAULT 0;
END

IF COL_LENGTH('dbo.TradingAccount', 'MarginLevel') IS NULL
BEGIN
    ALTER TABLE [dbo].[TradingAccount] ADD [MarginLevel] DECIMAL(18,2) NULL;
END

IF COL_LENGTH('dbo.TradingAccount', 'FloatingProfit') IS NULL
BEGIN
    ALTER TABLE [dbo].[TradingAccount] ADD [FloatingProfit] DECIMAL(18,2) NOT NULL DEFAULT 0;
END

IF COL_LENGTH('dbo.TradingAccount', 'ConnectionStatus') IS NULL
BEGIN
    ALTER TABLE [dbo].[TradingAccount] ADD [ConnectionStatus] NVARCHAR(50) NOT NULL DEFAULT 'DISCONNECTED';
END

IF COL_LENGTH('dbo.TradingAccount', 'LastSyncTimeUtc') IS NULL
BEGIN
    ALTER TABLE [dbo].[TradingAccount] ADD [LastSyncTimeUtc] DATETIME NULL;
END

-- 2. Additive columns to Trade
IF COL_LENGTH('dbo.Trade', 'PositionTicket') IS NULL
BEGIN
    ALTER TABLE [dbo].[Trade] ADD [PositionTicket] BIGINT NULL;
END

IF COL_LENGTH('dbo.Trade', 'GrossProfit') IS NULL
BEGIN
    ALTER TABLE [dbo].[Trade] ADD [GrossProfit] DECIMAL(18,2) NOT NULL DEFAULT 0;
END

IF COL_LENGTH('dbo.Trade', 'Fee') IS NULL
BEGIN
    ALTER TABLE [dbo].[Trade] ADD [Fee] DECIMAL(18,2) NOT NULL DEFAULT 0;
END

IF COL_LENGTH('dbo.Trade', 'EntryVolume') IS NULL
BEGIN
    ALTER TABLE [dbo].[Trade] ADD [EntryVolume] DECIMAL(18,4) NULL;
END

IF COL_LENGTH('dbo.Trade', 'ExitVolume') IS NULL
BEGIN
    ALTER TABLE [dbo].[Trade] ADD [ExitVolume] DECIMAL(18,4) NULL;
END

IF COL_LENGTH('dbo.Trade', 'RemainingVolume') IS NULL
BEGIN
    ALTER TABLE [dbo].[Trade] ADD [RemainingVolume] DECIMAL(18,4) NULL;
END

IF COL_LENGTH('dbo.Trade', 'TradeDurationSeconds') IS NULL
BEGIN
    ALTER TABLE [dbo].[Trade] ADD [TradeDurationSeconds] BIGINT NULL;
END

IF COL_LENGTH('dbo.Trade', 'IsAggregated') IS NULL
BEGIN
    ALTER TABLE [dbo].[Trade] ADD [IsAggregated] BIT NOT NULL DEFAULT 0;
END

IF COL_LENGTH('dbo.Trade', 'IsIncomplete') IS NULL
BEGIN
    ALTER TABLE [dbo].[Trade] ADD [IsIncomplete] BIT NOT NULL DEFAULT 0;
END

IF COL_LENGTH('dbo.Trade', 'Source') IS NULL
BEGIN
    ALTER TABLE [dbo].[Trade] ADD [Source] NVARCHAR(50) NOT NULL DEFAULT 'Manual';
END

IF COL_LENGTH('dbo.Trade', 'ProviderPositionId') IS NULL
BEGIN
    ALTER TABLE [dbo].[Trade] ADD [ProviderPositionId] NVARCHAR(100) NULL;
END

IF COL_LENGTH('dbo.Trade', 'ExitDetailsJson') IS NULL
BEGIN
    ALTER TABLE [dbo].[Trade] ADD [ExitDetailsJson] NVARCHAR(MAX) NULL;
END

-- 3. Table: MetaApiAccount (Provider link and synchronization state)
IF OBJECT_ID('dbo.MetaApiAccount', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MetaApiAccount] (
        [MetaApiAccountId] NVARCHAR(100) NOT NULL PRIMARY KEY,
        [TradingAccountId] INT NOT NULL,
        [StaffLoginId] INT NOT NULL,
        [AccountName] NVARCHAR(100) NOT NULL,
        [Login] NVARCHAR(50) NOT NULL,
        [Server] NVARCHAR(100) NOT NULL,
        [Platform] NVARCHAR(10) NOT NULL DEFAULT 'mt5',
        [Region] NVARCHAR(50) NOT NULL DEFAULT 'new-york',
        [EncryptedPassword] NVARCHAR(MAX) NULL,
        [State] NVARCHAR(50) NOT NULL DEFAULT 'DRAFT',
        [ConnectionStatus] NVARCHAR(50) NOT NULL DEFAULT 'DISCONNECTED',
        [Reliability] NVARCHAR(50) NULL DEFAULT 'regular',
        [LastSyncTimeUtc] DATETIME NULL,
        [LastDealSyncUtc] DATETIME NULL,
        [LastOrderSyncUtc] DATETIME NULL,
        [SyncStatus] NVARCHAR(50) NULL,
        [SyncMessage] NVARCHAR(MAX) NULL,
        [CreatedDateUtc] DATETIME NOT NULL DEFAULT GETUTCDATE(),
        [UpdatedDateUtc] DATETIME NOT NULL DEFAULT GETUTCDATE(),
        CONSTRAINT [FK_MetaApiAccount_TradingAccount] FOREIGN KEY ([TradingAccountId]) 
            REFERENCES [dbo].[TradingAccount]([TradingAccountId]) ON DELETE CASCADE,
        CONSTRAINT [FK_MetaApiAccount_StaffLogin] FOREIGN KEY ([StaffLoginId]) 
            REFERENCES [dbo].[StaffLogin]([StaffLoginId])
    );

    CREATE NONCLUSTERED INDEX [IX_MetaApiAccount_StaffLoginId] ON [dbo].[MetaApiAccount]([StaffLoginId]);
    CREATE NONCLUSTERED INDEX [IX_MetaApiAccount_TradingAccountId] ON [dbo].[MetaApiAccount]([TradingAccountId]);
END

-- 4. Table: Mt5Deal (Raw historical deals from MetaTrader 5)
IF OBJECT_ID('dbo.Mt5Deal', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Mt5Deal] (
        [DealTicket] BIGINT NOT NULL PRIMARY KEY,
        [TradingAccountId] INT NOT NULL,
        [MetaApiAccountId] NVARCHAR(100) NULL,
        [PositionTicket] BIGINT NOT NULL,
        [OrderTicket] BIGINT NULL,
        [Symbol] NVARCHAR(50) NOT NULL,
        [DealType] NVARCHAR(50) NOT NULL,
        [EntryType] NVARCHAR(50) NOT NULL,
        [Volume] DECIMAL(18,4) NOT NULL,
        [Price] DECIMAL(18,5) NOT NULL,
        [Profit] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [Commission] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [Swap] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [Fee] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [ExecutionTimeUtc] DATETIME NOT NULL,
        [Magic] BIGINT NULL DEFAULT 0,
        [Reason] NVARCHAR(50) NULL,
        [Comment] NVARCHAR(500) NULL,
        [Source] NVARCHAR(50) NOT NULL DEFAULT 'MetaApi',
        [CreatedDateUtc] DATETIME NOT NULL DEFAULT GETUTCDATE(),
        CONSTRAINT [FK_Mt5Deal_TradingAccount] FOREIGN KEY ([TradingAccountId]) 
            REFERENCES [dbo].[TradingAccount]([TradingAccountId]) ON DELETE CASCADE
    );

    CREATE NONCLUSTERED INDEX [IX_Mt5Deal_TradingAccountId_Pos] ON [dbo].[Mt5Deal]([TradingAccountId], [PositionTicket]);
    CREATE NONCLUSTERED INDEX [IX_Mt5Deal_ExecutionTimeUtc] ON [dbo].[Mt5Deal]([ExecutionTimeUtc]);
END

-- 5. Table: Mt5Order (Raw orders from MetaTrader 5)
IF OBJECT_ID('dbo.Mt5Order', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Mt5Order] (
        [OrderTicket] BIGINT NOT NULL PRIMARY KEY,
        [TradingAccountId] INT NOT NULL,
        [MetaApiAccountId] NVARCHAR(100) NULL,
        [PositionTicket] BIGINT NULL,
        [Symbol] NVARCHAR(50) NOT NULL,
        [OrderType] NVARCHAR(50) NOT NULL,
        [OrderState] NVARCHAR(50) NOT NULL,
        [VolumeInitial] DECIMAL(18,4) NOT NULL,
        [VolumeCurrent] DECIMAL(18,4) NOT NULL,
        [OpenPrice] DECIMAL(18,5) NOT NULL,
        [CurrentPrice] DECIMAL(18,5) NULL,
        [StopLoss] DECIMAL(18,5) NULL,
        [TakeProfit] DECIMAL(18,5) NULL,
        [SetupTimeUtc] DATETIME NOT NULL,
        [DoneTimeUtc] DATETIME NULL,
        [ExpirationTimeUtc] DATETIME NULL,
        [Reason] NVARCHAR(50) NULL,
        [Comment] NVARCHAR(500) NULL,
        [Source] NVARCHAR(50) NOT NULL DEFAULT 'MetaApi',
        [CreatedDateUtc] DATETIME NOT NULL DEFAULT GETUTCDATE(),
        CONSTRAINT [FK_Mt5Order_TradingAccount] FOREIGN KEY ([TradingAccountId]) 
            REFERENCES [dbo].[TradingAccount]([TradingAccountId]) ON DELETE CASCADE
    );

    CREATE NONCLUSTERED INDEX [IX_Mt5Order_TradingAccountId] ON [dbo].[Mt5Order]([TradingAccountId]);
    CREATE NONCLUSTERED INDEX [IX_Mt5Order_PositionTicket] ON [dbo].[Mt5Order]([PositionTicket]);
END

-- 6. Table: Mt5Position (Current open positions)
IF OBJECT_ID('dbo.Mt5Position', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Mt5Position] (
        [PositionTicket] BIGINT NOT NULL PRIMARY KEY,
        [TradingAccountId] INT NOT NULL,
        [MetaApiAccountId] NVARCHAR(100) NULL,
        [Symbol] NVARCHAR(50) NOT NULL,
        [PositionType] NVARCHAR(50) NOT NULL,
        [Volume] DECIMAL(18,4) NOT NULL,
        [OpenPrice] DECIMAL(18,5) NOT NULL,
        [CurrentPrice] DECIMAL(18,5) NOT NULL,
        [StopLoss] DECIMAL(18,5) NULL,
        [TakeProfit] DECIMAL(18,5) NULL,
        [FloatingProfit] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [RealizedProfit] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [Commission] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [Swap] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [OpenTimeUtc] DATETIME NOT NULL,
        [UpdateTimeUtc] DATETIME NULL,
        [Magic] BIGINT NULL DEFAULT 0,
        [Comment] NVARCHAR(500) NULL,
        [Source] NVARCHAR(50) NOT NULL DEFAULT 'MetaApi',
        [UpdatedDateUtc] DATETIME NOT NULL DEFAULT GETUTCDATE(),
        CONSTRAINT [FK_Mt5Position_TradingAccount] FOREIGN KEY ([TradingAccountId]) 
            REFERENCES [dbo].[TradingAccount]([TradingAccountId]) ON DELETE CASCADE
    );

    CREATE NONCLUSTERED INDEX [IX_Mt5Position_TradingAccountId] ON [dbo].[Mt5Position]([TradingAccountId]);
END

-- 7. Table: AccountSnapshot (Historical balance / equity curve points)
IF OBJECT_ID('dbo.AccountSnapshot', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[AccountSnapshot] (
        [SnapshotId] BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [TradingAccountId] INT NOT NULL,
        [SnapshotTimeUtc] DATETIME NOT NULL,
        [Balance] DECIMAL(18,2) NOT NULL,
        [Equity] DECIMAL(18,2) NOT NULL,
        [Margin] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [FreeMargin] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [MarginLevel] DECIMAL(18,2) NULL,
        [FloatingProfit] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [Source] NVARCHAR(50) NOT NULL DEFAULT 'MetaApi',
        CONSTRAINT [FK_AccountSnapshot_TradingAccount] FOREIGN KEY ([TradingAccountId]) 
            REFERENCES [dbo].[TradingAccount]([TradingAccountId]) ON DELETE CASCADE
    );

    CREATE NONCLUSTERED INDEX [IX_AccountSnapshot_TradingAccountId_Time] 
        ON [dbo].[AccountSnapshot]([TradingAccountId], [SnapshotTimeUtc]);
END

-- 8. Table: SyncHistory (Audit trail of every initial and incremental sync)
IF OBJECT_ID('dbo.SyncHistory', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[SyncHistory] (
        [SyncHistoryId] BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [TradingAccountId] INT NOT NULL,
        [MetaApiAccountId] NVARCHAR(100) NULL,
        [SyncType] NVARCHAR(50) NOT NULL,
        [StartTimeUtc] DATETIME NOT NULL,
        [EndTimeUtc] DATETIME NULL,
        [Status] NVARCHAR(50) NOT NULL,
        [DealsFetched] INT NOT NULL DEFAULT 0,
        [OrdersFetched] INT NOT NULL DEFAULT 0,
        [PositionsFetched] INT NOT NULL DEFAULT 0,
        [TradesAggregated] INT NOT NULL DEFAULT 0,
        [ErrorMessage] NVARCHAR(MAX) NULL,
        CONSTRAINT [FK_SyncHistory_TradingAccount] FOREIGN KEY ([TradingAccountId]) 
            REFERENCES [dbo].[TradingAccount]([TradingAccountId]) ON DELETE CASCADE
    );

    CREATE NONCLUSTERED INDEX [IX_SyncHistory_TradingAccountId] 
        ON [dbo].[SyncHistory]([TradingAccountId], [StartTimeUtc]);
END

-- Indexes on Trade for Fast Querying & Reconciliation
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Trade_PositionTicket' AND object_id = OBJECT_ID('dbo.Trade'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_Trade_PositionTicket] ON [dbo].[Trade]([PositionTicket]);
END

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Trade_Source_TradingAccount' AND object_id = OBJECT_ID('dbo.Trade'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_Trade_Source_TradingAccount] ON [dbo].[Trade]([TradingAccountId], [Source]);
END

PRINT 'Additive migration script executed successfully.';
