function Encrypt-Payload([string]$plainText) {
    $key = [System.Text.Encoding]::UTF8.GetBytes("4124745874587458")
    $iv = [System.Text.Encoding]::UTF8.GetBytes("4124745874587458")
    $aes = [System.Security.Cryptography.RijndaelManaged]::new()
    $aes.Key = $key
    $aes.IV = $iv
    $aes.Mode = [System.Security.Cryptography.CipherMode]::CBC
    $aes.Padding = [System.Security.Cryptography.PaddingMode]::PKCS7
    $encryptor = $aes.CreateEncryptor()
    $plainBytes = [System.Text.Encoding]::UTF8.GetBytes($plainText)
    $cipherBytes = $encryptor.TransformFinalBlock($plainBytes, 0, $plainBytes.Length)
    return [Convert]::ToBase64String($cipherBytes)
}

function Base64UrlEncode([byte[]]$bytes) {
    [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}

function Generate-JwtToken([int]$sub, [int]$staffId, [string]$name, [int[]]$roles) {
    $secret = "MyTradeLab_SecretSigningKey_2026_SecureAuthentication_HMACSHA256"
    $headerJson = '{"alg":"HS256","typ":"JWT"}'
    $now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    $exp = $now + 86400
    $rolesStr = ($roles | ForEach-Object { "$_" }) -join ","
    $claimsJson = "{`"sub`":$sub,`"staffId`":$staffId,`"name`":`"$name`",`"roles`":[$rolesStr],`"iss`":`"MyTradeLab`",`"iat`":$now,`"exp`":$exp}"

    $headerBytes = [System.Text.Encoding]::UTF8.GetBytes($headerJson)
    $claimsBytes = [System.Text.Encoding]::UTF8.GetBytes($claimsJson)

    $encodedHeader = Base64UrlEncode $headerBytes
    $encodedClaims = Base64UrlEncode $claimsBytes
    $signingInput = "$encodedHeader.$encodedClaims"

    $hmac = New-Object System.Security.Cryptography.HMACSHA256
    $hmac.Key = [System.Text.Encoding]::UTF8.GetBytes($secret)
    $sigBytes = $hmac.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($signingInput))
    $encodedSig = Base64UrlEncode $sigBytes
    return "$signingInput.$encodedSig"
}

[System.Net.ServicePointManager]::ServerCertificateValidationCallback = {$true}
$token = Generate-JwtToken -sub 1 -staffId 1 -name "Admin" -roles @(1)
$baseUrl = "https://localhost:44302"

$rawFilter = '{"TradingAccountId":0}'
$encrypted = Encrypt-Payload $rawFilter
$reqBody = @{ request = $encrypted } | ConvertTo-Json

$headers = @{
    "Authorization" = "Bearer $token"
}

$res = Invoke-RestMethod -Uri "$baseUrl/api/Analytics/DashboardMetrics" -Method Post -Body $reqBody -Headers $headers -ContentType "application/json"
Write-Host "Total Trades: $($res.Metrics.TotalTrades)"
Write-Host "Win Rate: $($res.Metrics.WinRate)%"
Write-Host "Profit Factor: $($res.Metrics.ProfitFactor)"
Write-Host "Net Profit: $($res.Metrics.NetProfit)"
Write-Host "Expectancy: $($res.Metrics.Expectancy)"
Write-Host "Average R: $($res.Metrics.AverageRMultiple)"
Write-Host "Max Drawdown %: $($res.Metrics.MaxDrawdownPercent)%"
