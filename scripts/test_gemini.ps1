$payload = @{
    contents = @(
        @{
            role = "user"
            parts = @(
                @{
                    text = "Generate a JSON with DirectAnswer: 'Test Answer'"
                }
            )
        }
    )
    generationConfig = @{
        responseMimeType = "application/json"
    }
} | ConvertTo-Json -Depth 5

$apiKey = $env:GEMINI_API_KEY
if ([string]::IsNullOrWhiteSpace($apiKey)) {
    throw "Set GEMINI_API_KEY in your environment before running this script."
}

$t0 = Get-Date
$res = Invoke-RestMethod -Uri "https://generativelanguage.googleapis.com/v1beta/models/gemini-flash-lite-latest:generateContent?key=$apiKey" -Method Post -Body $payload -ContentType "application/json" -TimeoutSec 10
$ms = ((Get-Date) - $t0).TotalMilliseconds
Write-Output "Time: ${ms}ms"
Write-Output $res.candidates[0].content.parts[0].text
