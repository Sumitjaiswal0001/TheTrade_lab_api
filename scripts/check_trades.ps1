$conn = New-Object System.Data.SqlClient.SqlConnection("Server=.\SQLEXPRESS01;Database=MyTradeLab;Integrated Security=True;")
$conn.Open()
$cmd = $conn.CreateCommand()
$cmd.CommandText = "SELECT StrategyId, Name, Timeframe, TargetRMultiple FROM Strategy"
$reader = $cmd.ExecuteReader()
while ($reader.Read()) {
    Write-Output "$($reader['StrategyId']) | $($reader['Name']) | $($reader['Timeframe']) | $($reader['TargetRMultiple'])"
}
$reader.Close()
$conn.Close()
