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
$tokenUser2 = Generate-JwtToken -sub 99 -staffId 99 -name "ForeignTrader" -roles @(2)
$baseUrl = "https://localhost:44302"

$rawFilter = '{"TradingAccountId":1}'
$encrypted = Encrypt-Payload $rawFilter
$reqBody = @{ request = $encrypted } | ConvertTo-Json

$headers = @{
    "Authorization" = "Bearer $tokenUser2"
}

$res = Invoke-RestMethod -Uri "$baseUrl/api/Analytics/DashboardMetrics" -Method Post -Body $reqBody -Headers $headers -ContentType "application/json"
Write-Host "Foreign user query on Account 1 -> Total Trades: $($res.Metrics.TotalTrades)"
if ($res.Metrics.TotalTrades -eq 0) {
    Write-Host "PASSED: Multi-tenant isolation verified! Account 1 trades are invisible to User 99." -ForegroundColor Green
} else {
    Write-Host "FAILED: Data leak across users!" -ForegroundColor Red
}
