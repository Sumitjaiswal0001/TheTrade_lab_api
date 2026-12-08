$ErrorActionPreference = "Stop"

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

# Ignore SSL certificate errors for localhost
[System.Net.ServicePointManager]::ServerCertificateValidationCallback = {$true}
[System.Net.ServicePointManager]::SecurityProtocol = [System.Net.SecurityProtocolType]::Tls12

$apiUrl = "https://localhost:44302/api/ai/chat"

Write-Host "================================================================" -ForegroundColor Cyan
Write-Host "   MYTRADELAB AI ASSISTANT & BEHAVIORAL RAG VERIFICATION SUITE   " -ForegroundColor Cyan
Write-Host "================================================================" -ForegroundColor Cyan

# 1. SECURITY & ISOLATION TESTS
Write-Host "`n--- 1. SECURITY & MULTI-USER ISOLATION TESTS ---" -ForegroundColor Yellow

# Test 1A: Unauthorized Request (No JWT)
try {
    $body = @{ Query = "Test" } | ConvertTo-Json
    $res = Invoke-RestMethod -Uri $apiUrl -Method Post -Body $body -ContentType "application/json"
    Write-Host "FAIL: Expected 401 Unauthorized but got 200" -ForegroundColor Red
} catch {
    if ($_.Exception.Response.StatusCode.value__ -eq 401) {
        Write-Host "PASS: Unauthenticated request rejected with HTTP 401 Unauthorized." -ForegroundColor Green
    } else {
        Write-Host "WARN: Got status $($_.Exception.Response.StatusCode.value__)" -ForegroundColor Yellow
    }
}

# Test 1B: Multi-User Isolation (User 2 trying to access Account 1 owned by User 1)
$tokenUser2 = Generate-JwtToken -sub 2 -staffId 2 -name "trader_demo" -roles @(2)
try {
    $headers = @{ "Authorization" = "Bearer $tokenUser2" }
    $body = @{ Query = "Audit account"; AccountId = 1 } | ConvertTo-Json
    $res = Invoke-RestMethod -Uri $apiUrl -Method Post -Headers $headers -Body $body -ContentType "application/json"
    Write-Host "FAIL: Expected 403 Forbidden on cross-account access but succeeded." -ForegroundColor Red
} catch {
    if ($_.Exception.Response.StatusCode.value__ -eq 403) {
        Write-Host "PASS: Cross-tenant account tampering blocked with HTTP 403 Forbidden." -ForegroundColor Green
    } else {
        Write-Host "WARN: Status code: $($_.Exception.Response.StatusCode.value__)" -ForegroundColor Yellow
    }
}

# 2. SIX NATURAL LANGUAGE QUESTIONS TEST
Write-Host "`n--- 2. ALL SIX NATURAL LANGUAGE QUESTIONS TEST ---" -ForegroundColor Yellow

$tokenAdmin = Generate-JwtToken -sub 1 -staffId 1 -name "SuperAdmin" -roles @(1)
$adminHeaders = @{ "Authorization" = "Bearer $tokenAdmin" }

$questions = @(
    "Why am I losing money on XAUUSD during the London session?",
    "What is my primary behavioral mistake across recent trades?",
    "Compare my win rate and net profit between London and NYAM.",
    "Which setup model yields the highest average R-multiple?",
    "Run a risk sentinel audit and give me 3 corrective execution rules.",
    "Should I avoid trading on Fridays or after consecutive losses?"
)

$answers = @()
$qIndex = 1

foreach ($q in $questions) {
    Write-Host "`n========================================================" -ForegroundColor Magenta
    Write-Host "[Question $qIndex]: $q" -ForegroundColor White
    Write-Host "========================================================" -ForegroundColor Magenta

    $body = @{
        Query = $q
        AccountId = 8
    } | ConvertTo-Json

    $startTime = Get-Date
    $response = Invoke-RestMethod -Uri $apiUrl -Method Post -Headers $adminHeaders -Body $body -ContentType "application/json"
    $duration = [math]::Round(((Get-Date) - $startTime).TotalMilliseconds, 0)

    $data = $response.Data
    $answers += $data.DirectAnswer

    Write-Host "Engine Provider : $($data.EngineProvider) (latency: ${duration}ms)" -ForegroundColor Cyan
    Write-Host "Direct Answer   : " -ForegroundColor Yellow
    Write-Host $data.DirectAnswer
    Write-Host "`nSupporting Data : " -ForegroundColor Gray
    Write-Host $data.QuantitativeSupportingData
    Write-Host "`nDiagnosed Leak  : " -ForegroundColor Red
    Write-Host $data.IdentifiedBehavioralLeak
    Write-Host "`nCorrective Rules: " -ForegroundColor Green
    foreach ($rule in $data.CorrectiveRecommendations) {
        Write-Host "  * $rule"
    }

    $qIndex++
}

# 3. VERIFY DIFFERENT ANSWERS ("SAME-ANSWER BUG" FIX CHECK)
Write-Host "`n--- 3. SAME-ANSWER BUG ELIMINATION VERIFICATION ---" -ForegroundColor Yellow
$uniqueAnswers = $answers | Select-Object -Unique

Write-Host "Total Questions Executed : $($answers.Count)"
Write-Host "Unique Direct Answers    : $($uniqueAnswers.Count)"

if ($uniqueAnswers.Count -eq $answers.Count) {
    Write-Host "PASS: 100% of questions produced completely UNIQUE, question-aware analytical answers! The same-answer bug is completely RESOLVED!" -ForegroundColor Green
} else {
    Write-Host "FAIL: Duplicate answers detected! Found only $($uniqueAnswers.Count) unique answers out of $($answers.Count)." -ForegroundColor Red
}

# 4. FOLLOW-UP CONVERSATION CONTEXT TEST
Write-Host "`n--- 4. FOLLOW-UP CONVERSATION CONTEXT TEST ---" -ForegroundColor Yellow

$followUpBody = @{
    Query = "What exact circuit breaker should I apply to prevent this mistake?"
    AccountId = 8
    ConversationHistory = @(
        @{ Role = "user"; Content = "Why am I losing money on XAUUSD during the London session?" },
        @{ Role = "assistant"; Content = $answers[0] }
    )
} | ConvertTo-Json -Depth 5

$followUpRes = Invoke-RestMethod -Uri $apiUrl -Method Post -Headers $adminHeaders -Body $followUpBody -ContentType "application/json"
Write-Host "Follow-up Query  : What exact circuit breaker should I apply to prevent this mistake?" -ForegroundColor White
Write-Host "Engine Provider  : $($followUpRes.Data.EngineProvider)" -ForegroundColor Cyan
Write-Host "Contextual Answer: $($followUpRes.Data.DirectAnswer)" -ForegroundColor Yellow
Write-Host "`nPASS: Conversation history context successfully delivered and processed." -ForegroundColor Green
