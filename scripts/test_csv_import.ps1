$ErrorActionPreference = "Stop"

function Base64UrlEncode([byte[]]$bytes) {
    [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}

# 1. Generate JWT Token
$secret = "MyTradeLab_SecretSigningKey_2026_SecureAuthentication_HMACSHA256"
$headerJson = '{"alg":"HS256","typ":"JWT"}'
$now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
$exp = $now + 86400
$claimsJson = "{`"sub`":1,`"staffId`":1,`"name`":`"SuperAdmin`",`"roles`":[1],`"iss`":`"MyTradeLab`",`"iat`":$now,`"exp`":$exp}"

$headerBytes = [System.Text.Encoding]::UTF8.GetBytes($headerJson)
$claimsBytes = [System.Text.Encoding]::UTF8.GetBytes($claimsJson)

$encodedHeader = Base64UrlEncode $headerBytes
$encodedClaims = Base64UrlEncode $claimsBytes
$signingInput = "$encodedHeader.$encodedClaims"

$hmac = New-Object System.Security.Cryptography.HMACSHA256
$hmac.Key = [System.Text.Encoding]::UTF8.GetBytes($secret)
$sigBytes = $hmac.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($signingInput))
$encodedSig = Base64UrlEncode $sigBytes
$jwt = "$signingInput.$encodedSig"

Write-Host "Generated JWT Token successfully."

# 2. Find an active Trading Account ID
$sqlCmd = "sqlcmd -S .\SQLEXPRESS01 -d MyTradeLab -Q `"SET NOCOUNT ON; SELECT TOP 1 TradingAccountId, AccountNumber FROM TradingAccount WHERE Status = 1;`" -h -1"
$accOut = Invoke-Expression $sqlCmd | Where-Object { $_ -match '\d+' } | Select-Object -First 1
$parts = ($accOut.Trim() -split '\s+')
$targetAccId = [int]$parts[0]
$accNum = $parts[1]
Write-Host "Using Target TradingAccountId: $targetAccId (Account #$accNum)"

# 3. Create Test File 1: MT5 UTF-16LE tab-separated deals with BOM
$testDir = "D:\code\MyTradeLab\scratch_test"
if (!(Test-Path $testDir)) { New-Item -ItemType Directory -Path $testDir | Out-Null }

$tabCsvText = @"
Time	Deal	Symbol	Type	Direction	Volume	Price	Order	Commission	Fee	Swap	Profit	Comment
2026.10.28 10:00:00	999101	XAUUSD	buy	in	0.10	2730.50	888101	-1.50	0.00	0.00	0.00	Breakout Entry
2026.10.28 10:45:00	999102	XAUUSD	sell	out	0.10	2742.00	888101	-1.50	0.00	0.00	115.00	TP Hit
2026.10.28 11:00:00	999103	EURUSD	sell	in	0.50	1.08500	888102	-3.50	0.00	0.00	0.00	London Fade
2026.10.28 12:15:00	999104	EURUSD	buy	out	0.50	1.08200	888102	-3.50	0.00	0.00	150.00	Exit Target
2026.10.28 13:00:00	999105	Balance	deposit			0.00		0.00	0.00	0.00	5000.00	Wire Deposit
INVALID_ROW_CORRUPTED_LINE_WITHOUT_REQUIRED_FIELDS
"@

$file1Path = Join-Path $testDir "mt5_deals_utf16.tsv"
[System.IO.File]::WriteAllText($file1Path, $tabCsvText, [System.Text.Encoding]::Unicode)
Write-Host "Created UTF-16LE TSV test file with 1 malformed row at: $file1Path"

# 4. Upload Preview Test via curl
Write-Host "`nTesting UploadCsv PREVIEW via curl..."
[System.Net.ServicePointManager]::ServerCertificateValidationCallback = {$true}
$previewCurl = "curl.exe -k -s -X POST https://localhost:44302/api/Trade/UploadCsv " +
  "-H `"Authorization: Bearer $jwt`" " +
  "-F `"file=@$file1Path;type=text/tab-separated-values`" " +
  "-F `"tradingAccountId=$targetAccId`" " +
  "-F `"previewOnly=true`" " +
  "-F `"timezoneOffsetHours=2`""

$resJson = Invoke-Expression $previewCurl
Write-Host "Preview Response:"
Write-Host $resJson

# 5. Upload Commit Test via curl
Write-Host "`nTesting UploadCsv COMMIT via curl..."
$commitCurl = "curl.exe -k -s -X POST https://localhost:44302/api/Trade/UploadCsv " +
  "-H `"Authorization: Bearer $jwt`" " +
  "-F `"file=@$file1Path;type=text/tab-separated-values`" " +
  "-F `"tradingAccountId=$targetAccId`" " +
  "-F `"previewOnly=false`" " +
  "-F `"timezoneOffsetHours=2`""

$resCommit = Invoke-Expression $commitCurl
Write-Host "Commit Response:"
Write-Host $resCommit

# 6. Test Duplicate Detection (uploading the exact same file again)
Write-Host "`nTesting Duplicate Detection on second upload..."
$resDup = Invoke-Expression $commitCurl
Write-Host "Duplicate Ingestion Response:"
Write-Host $resDup
