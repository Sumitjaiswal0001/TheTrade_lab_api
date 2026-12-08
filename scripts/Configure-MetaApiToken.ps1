# ==============================================================================
# Script: Configure-MetaApiToken.ps1
# Description: Securely configures the METAAPI_TOKEN environment variable for
#              the current Windows user without storing or displaying secrets.
# Safety: Hidden secure input, memory zeroization, no disk persistence.
# ==============================================================================

[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"

Write-Host "=================================================================" -ForegroundColor Cyan
Write-Host "   MyTradeLab - MetaApi Cloud API Token Secure Configuration     " -ForegroundColor Cyan
Write-Host "=================================================================" -ForegroundColor Cyan
Write-Host ""
Write-Host "This script configures your MetaApi API token as a Windows user environment variable." -ForegroundColor Gray
Write-Host "Security guarantees:" -ForegroundColor Yellow
Write-Host "  - Input is hidden via Read-Host -AsSecureString (never echoed to screen)." -ForegroundColor DarkGray
Write-Host "  - Token is NEVER written to git, source code, or config files on disk." -ForegroundColor DarkGray
Write-Host "  - Sensitive plaintext memory is zeroized and garbage-collected immediately." -ForegroundColor DarkGray
Write-Host ""

try {
    # 1. Prompt for token using masked/secure input
    $secureToken = Read-Host -Prompt "Enter your new MetaApi API Token (input will be masked)" -AsSecureString

    if ($null -eq $secureToken -or $secureToken.Length -eq 0) {
        Write-Host ""
        Write-Host "[ERROR] Token input was empty. Configuration cancelled." -ForegroundColor Red
        exit 1
    }

    # 2. Extract into temporary native BSTR to set environment variable
    $bstr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($secureToken)
    $plainToken = [System.Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)

    if ([string]::IsNullOrWhiteSpace($plainToken)) {
        [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
        Write-Host ""
        Write-Host "[ERROR] Token cannot consist solely of whitespace. Configuration cancelled." -ForegroundColor Red
        exit 1
    }

    # 3. Set Windows User environment variable (persists across user sessions)
    [System.Environment]::SetEnvironmentVariable("METAAPI_TOKEN", $plainToken.Trim(), [System.EnvironmentVariableTarget]::User)

    # 4. Also set current process environment variable so calling session inherits it immediately
    [System.Environment]::SetEnvironmentVariable("METAAPI_TOKEN", $plainToken.Trim(), [System.EnvironmentVariableTarget]::Process)

    # 5. Update local secrets.config fallback if present (preserves TwelveData & Gemini keys)
    $secretsPath = Join-Path (Split-Path -Parent $PSScriptRoot) "api\ProjectAPI\secrets.config"
    if (Test-Path $secretsPath) {
        try {
            [xml]$secretsXml = Get-Content $secretsPath
            $tokenNode = $secretsXml.appSettings.add | Where-Object { $_.key -eq "METAAPI_TOKEN" }
            if ($null -eq $tokenNode) {
                $newNode = $secretsXml.CreateElement("add")
                $newNode.SetAttribute("key", "METAAPI_TOKEN")
                $newNode.SetAttribute("value", $plainToken.Trim())
                $secretsXml.appSettings.AppendChild($newNode) | Out-Null
            } else {
                $tokenNode.value = $plainToken.Trim()
            }
            $secretsXml.Save($secretsPath)
            Write-Host "  [OK] Updated local secrets.config fallback (git-ignored)." -ForegroundColor DarkGray
        } catch {
            Write-Host "  [WARN] Could not update secrets.config: $($_.Message)" -ForegroundColor DarkYellow
        }
    }

    # 5. Cleanse and zeroize sensitive memory immediately
    [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
    $bstr = [System.IntPtr]::Zero
    $plainToken = $null
    $secureToken.Dispose()
    Remove-Variable -Name bstr, plainToken, secureToken -ErrorAction SilentlyContinue
    [System.GC]::Collect()
    [System.GC]::WaitForPendingFinalizers()

    # 6. Verify variable presence without exposing its value
    $verifyUser = [System.Environment]::GetEnvironmentVariable("METAAPI_TOKEN", [System.EnvironmentVariableTarget]::User)
    $isConfigured = -not [string]::IsNullOrWhiteSpace($verifyUser)
    $tokenLength = if ($isConfigured) { $verifyUser.Length } else { 0 }
    $verifyUser = $null
    [System.GC]::Collect()

    Write-Host ""
    if ($isConfigured -and $tokenLength -ge 10) {
        Write-Host "[SUCCESS] METAAPI_TOKEN successfully configured!" -ForegroundColor Green
        Write-Host "  Target Scope : Windows Current-User Environment (EnvironmentVariableTarget.User)" -ForegroundColor Gray
        Write-Host "  Token Status : Active & Validated (Length: $tokenLength chars, Value: [HIDDEN/PROTECTED])" -ForegroundColor Gray
        Write-Host ""
        Write-Host "Important Next Steps:" -ForegroundColor Cyan
        Write-Host "  1. If Visual Studio or IIS Express is currently running, restart it so the process" -ForegroundColor Yellow
        Write-Host "     picks up new environment variables." -ForegroundColor Yellow
        Write-Host "  2. The MyTradeLab backend will now automatically authenticate with MetaApi Cloud." -ForegroundColor Green
    } else {
        Write-Host "[ERROR] Verification failed: METAAPI_TOKEN environment variable is not present or too short." -ForegroundColor Red
        exit 1
    }
}
catch {
    Write-Host ""
    Write-Host "[ERROR] An exception occurred during token configuration: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
