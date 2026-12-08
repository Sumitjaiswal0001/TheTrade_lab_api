# ==============================================================================
# Script: generate_phase1b2_step2_final_audit.ps1
# Description: Generates the Phase 1B.2 Step 2 Final Audit Package & Manifest
# ==============================================================================

$ErrorActionPreference = "Stop"

$repoRoot = "D:\code\MyTradeLab"
Set-Location $repoRoot

$auditDir = Join-Path $repoRoot "reports\Phase1B2_Step2_Final_Audit"
$zipPath = Join-Path $repoRoot "reports\Phase1B2_Step2_Final_Audit.zip"

Write-Host "=== 1. Running MSBuild Rebuild on ProjectAPI.sln ==="
$msbuild = "C:\Program Files (x86)\Microsoft Visual Studio\2019\Community\MSBuild\Current\Bin\MSBuild.exe"
$msbuildOutput = & $msbuild "$repoRoot\api\ProjectAPI.sln" /t:Rebuild /p:Configuration=Debug 2>&1
$msbuildLog = $msbuildOutput | Out-String

Write-Host "=== 2. Rebuilding Tests Project ==="
& dotnet build "$repoRoot\tests\MyTradeLab.Api.Tests\MyTradeLab.Api.Tests.csproj" -v minimal

Write-Host "=== 3. Executing SystemControllerAuthorizationTests ==="
$authTestsOutput = & dotnet test "$repoRoot\tests\MyTradeLab.Api.Tests\MyTradeLab.Api.Tests.csproj" --filter "FullyQualifiedName~SystemControllerAuthorizationTests" --no-build -v normal 2>&1
$authTestsLog = $authTestsOutput | Out-String

Write-Host "=== 4. Executing AuthSecurityTests ==="
$secTestsOutput = & dotnet test "$repoRoot\tests\MyTradeLab.Api.Tests\MyTradeLab.Api.Tests.csproj" --filter "FullyQualifiedName~AuthSecurityTests" --no-build -v normal 2>&1
$secTestsLog = $secTestsOutput | Out-String

Write-Host "=== 5. Executing StrategyGuardianLifecycleTests ==="
$lifeTestsOutput = & dotnet test "$repoRoot\tests\MyTradeLab.Api.Tests\MyTradeLab.Api.Tests.csproj" --filter "FullyQualifiedName~StrategyGuardianLifecycleTests" --no-build -v normal 2>&1
$lifeTestsLog = $lifeTestsOutput | Out-String

Write-Host "=== 6. Executing StrategyGuardianSchemaTests ==="
$schemaTestsOutput = & dotnet test "$repoRoot\tests\MyTradeLab.Api.Tests\MyTradeLab.Api.Tests.csproj" --filter "FullyQualifiedName~StrategyGuardianSchemaTests" --no-build -v normal 2>&1
$schemaTestsLog = $schemaTestsOutput | Out-String

Write-Host "=== 7. Executing Full Backend Regression Suite ==="
$fullRegOutput = & dotnet test "$repoRoot\tests\MyTradeLab.Api.Tests\MyTradeLab.Api.Tests.csproj" --no-build -v normal 2>&1
$fullRegLog = $fullRegOutput | Out-String

Write-Host "=== 8. Staging Audit Package Structure ==="
if (Test-Path $auditDir) {
    Remove-Item -Recurse -Force $auditDir
}
New-Item -ItemType Directory -Path "$auditDir\src" -Force | Out-Null
New-Item -ItemType Directory -Path "$auditDir\tests" -Force | Out-Null
New-Item -ItemType Directory -Path "$auditDir\reports" -Force | Out-Null

# Copy source files
$srcFiles = @(
    "api\ProjectAPI\Security\AuthorizeRolesAttribute.cs",
    "api\ProjectAPI\Security\JwtAuthenticationFilter.cs",
    "api\ProjectAPI\Controllers\api\SystemController.cs",
    "api\ProjectAPI\Services\Strategy\StrategyVersionLifecycleService.cs",
    "api\ProjectAPI\Services\Strategy\StrategyRuleValidator.cs",
    "api\Project\Role.cs",
    "api\Project\StaffLogin.cs",
    "api\Project\StaffLoginRole.cs",
    "api\Project\Strategy.cs",
    "api\Project\StrategyRule.cs",
    "api\Project\StrategyVersion.cs",
    "api\Project\StrategyVersionAudit.cs",
    "api\Project\TradingAccount.cs",
    "api\Project\MyTradeLabEntities.cs"
)

foreach ($sf in $srcFiles) {
    Copy-Item "$repoRoot\$sf" -Destination "$auditDir\src\" -Force
}

# Copy test source files and configs
Copy-Item "$repoRoot\tests\MyTradeLab.Api.Tests\SystemControllerAuthorizationTests.cs" -Destination "$auditDir\tests\" -Force
Copy-Item "$repoRoot\tests\MyTradeLab.Api.Tests\StrategyGuardianLifecycleTests.cs" -Destination "$auditDir\tests\" -Force
Copy-Item "$repoRoot\tests\MyTradeLab.Api.Tests\StrategyGuardianSchemaTests.cs" -Destination "$auditDir\tests\" -Force
Copy-Item "$repoRoot\tests\MyTradeLab.Api.Tests\AuthSecurityTests.cs" -Destination "$auditDir\tests\" -Force
Copy-Item "$repoRoot\tests\MyTradeLab.Api.Tests\App.config" -Destination "$auditDir\tests\" -Force

# Write execution logs
[System.IO.File]::WriteAllText("$auditDir\tests\MSBuild_Rebuild_Output.txt", $msbuildLog, [System.Text.Encoding]::UTF8)
[System.IO.File]::WriteAllText("$auditDir\tests\Dedicated_SystemControllerAuthorizationTests_Output.txt", $authTestsLog, [System.Text.Encoding]::UTF8)
[System.IO.File]::WriteAllText("$auditDir\tests\Dedicated_AuthSecurityTests_Output.txt", $secTestsLog, [System.Text.Encoding]::UTF8)
[System.IO.File]::WriteAllText("$auditDir\tests\Dedicated_StrategyGuardianLifecycleTests_Output.txt", $lifeTestsLog, [System.Text.Encoding]::UTF8)
[System.IO.File]::WriteAllText("$auditDir\tests\Dedicated_StrategyGuardianSchemaTests_Output.txt", $schemaTestsLog, [System.Text.Encoding]::UTF8)
[System.IO.File]::WriteAllText("$auditDir\tests\Full_Backend_Regression_Test_Output.txt", $fullRegLog, [System.Text.Encoding]::UTF8)

# Copy report files
$repSourceDir = "$repoRoot\reports\Phase1B2_Step2_Remediation"
$repFiles = Get-ChildItem -Path $repSourceDir -Filter "*.md"
foreach ($rf in $repFiles) {
    Copy-Item $rf.FullName -Destination "$auditDir\reports\" -Force
}

Write-Host "=== 9. Generating Manifest ==="
$manifestLines = [System.Collections.Generic.List[string]]::new()
$manifestLines.Add("# MyTradeLab — Phase 1B.2 Step 2 Final Independent Audit Package Manifest")
$manifestLines.Add("Package Generation Date: " + (Get-Date -Format "yyyy-MM-dd HH:mm:ss") + " IST")
$manifestLines.Add("")
$manifestLines.Add("| Relative Path | Size (Bytes) | SHA-256 Checksum |")
$manifestLines.Add("| :--- | :--- | :--- |")

$allFiles = Get-ChildItem -Path $auditDir -Recurse -File | Where-Object { $_.Name -ne "MANIFEST.md" } | Sort-Object FullName
foreach ($file in $allFiles) {
    $rel = $file.FullName.Substring($auditDir.Length).TrimStart("\")
    $size = "{0:N0}" -f $file.Length
    $hash = (Get-FileHash -Path $file.FullName -Algorithm SHA256).Hash.ToLower()
    $manifestLines.Add("| $rel | $size | $hash |")
}

$manifestPath = "$auditDir\MANIFEST.md"
[System.IO.File]::WriteAllLines($manifestPath, $manifestLines, [System.Text.Encoding]::UTF8)

$manifestItem = Get-Item $manifestPath
$manifestHash = (Get-FileHash -Path $manifestPath -Algorithm SHA256).Hash.ToLower()
Write-Host "MANIFEST.md generated: $($manifestItem.Length) bytes, SHA-256: $manifestHash"

Write-Host "=== 10. Creating Final ZIP Package ==="
if (Test-Path $zipPath) {
    Remove-Item -Force $zipPath
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($auditDir, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)

$zipFile = Get-Item $zipPath
$zipHash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLower()

Write-Host "=== 11. Verification of ZIP Contents ==="
$zipArchive = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
$zipMismatchCount = 0
foreach ($entry in $zipArchive.Entries) {
    if ($entry.Length -gt 0 -and -not $entry.FullName.EndsWith("/")) {
        $extractedPath = Join-Path $auditDir ($entry.FullName.Replace("/", "\"))
        if (Test-Path $extractedPath) {
            $diskSize = (Get-Item $extractedPath).Length
            if ($diskSize -ne $entry.Length) {
                Write-Warning "Size mismatch for $($entry.FullName): Disk=$diskSize, Zip=$($entry.Length)"
                $zipMismatchCount++
            }
        } else {
            Write-Warning "File in zip missing from audit directory: $($entry.FullName)"
            $zipMismatchCount++
        }
    }
}
$zipArchive.Dispose()

Write-Host "=========================================================="
Write-Host "PACKAGE GENERATION COMPLETE"
Write-Host "ZIP Path:    $zipPath"
Write-Host "ZIP Size:    $($zipFile.Length) bytes"
Write-Host "ZIP SHA-256: $zipHash"
Write-Host "Entry Mismatches: $zipMismatchCount"
Write-Host "=========================================================="
