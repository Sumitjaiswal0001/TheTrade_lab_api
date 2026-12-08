$conn = New-Object System.Data.SqlClient.SqlConnection("Server=.\SQLEXPRESS01;Database=MyTradeLab;Integrated Security=True;")
$conn.Open()
$cmd = $conn.CreateCommand()

$cmd.CommandText = "DELETE FROM Trade WHERE TradingAccountId = 1"
$cmd.ExecuteNonQuery()

$tradeList = @(
    # [Symbol, Session, Setup, Vol, PnL, R, Mistakes, DayOffset, IsFriday]
    # 1. XAUUSD London (losses/mistakes)
    @("XAUUSD", "London", "Fair Value Gap & Liquidity Sweep", 0.50, -320.00, -1.00, "CHASING_ENTRIES", 1, $false),
    @("XAUUSD", "London", "London Open Breakout", 0.50, -280.00, -1.00, "MOVING_STOP_LOSS", 2, $false),
    @("XAUUSD", "London", "Fair Value Gap & Liquidity Sweep", 0.75, -450.00, -1.20, "OVERSIZING,CHASING_ENTRIES", 3, $false),
    @("XAUUSD", "London", "London Open Breakout", 0.50, 480.00, 2.50, "DISCIPLINED", 4, $false),
    @("XAUUSD", "London", "Volume Profile & POC Retest", 0.50, -210.00, -1.00, "CHASING_ENTRIES", 5, $true), # Friday
    @("XAUUSD", "London", "Fair Value Gap & Liquidity Sweep", 0.50, -310.00, -1.00, "FOMO", 5, $true), # Friday
    @("XAUUSD", "London", "London Open Breakout", 0.50, 520.00, 2.70, "DISCIPLINED", 7, $false),
    @("XAUUSD", "London", "Volume Profile & POC Retest", 0.50, -250.00, -1.00, "CHASING_ENTRIES", 8, $false),
    @("XAUUSD", "London", "Fair Value Gap & Liquidity Sweep", 0.50, -270.00, -1.00, "MOVING_STOP_LOSS", 9, $false),
    @("XAUUSD", "London", "London Open Breakout", 0.50, -300.00, -1.00, "OVERSIZING", 10, $false),
    @("XAUUSD", "London", "Fair Value Gap & Liquidity Sweep", 0.50, 440.00, 2.30, "DISCIPLINED", 11, $false),
    @("XAUUSD", "London", "Volume Profile & POC Retest", 0.50, -260.00, -1.00, "CHASING_ENTRIES", 12, $true), # Friday
    @("XAUUSD", "London", "Fair Value Gap & Liquidity Sweep", 0.50, -290.00, -1.00, "CHASING_ENTRIES", 13, $false),
    @("XAUUSD", "London", "London Open Breakout", 0.50, 410.00, 2.20, "DISCIPLINED", 14, $false),
    @("XAUUSD", "London", "Volume Profile & POC Retest", 0.50, -260.00, -1.00, "MOVING_STOP_LOSS", 15, $false),

    # 2. XAUUSD NYAM (high win rate)
    @("XAUUSD", "NYAM", "London Open Breakout", 0.50, 620.00, 3.10, "DISCIPLINED", 1, $false),
    @("XAUUSD", "NYAM", "Fair Value Gap & Liquidity Sweep", 0.50, 510.00, 2.50, "DISCIPLINED", 2, $false),
    @("XAUUSD", "NYAM", "Volume Profile & POC Retest", 0.50, -200.00, -1.00, "DISCIPLINED", 3, $false),
    @("XAUUSD", "NYAM", "Fair Value Gap & Liquidity Sweep", 0.50, 480.00, 2.40, "DISCIPLINED", 4, $false),
    @("XAUUSD", "NYAM", "London Open Breakout", 0.50, 590.00, 3.00, "DISCIPLINED", 6, $false),
    @("XAUUSD", "NYAM", "Fair Value Gap & Liquidity Sweep", 0.50, -210.00, -1.00, "DISCIPLINED", 7, $false),
    @("XAUUSD", "NYAM", "Volume Profile & POC Retest", 0.50, 310.00, 1.50, "DISCIPLINED", 8, $false),
    @("XAUUSD", "NYAM", "London Open Breakout", 0.50, 640.00, 3.20, "DISCIPLINED", 9, $false),
    @("XAUUSD", "NYAM", "Fair Value Gap & Liquidity Sweep", 0.50, -220.00, -1.00, "DISCIPLINED", 10, $false),
    @("XAUUSD", "NYAM", "London Open Breakout", 0.50, 580.00, 2.90, "DISCIPLINED", 11, $false),

    # 3. EURUSD London
    @("EURUSD", "London", "Fair Value Gap & Liquidity Sweep", 1.00, 340.00, 2.10, "DISCIPLINED", 1, $false),
    @("EURUSD", "London", "Fair Value Gap & Liquidity Sweep", 1.00, -180.00, -1.00, "DISCIPLINED", 2, $false),
    @("EURUSD", "London", "London Open Breakout", 1.00, 460.00, 2.80, "DISCIPLINED", 3, $false),
    @("EURUSD", "London", "Volume Profile & POC Retest", 1.00, 220.00, 1.30, "DISCIPLINED", 4, $false),
    @("EURUSD", "London", "Fair Value Gap & Liquidity Sweep", 1.00, -190.00, -1.00, "CHASING_ENTRIES", 5, $true), # Friday
    @("EURUSD", "London", "Volume Profile & POC Retest", 1.00, -210.00, -1.00, "MOVING_STOP_LOSS", 5, $true), # Friday
    @("EURUSD", "London", "London Open Breakout", 1.00, 510.00, 3.00, "DISCIPLINED", 7, $false),
    @("EURUSD", "London", "Fair Value Gap & Liquidity Sweep", 1.00, 320.00, 2.00, "DISCIPLINED", 8, $false),
    @("EURUSD", "London", "Volume Profile & POC Retest", 1.00, -170.00, -1.00, "DISCIPLINED", 9, $false),
    @("EURUSD", "London", "London Open Breakout", 1.00, 490.00, 2.90, "DISCIPLINED", 10, $false),

    # 4. EURUSD NYAM
    @("EURUSD", "NYAM", "Fair Value Gap & Liquidity Sweep", 1.00, 380.00, 2.30, "DISCIPLINED", 1, $false),
    @("EURUSD", "NYAM", "Fair Value Gap & Liquidity Sweep", 1.00, 350.00, 2.10, "DISCIPLINED", 2, $false),
    @("EURUSD", "NYAM", "Volume Profile & POC Retest", 1.00, -180.00, -1.00, "DISCIPLINED", 3, $false),
    @("EURUSD", "NYAM", "London Open Breakout", 1.00, 520.00, 3.10, "DISCIPLINED", 4, $false),
    @("EURUSD", "NYAM", "Fair Value Gap & Liquidity Sweep", 1.00, 360.00, 2.20, "DISCIPLINED", 6, $false),
    @("EURUSD", "NYAM", "Volume Profile & POC Retest", 1.00, 210.00, 1.30, "DISCIPLINED", 7, $false),
    @("EURUSD", "NYAM", "Fair Value Gap & Liquidity Sweep", 1.00, -190.00, -1.00, "DISCIPLINED", 8, $false),
    @("EURUSD", "NYAM", "London Open Breakout", 1.00, 490.00, 2.90, "DISCIPLINED", 9, $false),
    @("EURUSD", "NYAM", "Fair Value Gap & Liquidity Sweep", 1.00, 370.00, 2.20, "DISCIPLINED", 11, $false),
    @("EURUSD", "NYAM", "Volume Profile & POC Retest", 1.00, -180.00, -1.00, "DISCIPLINED", 12, $true), # Friday
    @("EURUSD", "NYAM", "Fair Value Gap & Liquidity Sweep", 1.00, -190.00, -1.00, "DISCIPLINED", 12, $true), # Friday
    @("EURUSD", "NYAM", "London Open Breakout", 1.00, 530.00, 3.10, "DISCIPLINED", 13, $false),

    # 5. GBPUSD Asia & NYAM
    @("GBPUSD", "Asia", "Volume Profile & POC Retest", 0.50, -160.00, -1.00, "DISCIPLINED", 2, $false),
    @("GBPUSD", "Asia", "Fair Value Gap & Liquidity Sweep", 0.50, 210.00, 1.80, "DISCIPLINED", 3, $false),
    @("GBPUSD", "Asia", "Volume Profile & POC Retest", 0.50, -170.00, -1.00, "DISCIPLINED", 4, $false),
    @("GBPUSD", "Asia", "Fair Value Gap & Liquidity Sweep", 0.50, -180.00, -1.00, "CHASING_ENTRIES", 5, $true), # Friday
    @("GBPUSD", "Asia", "Fair Value Gap & Liquidity Sweep", 0.50, 220.00, 1.90, "DISCIPLINED", 7, $false),

    @("GBPUSD", "NYAM", "London Open Breakout", 0.80, 420.00, 2.60, "DISCIPLINED", 1, $false),
    @("GBPUSD", "NYAM", "Fair Value Gap & Liquidity Sweep", 0.80, 330.00, 2.10, "DISCIPLINED", 2, $false),
    @("GBPUSD", "NYAM", "Volume Profile & POC Retest", 0.80, -210.00, -1.00, "DISCIPLINED", 3, $false),
    @("GBPUSD", "NYAM", "London Open Breakout", 0.80, 460.00, 2.80, "DISCIPLINED", 6, $false),
    @("GBPUSD", "NYAM", "Fair Value Gap & Liquidity Sweep", 0.80, -220.00, -1.00, "DISCIPLINED", 7, $false),
    @("GBPUSD", "NYAM", "Volume Profile & POC Retest", 0.80, 220.00, 1.40, "DISCIPLINED", 8, $false),
    @("GBPUSD", "NYAM", "London Open Breakout", 0.80, 440.00, 2.70, "DISCIPLINED", 9, $false),
    @("GBPUSD", "NYAM", "Fair Value Gap & Liquidity Sweep", 0.80, -210.00, -1.00, "DISCIPLINED", 12, $true) # Friday
)

# Reference Friday
$now = [DateTime]::UtcNow
$daysUntilFriday = ([int][DayOfWeek]::Friday - [int]$now.DayOfWeek)
if ($daysUntilFriday -gt 0) { $daysUntilFriday -= 7 }
$lastFriday = $now.Date.AddDays($daysUntilFriday)

$baseDate = $now.Date.AddDays(-25)

foreach ($t in $tradeList) {
    $sym = $t[0]
    $sess = $t[1]
    $strat = $t[2]
    $vol = [decimal]$t[3]
    $pnl = [decimal]$t[4]
    $r = [decimal]$t[5]
    $mistake = $t[6]
    $offset = [int]$t[7]
    $isFri = [bool]$t[8]

    $stratId = 1
    if ($strat -like "*Volume*") { $stratId = 2 }
    elseif ($strat -like "*London Open*") { $stratId = 3 }

    $tradeDate = if ($isFri) { $lastFriday.AddDays(-7 * ($offset % 3)) } else { $baseDate.AddDays($offset) }
    if ($sess -eq "London") { $tradeDate = $tradeDate.Date.AddHours(9).AddMinutes(15) }
    elseif ($sess -eq "NYAM") { $tradeDate = $tradeDate.Date.AddHours(14).AddMinutes(30) }
    else { $tradeDate = $tradeDate.Date.AddHours(3).AddMinutes(0) }

    $closeDate = $tradeDate.AddMinutes(45)
    $tradeType = if ($pnl -gt 0) { [byte]1 } else { [byte]2 }
    $openPrice = if ($sym -eq "XAUUSD") { 2720.50 } elseif ($sym -eq "EURUSD") { 1.0850 } else { 1.2950 }
    $closePrice = if ($pnl -gt 0) { $openPrice + 1.50 } else { $openPrice - 1.20 }

    $cmd.Parameters.Clear()
    $cmd.CommandText = @"
INSERT INTO Trade (
    TradingAccountId, Symbol, TradeType, Volume, OpenPrice, ClosePrice,
    OpenTime, CloseTime, Commission, Swap, NetProfit, GrossProfit, Fee,
    RMultiple, SetupStrategy, StrategyId, SessionName, MistakeTags, Status,
    CreatedBy, CreatedDate, Source, IsAggregated, IsIncomplete
) VALUES (
    @TradingAccountId, @Symbol, @TradeType, @Volume, @OpenPrice, @ClosePrice,
    @OpenTime, @CloseTime, @Commission, @Swap, @NetProfit, @GrossProfit, @Fee,
    @RMultiple, @SetupStrategy, @StrategyId, @SessionName, @MistakeTags, @Status,
    @CreatedBy, @CreatedDate, @Source, @IsAggregated, @IsIncomplete
)
"@
    $cmd.Parameters.Add("@TradingAccountId", [System.Data.SqlDbType]::Int).Value = 1
    $cmd.Parameters.Add("@Symbol", [System.Data.SqlDbType]::NVarChar).Value = $sym
    $cmd.Parameters.Add("@TradeType", [System.Data.SqlDbType]::TinyInt).Value = $tradeType
    $cmd.Parameters.Add("@Volume", [System.Data.SqlDbType]::Decimal).Value = $vol
    $cmd.Parameters.Add("@OpenPrice", [System.Data.SqlDbType]::Decimal).Value = $openPrice
    $cmd.Parameters.Add("@ClosePrice", [System.Data.SqlDbType]::Decimal).Value = $closePrice
    $cmd.Parameters.Add("@OpenTime", [System.Data.SqlDbType]::DateTime).Value = $tradeDate
    $cmd.Parameters.Add("@CloseTime", [System.Data.SqlDbType]::DateTime).Value = $closeDate
    $cmd.Parameters.Add("@Commission", [System.Data.SqlDbType]::Decimal).Value = -3.50
    $cmd.Parameters.Add("@Swap", [System.Data.SqlDbType]::Decimal).Value = 0.00
    $cmd.Parameters.Add("@NetProfit", [System.Data.SqlDbType]::Decimal).Value = $pnl
    $cmd.Parameters.Add("@GrossProfit", [System.Data.SqlDbType]::Decimal).Value = $pnl
    $cmd.Parameters.Add("@Fee", [System.Data.SqlDbType]::Decimal).Value = 0.00
    $cmd.Parameters.Add("@RMultiple", [System.Data.SqlDbType]::Decimal).Value = $r
    $cmd.Parameters.Add("@SetupStrategy", [System.Data.SqlDbType]::NVarChar).Value = $strat
    $cmd.Parameters.Add("@StrategyId", [System.Data.SqlDbType]::Int).Value = $stratId
    $cmd.Parameters.Add("@SessionName", [System.Data.SqlDbType]::NVarChar).Value = $sess
    $cmd.Parameters.Add("@MistakeTags", [System.Data.SqlDbType]::NVarChar).Value = $mistake
    $cmd.Parameters.Add("@Status", [System.Data.SqlDbType]::TinyInt).Value = 2
    $cmd.Parameters.Add("@CreatedBy", [System.Data.SqlDbType]::Int).Value = 1
    $cmd.Parameters.Add("@CreatedDate", [System.Data.SqlDbType]::DateTime).Value = [DateTime]::UtcNow
    $cmd.Parameters.Add("@Source", [System.Data.SqlDbType]::NVarChar).Value = "MT5_HISTORY"
    $cmd.Parameters.Add("@IsAggregated", [System.Data.SqlDbType]::Bit).Value = $false
    $cmd.Parameters.Add("@IsIncomplete", [System.Data.SqlDbType]::Bit).Value = $false

    $cmd.ExecuteNonQuery() | Out-Null
}

Write-Output "Successfully inserted $($tradeList.Count) realistic test trades into Trade table."
$conn.Close()
