$conn = New-Object System.Data.SqlClient.SqlConnection("Server=.\SQLEXPRESS01;Database=MyTradeLab;Integrated Security=True;")
$conn.Open()
$cmd = $conn.CreateCommand()

# 1. Create or ensure TradingAccount 1 for StaffLoginId 1 (admin)
$cmd.CommandText = @"
IF NOT EXISTS (SELECT 1 FROM TradingAccount WHERE TradingAccountId = 1)
BEGIN
    SET IDENTITY_INSERT TradingAccount ON;
    INSERT INTO TradingAccount (
        TradingAccountId, AccountName, Broker, AccountNumber, ServerName, AccountType,
        InitialBalance, CurrentBalance, CurrentEquity, Currency, Status,
        CreatedBy, CreatedDate, UpdatedBy, UpdatedDate, Provider, Platform,
        Leverage, Margin, FreeMargin, MarginLevel, FloatingProfit, ConnectionStatus
    ) VALUES (
        1, 'Apex Pro $100k', 'IC Markets', '8829104', 'ICMarkets-Live01', 1,
        100000.00, 103130.00, 103130.00, 'USD', 1,
        1, GETUTCDATE(), 1, GETUTCDATE(), 'Local', 'MT5',
        100, 0, 103130.00, 0, 0, 'CONNECTED'
    );
    SET IDENTITY_INSERT TradingAccount OFF;
END

IF NOT EXISTS (SELECT 1 FROM TradingAccount WHERE TradingAccountId = 2)
BEGIN
    SET IDENTITY_INSERT TradingAccount ON;
    INSERT INTO TradingAccount (
        TradingAccountId, AccountName, Broker, AccountNumber, ServerName, AccountType,
        InitialBalance, CurrentBalance, CurrentEquity, Currency, Status,
        CreatedBy, CreatedDate, UpdatedBy, UpdatedDate, Provider, Platform,
        Leverage, Margin, FreeMargin, MarginLevel, FloatingProfit, ConnectionStatus
    ) VALUES (
        2, 'TraderDemo Private', 'FTMO', '5510293', 'FTMO-Server2', 1,
        50000.00, 50000.00, 50000.00, 'USD', 1,
        2, GETUTCDATE(), 2, GETUTCDATE(), 'Local', 'MT5',
        100, 0, 50000.00, 0, 0, 'CONNECTED'
    );
    SET IDENTITY_INSERT TradingAccount OFF;
END
"@
$cmd.ExecuteNonQuery()
Write-Output "TradingAccounts initialized."
$conn.Close()
