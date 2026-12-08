USE MyTradeLab;
SET NOCOUNT ON;

-- 1. App
IF OBJECT_ID('App', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[App] (
        [AppId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [AppKey] UNIQUEIDENTIFIER NOT NULL,
        [KeyFor] TINYINT NOT NULL,
        [Status] TINYINT NOT NULL
    );
END

-- 2. State & StateMaster
IF OBJECT_ID('State', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[State] (
        [StateId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [StateName] NVARCHAR(100) NOT NULL,
        [StateCode] MONEY NULL,
        [Status] TINYINT NOT NULL,
        [UpdatedBy] INT NULL,
        [UpdatedDate] DATETIME NULL
    );
END

IF OBJECT_ID('StateMaster', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[StateMaster] (
        [StateId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [StateName] NVARCHAR(100) NOT NULL,
        [StateCode] MONEY NULL,
        [Status] TINYINT NOT NULL,
        [UpdatedBy] INT NULL,
        [UpdatedDate] DATETIME NULL
    );
END

-- 3. District
IF OBJECT_ID('District', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[District] (
        [DistrictId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [DistrictName] NVARCHAR(100) NOT NULL,
        [StateId] INT NULL
    );
END

-- 4. City
IF OBJECT_ID('City', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[City] (
        [CityId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [StateId] INT NULL,
        [CityName] NVARCHAR(100) NOT NULL,
        [Status] TINYINT NOT NULL,
        [UpdatedBy] INT NULL,
        [UpdatedDate] DATETIME NULL
    );
END

-- 5. Company
IF OBJECT_ID('Company', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Company] (
        [CompanyId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [CompanyName] NVARCHAR(200) NOT NULL,
        [ShortName] NVARCHAR(50) NULL,
        [CompanyAddress] NVARCHAR(500) NULL,
        [CityName] NVARCHAR(100) NULL,
        [DistrictName] NVARCHAR(100) NULL,
        [StateName] NVARCHAR(100) NULL,
        [PinCode] NVARCHAR(20) NULL,
        [Email] NVARCHAR(100) NULL,
        [MobileNo] NVARCHAR(50) NULL,
        [AlternateNo] NVARCHAR(50) NULL,
        [Website] NVARCHAR(200) NULL,
        [LogoPNG] NVARCHAR(300) NULL,
        [Logo] NVARCHAR(300) NULL,
        [Status] TINYINT NOT NULL,
        [UpdatedBy] INT NULL,
        [UpdatedOn] DATETIME NULL
    );
END

-- 6. Department
IF OBJECT_ID('Department', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Department] (
        [DepartmentId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [DepartmentName] NVARCHAR(100) NOT NULL,
        [Status] TINYINT NOT NULL
    );
END

-- 7. Designation
IF OBJECT_ID('Designation', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Designation] (
        [DesignationId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [DesignationName] NVARCHAR(100) NOT NULL,
        [Status] TINYINT NOT NULL
    );
END

-- 8. Staff
IF OBJECT_ID('Staff', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Staff] (
        [StaffId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [StaffName] NVARCHAR(100) NOT NULL,
        [StaffCode] NVARCHAR(50) NULL,
        [DesignationId] INT NULL,
        [StaffType] TINYINT NULL,
        [FatherName] NVARCHAR(100) NULL,
        [MobileNo] NVARCHAR(50) NULL,
        [AlternateNo] NVARCHAR(50) NULL,
        [Email] NVARCHAR(100) NULL,
        [Gender] TINYINT NULL,
        [StaffPhoto] NVARCHAR(300) NULL,
        [Qualification] NVARCHAR(200) NULL,
        [FullAddress] NVARCHAR(500) NULL,
        [JoinDate] DATETIME NULL,
        [DepartmentId] INT NULL,
        [Status] TINYINT NOT NULL,
        [UpdatedBy] INT NULL,
        [UpdatedDate] DATETIME NULL,
        [CreatedBy] INT NULL,
        [CreatedDate] DATETIME NULL,
        [DOB] DATE NULL
    );
END

-- 9. StaffLogin
IF OBJECT_ID('StaffLogin', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[StaffLogin] (
        [StaffLoginId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [StaffId] INT NOT NULL,
        [UserName] NVARCHAR(100) NOT NULL,
        [LoginPassword] NVARCHAR(200) NOT NULL,
        [UpdatedBy] INT NULL,
        [UpdatedDate] DATETIME NULL,
        [CreatedBy] INT NULL,
        [CreatedDate] DATETIME NULL,
        [Status] TINYINT NOT NULL
    );
END

-- 10. Role
IF OBJECT_ID('Role', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Role] (
        [RoleId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [RoleTitle] NVARCHAR(100) NOT NULL,
        [Status] TINYINT NOT NULL,
        [UpdatedBy] INT NULL,
        [UpdatedDate] DATE NULL
    );
END

-- 11. PageGroup
IF OBJECT_ID('PageGroup', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[PageGroup] (
        [PageGroupId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [PageGroupName] NVARCHAR(100) NOT NULL,
        [Status] TINYINT NOT NULL,
        [UpdatedBy] INT NULL,
        [UpdatedDate] DATE NULL
    );
END

-- 12. Page
IF OBJECT_ID('Page', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Page] (
        [PageId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [PageGroupId] INT NULL,
        [PageName] NVARCHAR(100) NOT NULL,
        [PageUrl] NVARCHAR(200) NOT NULL,
        [Status] TINYINT NOT NULL,
        [UpdatedBy] INT NULL,
        [UpdatedDate] DATE NULL
    );
END

-- 13. Menu
IF OBJECT_ID('Menu', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Menu] (
        [MenuId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [MenuTitle] NVARCHAR(100) NOT NULL,
        [PageId] INT NULL,
        [MenuNo] INT NULL,
        [ParentMenuId] INT NULL,
        [MenuIcon] NVARCHAR(50) NULL,
        [Status] TINYINT NOT NULL,
        [UpdatedBy] INT NULL,
        [UpdatedDate] DATE NULL
    );
END

-- 14. RoleMenu
IF OBJECT_ID('RoleMenu', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[RoleMenu] (
        [RoleMenuId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [RoleId] INT NOT NULL,
        [MenuId] INT NOT NULL,
        [UpdatedBy] INT NULL,
        [UpdatedDate] DATE NULL,
        [CanEdit] BIT NULL,
        [CanDelete] BIT NULL,
        [CanCreate] BIT NULL
    );
END

-- 15. StaffLoginRole
IF OBJECT_ID('StaffLoginRole', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[StaffLoginRole] (
        [StaffLoginRoleId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [StaffLoginId] INT NOT NULL,
        [RoleId] INT NOT NULL,
        [UpdatedBy] INT NULL,
        [UpdatedDate] DATE NULL
    );
END

-- 16. LoginLog
IF OBJECT_ID('LoginLog', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[LoginLog] (
        [LoginLogId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [UserName] NVARCHAR(100) NULL,
        [LoginPassword] NVARCHAR(200) NULL,
        [ClientBrowser] NVARCHAR(100) NULL,
        [LoginDevice] NVARCHAR(50) NULL,
        [IPAddress] NVARCHAR(50) NULL,
        [ReferrerUrl] NVARCHAR(300) NULL,
        [LoginResult] TINYINT NOT NULL,
        [LoginTime] DATETIME NULL,
        [LastUpdatedOn] DATETIME NULL,
        [UserType] TINYINT NULL,
        [GoogleLocation] NVARCHAR(300) NULL,
        [IMEINo] NVARCHAR(100) NULL
    );
END

-- 17. Backup & Database
IF OBJECT_ID('Backup', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Backup] (
        [BackupId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [BackupFile] NVARCHAR(300) NULL,
        [CreatedBy] INT NULL,
        [CreatedOn] DATETIME NULL,
        [BackupStatus] TINYINT NULL,
        [ErrorMessage] NVARCHAR(MAX) NULL,
        [BackupDatabase] NVARCHAR(MAX) NULL
    );
END

IF OBJECT_ID('Database', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Database] (
        [DatabaseId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [DatabaseName] NVARCHAR(100) NOT NULL,
        [Status] TINYINT NOT NULL,
        [CreatedBy] INT NULL,
        [CreatedOn] DATETIME NULL,
        [UpdatedBy] INT NULL,
        [UpdatedOn] DATETIME NULL
    );
END

-- 18. TradingAccount (MyTradeLab)
IF OBJECT_ID('TradingAccount', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[TradingAccount] (
        [TradingAccountId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [AccountName] NVARCHAR(100) NOT NULL,
        [Broker] NVARCHAR(100) NOT NULL,
        [AccountNumber] NVARCHAR(50) NOT NULL,
        [ServerName] NVARCHAR(100) NULL,
        [AccountType] TINYINT NOT NULL DEFAULT 1, -- 1=Demo, 2=Live, 3=PropFirmEvaluation, 4=PropFirmFunded
        [InitialBalance] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [CurrentBalance] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [CurrentEquity] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [Currency] NVARCHAR(10) NOT NULL DEFAULT 'USD',
        [Status] TINYINT NOT NULL DEFAULT 1,
        [CreatedBy] INT NULL,
        [CreatedDate] DATETIME NULL,
        [UpdatedBy] INT NULL,
        [UpdatedDate] DATETIME NULL
    );
END

-- 19. Trade (MyTradeLab)
IF OBJECT_ID('Trade', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Trade] (
        [TradeId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [TradingAccountId] INT NOT NULL,
        [Symbol] NVARCHAR(20) NOT NULL,
        [TradeType] TINYINT NOT NULL, -- 1=Buy, 2=Sell
        [Volume] DECIMAL(18,4) NOT NULL,
        [OpenPrice] DECIMAL(18,5) NOT NULL,
        [ClosePrice] DECIMAL(18,5) NULL,
        [StopLoss] DECIMAL(18,5) NULL,
        [TakeProfit] DECIMAL(18,5) NULL,
        [OpenTime] DATETIME NOT NULL,
        [CloseTime] DATETIME NULL,
        [Commission] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [Swap] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [NetProfit] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [RMultiple] DECIMAL(18,2) NULL,
        [SetupStrategy] NVARCHAR(100) NULL,
        [SessionName] NVARCHAR(50) NULL,
        [ScreenshotUrl] NVARCHAR(500) NULL,
        [Notes] NVARCHAR(MAX) NULL,
        [Status] TINYINT NOT NULL DEFAULT 1,
        [CreatedBy] INT NULL,
        [CreatedDate] DATETIME NULL,
        [UpdatedBy] INT NULL,
        [UpdatedDate] DATETIME NULL,
        CONSTRAINT [FK_Trade_TradingAccount] FOREIGN KEY ([TradingAccountId]) REFERENCES [dbo].[TradingAccount]([TradingAccountId])
    );
END

-- 20. AccountRule (MyTradeLab Funded Risk Management)
IF OBJECT_ID('AccountRule', 'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[AccountRule] (
        [AccountRuleId] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [TradingAccountId] INT NOT NULL,
        [MaxDailyLossPercent] DECIMAL(5,2) NULL,
        [MaxOverallDrawdownPercent] DECIMAL(5,2) NULL,
        [ProfitTargetPercent] DECIMAL(5,2) NULL,
        [MaxDailyLossAmount] DECIMAL(18,2) NULL,
        [MaxOverallDrawdownAmount] DECIMAL(18,2) NULL,
        [ProfitTargetAmount] DECIMAL(18,2) NULL,
        [DailyStartingEquity] DECIMAL(18,2) NULL,
        [Status] TINYINT NOT NULL DEFAULT 1,
        [CreatedBy] INT NULL,
        [CreatedDate] DATETIME NULL,
        [UpdatedBy] INT NULL,
        [UpdatedDate] DATETIME NULL,
        CONSTRAINT [FK_AccountRule_TradingAccount] FOREIGN KEY ([TradingAccountId]) REFERENCES [dbo].[TradingAccount]([TradingAccountId])
    );
END

-- =============================================
-- SEED DATA
-- =============================================

-- Seed AppKey (matches constant-data.ts: 52F4785C-7EE7-426E-A1AE-C2300972E70A)
IF NOT EXISTS (SELECT 1 FROM [dbo].[App] WHERE [AppKey] = '52F4785C-7EE7-426E-A1AE-C2300972E70A')
BEGIN
    INSERT INTO [dbo].[App] ([AppKey], [KeyFor], [Status])
    VALUES ('52F4785C-7EE7-426E-A1AE-C2300972E70A', 1, 1);
END

-- Seed SuperAdmin Role
IF NOT EXISTS (SELECT 1 FROM [dbo].[Role] WHERE [RoleId] = 1)
BEGIN
    SET IDENTITY_INSERT [dbo].[Role] ON;
    INSERT INTO [dbo].[Role] ([RoleId], [RoleTitle], [Status], [UpdatedDate])
    VALUES (1, 'SuperAdmin', 1, GETDATE());
    SET IDENTITY_INSERT [dbo].[Role] OFF;
END

-- Seed Department & Designation
IF NOT EXISTS (SELECT 1 FROM [dbo].[Department] WHERE [DepartmentId] = 1)
BEGIN
    SET IDENTITY_INSERT [dbo].[Department] ON;
    INSERT INTO [dbo].[Department] ([DepartmentId], [DepartmentName], [Status])
    VALUES (1, 'Trading Desk', 1);
    SET IDENTITY_INSERT [dbo].[Department] OFF;
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[Designation] WHERE [DesignationId] = 1)
BEGIN
    SET IDENTITY_INSERT [dbo].[Designation] ON;
    INSERT INTO [dbo].[Designation] ([DesignationId], [DesignationName], [Status])
    VALUES (1, 'Lead Trader', 1);
    SET IDENTITY_INSERT [dbo].[Designation] OFF;
END

-- Seed Staff & StaffLogin
IF NOT EXISTS (SELECT 1 FROM [dbo].[Staff] WHERE [StaffId] = 1)
BEGIN
    SET IDENTITY_INSERT [dbo].[Staff] ON;
    INSERT INTO [dbo].[Staff] ([StaffId], [StaffName], [StaffCode], [DesignationId], [DepartmentId], [Status], [CreatedDate])
    VALUES (1, 'Administrator', 'ADM001', 1, 1, 1, GETDATE());
    SET IDENTITY_INSERT [dbo].[Staff] OFF;
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[StaffLogin] WHERE [StaffLoginId] = 1)
BEGIN
    SET IDENTITY_INSERT [dbo].[StaffLogin] ON;
    INSERT INTO [dbo].[StaffLogin] ([StaffLoginId], [StaffId], [UserName], [LoginPassword], [Status], [CreatedDate])
    VALUES (1, 1, 'admin', 'admin@123', 1, GETDATE());
    SET IDENTITY_INSERT [dbo].[StaffLogin] OFF;
END

-- Seed StaffLoginRole
IF NOT EXISTS (SELECT 1 FROM [dbo].[StaffLoginRole] WHERE [StaffLoginId] = 1 AND [RoleId] = 1)
BEGIN
    INSERT INTO [dbo].[StaffLoginRole] ([StaffLoginId], [RoleId], [UpdatedDate])
    VALUES (1, 1, GETDATE());
END

-- Seed Company
IF NOT EXISTS (SELECT 1 FROM [dbo].[Company] WHERE [CompanyId] = 1)
BEGIN
    SET IDENTITY_INSERT [dbo].[Company] ON;
    INSERT INTO [dbo].[Company] ([CompanyId], [CompanyName], [ShortName], [Status], [UpdatedOn])
    VALUES (1, 'MyTradeLab Proprietary Desk', 'MyTradeLab', 1, GETDATE());
    SET IDENTITY_INSERT [dbo].[Company] OFF;
END

-- Seed Menus & Pages
IF NOT EXISTS (SELECT 1 FROM [dbo].[PageGroup] WHERE [PageGroupId] = 1)
BEGIN
    SET IDENTITY_INSERT [dbo].[PageGroup] ON;
    INSERT INTO [dbo].[PageGroup] ([PageGroupId], [PageGroupName], [Status], [UpdatedDate])
    VALUES (1, 'Trading Lab', 1, GETDATE()), (2, 'Administration', 1, GETDATE());
    SET IDENTITY_INSERT [dbo].[PageGroup] OFF;
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[Page] WHERE [PageId] = 1)
BEGIN
    SET IDENTITY_INSERT [dbo].[Page] ON;
    INSERT INTO [dbo].[Page] ([PageId], [PageGroupId], [PageName], [PageUrl], [Status], [UpdatedDate])
    VALUES 
        (1, 1, 'Dashboard', 'admin-dashboard', 1, GETDATE()),
        (2, 1, 'Trading Accounts', 'trading-accounts', 1, GETDATE()),
        (3, 1, 'Trade Journal', 'trade-journal', 1, GETDATE()),
        (4, 1, 'Risk Manager', 'risk-manager', 1, GETDATE()),
        (5, 2, 'Roles', 'role', 1, GETDATE()),
        (6, 2, 'Users', 'staffLogin', 1, GETDATE()),
        (7, 2, 'Menus', 'menu', 1, GETDATE());
    SET IDENTITY_INSERT [dbo].[Page] OFF;
END

IF NOT EXISTS (SELECT 1 FROM [dbo].[Menu] WHERE [MenuId] = 1)
BEGIN
    SET IDENTITY_INSERT [dbo].[Menu] ON;
    INSERT INTO [dbo].[Menu] ([MenuId], [MenuTitle], [PageId], [MenuNo], [ParentMenuId], [MenuIcon], [Status], [UpdatedDate])
    VALUES
        (1, 'Dashboard', 1, 1, NULL, 'bi bi-grid', 1, GETDATE()),
        (2, 'Trading Lab', NULL, 2, NULL, 'bi bi-graph-up', 1, GETDATE()),
        (3, 'Accounts', 2, 1, 2, 'bi bi-wallet2', 1, GETDATE()),
        (4, 'Trade Journal', 3, 2, 2, 'bi bi-journal-text', 1, GETDATE()),
        (5, 'Risk Manager', 4, 3, 2, 'bi bi-shield-check', 1, GETDATE()),
        (6, 'Settings', NULL, 3, NULL, 'bi bi-gear', 1, GETDATE()),
        (7, 'Roles', 5, 1, 6, 'bi bi-person-badge', 1, GETDATE()),
        (8, 'Users', 6, 2, 6, 'bi bi-people', 1, GETDATE()),
        (9, 'Menus', 7, 3, 6, 'bi bi-list', 1, GETDATE());
    SET IDENTITY_INSERT [dbo].[Menu] OFF;
END

-- Grant all menus to SuperAdmin (RoleId 1)
IF NOT EXISTS (SELECT 1 FROM [dbo].[RoleMenu] WHERE [RoleId] = 1)
BEGIN
    INSERT INTO [dbo].[RoleMenu] ([RoleId], [MenuId], [CanCreate], [CanEdit], [CanDelete], [UpdatedDate])
    SELECT 1, [MenuId], 1, 1, 1, GETDATE() FROM [dbo].[Menu];
END

PRINT 'MyTradeLab database schema and seed data created successfully!';
