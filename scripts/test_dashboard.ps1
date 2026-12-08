Add-Type -Path 'D:\code\MyTradeLab\api\Project\bin\Debug\Project.dll'
Add-Type -Path 'D:\code\MyTradeLab\api\ProjectAPI\bin\ProjectAPI.dll'

$key = 'MyTradeLab_SecretSigningKey_2026_SecureAuthentication_HMACSHA256'
$claims = New-Object Project.Security.AuthClaims
$claims.StaffLoginId = 1
$claims.UserName = 'admin'
$claims.RoleIds.Add(1)
$claims.IssuedAt = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
$claims.ExpiresAt = [DateTimeOffset]::UtcNow.AddHours(24).ToUnixTimeSeconds()

$token = [Project.Security.AuthTokenService]::GenerateToken($claims, $key)

$reqObj = @{
    TradingAccountId = 0
} | ConvertTo-Json

$encrypted = [Project.CryptoJs]::Encrypt($reqObj, [Project.CryptoJs]::key, [Project.CryptoJs]::iv)
$body = @{ request = $encrypted } | ConvertTo-Json

$headers = @{
    'Content-Type' = 'application/json'
    'Authorization' = "Bearer $token"
}

try {
    $res = Invoke-RestMethod -Uri 'http://localhost:60775/api/Analytics/DashboardMetrics' -Method Post -Body $body -Headers $headers -ContentType 'application/json'
    Write-Output "Metrics: NetProfit=$($res.Metrics.NetProfit), TotalTrades=$($res.Metrics.TotalTrades)"
    Write-Output "Success: $($res.StatusCode)"
} catch [System.Net.WebException] {
    $resp = $_.Exception.Response
    if ($resp) {
        $stream = $resp.GetResponseStream()
        $reader = New-Object System.IO.StreamReader($stream)
        $text = $reader.ReadToEnd()
        Write-Output "HTTP Status: $($resp.StatusCode)"
        Write-Output "Error Text: $text"
    } else {
        Write-Output "No response: $($_.Exception.Message)"
    }
} catch {
    Write-Output "General Error: $($_.Exception)"
}
