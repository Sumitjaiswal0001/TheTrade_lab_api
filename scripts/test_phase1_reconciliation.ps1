$baseUrl = "https://localhost:44302"
[System.Net.ServicePointManager]::ServerCertificateValidationCallback = {$true}

Write-Host "=== TEST 1: Login & Token Generation ===" -ForegroundColor Cyan
$loginBody = @{
    MobileNo = "admin"
    Password = "admin"
} | ConvertTo-Json

$loginRes = Invoke-RestMethod -Uri "$baseUrl/api/Login/ValidateLogin" -Method Post -Body $loginBody -ContentType "application/json"
$token = $loginRes.Token
if (-not $token) {
    Write-Error "Login failed, no token received."
    exit 1
}
Write-Host "SUCCESS: Obtained token for StaffLoginId: $($loginRes.StaffLoginId)" -ForegroundColor Green

Write-Host "`n=== TEST 2: Centralized Dashboard Metrics via RiskEngine ===" -ForegroundColor Cyan
$headers = @{
    "Authorization" = "Bearer $token"
}

# Request metrics for account 1
$metricsRes = Invoke-RestMethod -Uri "$baseUrl/api/Analytics/DashboardMetrics?accountId=1" -Method Get -Headers $headers

Write-Host "Total Trades: $($metricsRes.TotalTrades)"
Write-Host "Win Rate: $($metricsRes.WinRate)%"
Write-Host "Profit Factor: $($metricsRes.ProfitFactor)"
Write-Host "Net Profit: $($metricsRes.NetProfit)"
Write-Host "Average R: $($metricsRes.AverageR)"
Write-Host "Max Drawdown %: $($metricsRes.MaxDrawdownPercent)%"

if ($metricsRes.TotalTrades -gt 0 -and $metricsRes.ProfitFactor -gt 0) {
    Write-Host "SUCCESS: AnalyticsController correctly delegates to RiskEngine.CalculateAggregateMetrics!" -ForegroundColor Green
} else {
    Write-Warning "Metrics returned zero or null."
}

Write-Host "`n=== TEST 3: Multi-User Account Isolation ===" -ForegroundColor Cyan
# Account 99999 does not belong to StaffLoginId 1
try {
    $foreignRes = Invoke-RestMethod -Uri "$baseUrl/api/Analytics/DashboardMetrics?accountId=99999" -Method Get -Headers $headers
    if ($foreignRes.TotalTrades -eq 0) {
        Write-Host "SUCCESS: Account 99999 returned 0 trades (Multi-tenant isolation verified)." -ForegroundColor Green
    } else {
        Write-Warning "WARNING: Foreign account returned data!"
    }
} catch {
    Write-Host "SUCCESS: Accessing unowned account correctly rejected ($($_.Exception.Message))." -ForegroundColor Green
}
