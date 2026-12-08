$conn = New-Object System.Data.SqlClient.SqlConnection("Server=.\SQLEXPRESS01;Database=MyTradeLab;Integrated Security=True;")
$conn.Open()
$cmd = $conn.CreateCommand()

Write-Output "=== 1. XAUUSD LONDON ==="
$cmd.CommandText = "SELECT COUNT(*) Total, SUM(CASE WHEN NetProfit > 0 THEN 1 ELSE 0 END) Wins, SUM(CASE WHEN NetProfit < 0 THEN 1 ELSE 0 END) Losses, SUM(NetProfit) NetPnL FROM Trade WHERE Symbol = 'XAUUSD' AND SessionName = 'London'"
$r = $cmd.ExecuteReader()
if ($r.Read()) {
    $wr = [math]::Round(([double]$r['Wins'] / [double]$r['Total']) * 100, 2)
    Write-Output "Trades: $($r['Total']), Wins: $($r['Wins']), Losses: $($r['Losses']), WinRate: $wr%, NetPnL: `$$($r['NetPnL'])"
}
$r.Close()

Write-Output "`n=== 2. MISTAKES ==="
$cmd.CommandText = "SELECT MistakeTags, COUNT(*) Cnt FROM Trade WHERE MistakeTags != 'DISCIPLINED' GROUP BY MistakeTags ORDER BY Cnt DESC"
$r = $cmd.ExecuteReader()
while ($r.Read()) {
    Write-Output "$($r['MistakeTags']): $($r['Cnt'])"
}
$r.Close()

Write-Output "`n=== 3. SESSIONS (LONDON vs NYAM) ==="
$cmd.CommandText = "SELECT SessionName, COUNT(*) Total, SUM(CASE WHEN NetProfit > 0 THEN 1 ELSE 0 END) Wins, SUM(NetProfit) NetPnL, AVG(RMultiple) AvgR FROM Trade GROUP BY SessionName"
$r = $cmd.ExecuteReader()
while ($r.Read()) {
    $wr = [math]::Round(([double]$r['Wins'] / [double]$r['Total']) * 100, 2)
    Write-Output "$($r['SessionName']) | Total: $($r['Total']) | Wins: $($r['Wins']) | WinRate: $wr% | NetPnL: `$$($r['NetPnL']) | AvgR: $([math]::Round($r['AvgR'], 2))R"
}
$r.Close()

Write-Output "`n=== 4. SETUPS / STRATEGIES ==="
$cmd.CommandText = "SELECT SetupStrategy, COUNT(*) Total, AVG(RMultiple) AvgR, SUM(NetProfit) NetPnL FROM Trade GROUP BY SetupStrategy ORDER BY AvgR DESC"
$r = $cmd.ExecuteReader()
while ($r.Read()) {
    Write-Output "$($r['SetupStrategy']) | Trades: $($r['Total']) | AvgR: $([math]::Round($r['AvgR'], 2))R | NetPnL: `$$($r['NetPnL'])"
}
$r.Close()

Write-Output "`n=== 6. FRIDAYS vs OTHER DAYS ==="
$cmd.CommandText = "SELECT CASE WHEN DATEPART(dw, OpenTime) = 6 THEN 'Friday' ELSE 'Mon-Thu' END AS DayCategory, COUNT(*) Total, SUM(CASE WHEN NetProfit > 0 THEN 1 ELSE 0 END) Wins, SUM(NetProfit) NetPnL FROM Trade GROUP BY CASE WHEN DATEPART(dw, OpenTime) = 6 THEN 'Friday' ELSE 'Mon-Thu' END"
$r = $cmd.ExecuteReader()
while ($r.Read()) {
    $wr = [math]::Round(([double]$r['Wins'] / [double]$r['Total']) * 100, 2)
    Write-Output "$($r['DayCategory']) | Total: $($r['Total']) | Wins: $($r['Wins']) | WinRate: $wr% | NetPnL: `$$($r['NetPnL'])"
}
$r.Close()
$conn.Close()
