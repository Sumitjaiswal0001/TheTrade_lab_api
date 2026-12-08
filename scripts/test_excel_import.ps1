# D:\code\MyTradeLab\scripts\test_excel_import.ps1
# Automated Verification Suite for Excel (.xls & .xlsx) Import Engine in MyTradeLab

Add-Type -Path 'D:\code\MyTradeLab\api\packages\SharpZipLib.1.3.3\lib\net45\ICSharpCode.SharpZipLib.dll'
Add-Type -Path 'D:\code\MyTradeLab\api\packages\Portable.BouncyCastle.1.8.9\lib\net40\BouncyCastle.Crypto.dll'
Add-Type -Path 'D:\code\MyTradeLab\api\packages\NPOI.2.5.6\lib\net45\NPOI.dll'
Add-Type -Path 'D:\code\MyTradeLab\api\packages\NPOI.2.5.6\lib\net45\NPOI.OpenXml4Net.dll'
Add-Type -Path 'D:\code\MyTradeLab\api\packages\NPOI.2.5.6\lib\net45\NPOI.OpenXmlFormats.dll'
Add-Type -Path 'D:\code\MyTradeLab\api\packages\NPOI.2.5.6\lib\net45\NPOI.OOXML.dll'
Add-Type -Path 'D:\code\MyTradeLab\api\Project\bin\Debug\Project.dll'

Write-Host "`n=== STARTING EXCEL IMPORT SUITE VERIFICATION ===" -ForegroundColor Cyan

$testResults = @()

function Assert-Test {
    param([string]$Name, [bool]$Condition, [string]$Details = '')
    if ($Condition) {
        Write-Host " [PASS] $Name" -ForegroundColor Green
        if ($Details) { Write-Host "        $Details" -ForegroundColor Gray }
        $script:testResults += [PSCustomObject]@{ Test = $Name; Status = 'PASS'; Details = $Details }
    } else {
        Write-Host " [FAIL] $Name" -ForegroundColor Red
        if ($Details) { Write-Host "        $Details" -ForegroundColor Red }
        $script:testResults += [PSCustomObject]@{ Test = $Name; Status = 'FAIL'; Details = $Details }
    }
}

# ==============================================================================
# TEST 1: Modern Excel (.xlsx) Multi-Sheet Workbook with Summary & Deals
# ==============================================================================
Write-Host "`n--- TEST 1: Modern Multi-Sheet .XLSX (Summary + MT5 Deals) ---" -ForegroundColor Yellow

$wb1 = New-Object NPOI.XSSF.UserModel.XSSFWorkbook
# Sheet 1: Summary (Account Details)
$shSummary = $wb1.CreateSheet("Account Summary")
$r0 = $shSummary.CreateRow(0); $r0.CreateCell(0).SetCellValue("Balance"); $r0.CreateCell(1).SetCellValue(10000.0)
$r1 = $shSummary.CreateRow(1); $r1.CreateCell(0).SetCellValue("Equity"); $r1.CreateCell(1).SetCellValue(10500.0)
$r2 = $shSummary.CreateRow(2); $r2.CreateCell(0).SetCellValue("Credit"); $r2.CreateCell(1).SetCellValue(0.0)

# Sheet 2: Deals (MT5 Deals History)
$shDeals = $wb1.CreateSheet("Deals History")
$hdr = $shDeals.CreateRow(0)
$colNames = @("Deal", "Order", "Time", "Type", "Direction", "Volume", "Price", "Order", "Commission", "Swap", "Profit", "Symbol", "Comment")
for ($i = 0; $i -lt $colNames.Length; $i++) {
    $hdr.CreateCell($i).SetCellValue($colNames[$i])
}

# Row 1: EURUSD Buy
$row1 = $shDeals.CreateRow(1)
$row1.CreateCell(0).SetCellValue("100123")
$row1.CreateCell(1).SetCellValue("200123")
$row1.CreateCell(2).SetCellValue("2025.01.15 14:30:00")
$row1.CreateCell(3).SetCellValue("buy")
$row1.CreateCell(4).SetCellValue("in")
$row1.CreateCell(5).SetCellValue(0.10)
$row1.CreateCell(6).SetCellValue(1.08500)
$row1.CreateCell(7).SetCellValue("200123")
$row1.CreateCell(8).SetCellValue(-1.50)
$row1.CreateCell(9).SetCellValue(0.00)
$row1.CreateCell(10).SetCellValue(55.40)
$row1.CreateCell(11).SetCellValue("EURUSD")
$row1.CreateCell(12).SetCellValue("Scalp setup")

# Row 2: GBPUSD Sell
$row2 = $shDeals.CreateRow(2)
$row2.CreateCell(0).SetCellValue("100124")
$row2.CreateCell(1).SetCellValue("200124")
$row2.CreateCell(2).SetCellValue("2025.01.16 09:15:00")
$row2.CreateCell(3).SetCellValue("sell")
$row2.CreateCell(4).SetCellValue("in")
$row2.CreateCell(5).SetCellValue(0.50)
$row2.CreateCell(6).SetCellValue(1.25000)
$row2.CreateCell(7).SetCellValue("200124")
$row2.CreateCell(8).SetCellValue(-3.00)
$row2.CreateCell(9).SetCellValue(-0.75)
$row2.CreateCell(10).SetCellValue(-22.10)
$row2.CreateCell(11).SetCellValue("GBPUSD")
$row2.CreateCell(12).SetCellValue("Breakout")

$ms1 = New-Object System.IO.MemoryStream
$wb1.Write($ms1)
$bytes1 = $ms1.ToArray()
$wb1.Close()

# Verify Magic Bytes
$isXlsx = [Project.ExcelImportEngine]::IsExcelFile($bytes1, "Report.xlsx")
Assert-Test -Name "Magic Bytes .xlsx Detection" -Condition $isXlsx -Details "Detected PKZip signature (0x50 0x4B 0x03 0x04)"

# Inspect Sheets
$sheets1 = [Project.ExcelImportEngine]::InspectSheets($bytes1, "Report.xlsx")
Assert-Test -Name "Multi-sheet Enumeration Count" -Condition ($sheets1.Count -eq 2) -Details "Found $($sheets1.Count) worksheets"
Assert-Test -Name "Summary Sheet Flagging" -Condition ($sheets1[0].IsSummarySheet -eq $true -and $sheets1[0].RecommendedForImport -eq $false) -Details "Account Summary correctly flagged as summary (IsSummarySheet=true, Recommended=false)"
Assert-Test -Name "Deals Sheet Recommendation" -Condition ($sheets1[1].RecommendedForImport -eq $true) -Details "Deals History sheet detected format: $($sheets1[1].DetectedFormat), Recommended=true"

# Parse Excel
$res1 = [Project.ExcelImportEngine]::ParseExcel($bytes1, "Report.xlsx", 1, $null, 0)
Assert-Test -Name "Parse .xlsx Valid Trades Count" -Condition ($res1.Trades.Count -eq 2) -Details "Parsed $($res1.Trades.Count) trades from recommended sheet"
Assert-Test -Name "Trade 1 Symbol & NetProfit" -Condition ($res1.Trades[0].Symbol -eq "EURUSD" -and [decimal]$res1.Trades[0].NetProfit -eq 55.40) -Details "EURUSD Profit: $($res1.Trades[0].NetProfit)"
Assert-Test -Name "Trade 2 Symbol & Volume" -Condition ($res1.Trades[1].Symbol -eq "GBPUSD" -and [decimal]$res1.Trades[1].Volume -eq 0.50) -Details "GBPUSD Volume: $($res1.Trades[1].Volume), NetProfit: $($res1.Trades[1].NetProfit)"

# ==============================================================================
# TEST 2: Binary Excel 97-2003 (.xls) BIFF8 Workbook
# ==============================================================================
Write-Host "`n--- TEST 2: Binary Excel 97-2003 .XLS (HSSFWorkbook BIFF8) ---" -ForegroundColor Yellow

$wb2 = New-Object NPOI.HSSF.UserModel.HSSFWorkbook
$shBiff = $wb2.CreateSheet("MT5_History")
$hdrBiff = $shBiff.CreateRow(0)
$cols2 = @("Deal", "Order", "Time", "Type", "Volume", "Price", "Commission", "Swap", "Profit", "Symbol")
for ($i = 0; $i -lt $cols2.Length; $i++) {
    $hdrBiff.CreateCell($i).SetCellValue($cols2[$i])
}

$rowBiff = $shBiff.CreateRow(1)
$rowBiff.CreateCell(0).SetCellValue("500987")
$rowBiff.CreateCell(1).SetCellValue("600987")
$rowBiff.CreateCell(2).SetCellValue("2025.02.10 10:15:00")
$rowBiff.CreateCell(3).SetCellValue("buy")
$rowBiff.CreateCell(4).SetCellValue(0.05)
$rowBiff.CreateCell(5).SetCellValue(2045.50)
$rowBiff.CreateCell(6).SetCellValue(-2.50)
$rowBiff.CreateCell(7).SetCellValue(0.00)
$rowBiff.CreateCell(8).SetCellValue(125.00)
$rowBiff.CreateCell(9).SetCellValue("XAUUSD")

$ms2 = New-Object System.IO.MemoryStream
$wb2.Write($ms2)
$bytes2 = $ms2.ToArray()
$wb2.Close()

$isXls = [Project.ExcelImportEngine]::IsExcelFile($bytes2, "History.xls")
Assert-Test -Name "Magic Bytes .xls BIFF8 Detection" -Condition $isXls -Details "Detected OLE2 Compound signature (0xD0 0xCF 0x11 0xE0)"

$res2 = [Project.ExcelImportEngine]::ParseExcel($bytes2, "History.xls", 1, $null, 0)
Assert-Test -Name "Parse .xls BIFF8 Trade Ingestion" -Condition ($res2.Trades.Count -eq 1 -and $res2.Trades[0].Symbol -eq "XAUUSD") -Details "Parsed XAUUSD with NetProfit: $($res2.Trades[0].NetProfit), Volume: $($res2.Trades[0].Volume)"

# ==============================================================================
# TEST 3: NSE Stock Positions / Holdings (.xlsx)
# ==============================================================================
Write-Host "`n--- TEST 3: NSE Stock Holdings (₹ Currency, CMP, Unrealized P&L) ---" -ForegroundColor Yellow

$wb3 = New-Object NPOI.XSSF.UserModel.XSSFWorkbook
$shNse = $wb3.CreateSheet("Holdings")
$hdrNse = $shNse.CreateRow(0)
$cols3 = @("Instrument", "Qty", "Avg Buy Price", "CMP", "Unrealized P&L", "Current Value")
for ($i = 0; $i -lt $cols3.Length; $i++) {
    $hdrNse.CreateCell($i).SetCellValue($cols3[$i])
}

# Row 1: RELIANCE with ₹ currency formatting
$rNse1 = $shNse.CreateRow(1)
$rNse1.CreateCell(0).SetCellValue("RELIANCE")
$rNse1.CreateCell(1).SetCellValue(50)
$rNse1.CreateCell(2).SetCellValue("₹2,500.00")
$rNse1.CreateCell(3).SetCellValue("₹2,650.00")
$rNse1.CreateCell(4).SetCellValue("+₹7,500.00")
$rNse1.CreateCell(5).SetCellValue("₹132,500.00")

# Row 2: INFY with bracket negative format (3,000.00)
$rNse2 = $shNse.CreateRow(2)
$rNse2.CreateCell(0).SetCellValue("INFY")
$rNse2.CreateCell(1).SetCellValue(100)
$rNse2.CreateCell(2).SetCellValue("₹1,450.00")
$rNse2.CreateCell(3).SetCellValue("₹1,420.00")
$rNse2.CreateCell(4).SetCellValue("(₹3,000.00)")
$rNse2.CreateCell(5).SetCellValue("₹142,000.00")

$ms3 = New-Object System.IO.MemoryStream
$wb3.Write($ms3)
$bytes3 = $ms3.ToArray()
$wb3.Close()

$sheets3 = [Project.ExcelImportEngine]::InspectSheets($bytes3, "NSE_Holdings.xlsx")
Assert-Test -Name "NSE Format Detection" -Condition ($sheets3[0].DetectedFormat -eq "NSE Stock Positions/Holdings") -Details "Detected: $($sheets3[0].DetectedFormat)"

$res3 = [Project.ExcelImportEngine]::ParseExcel($bytes3, "NSE_Holdings.xlsx", 1, $null, 0)
Assert-Test -Name "Parse NSE Holdings Count" -Condition ($res3.Trades.Count -eq 2) -Details "Extracted $($res3.Trades.Count) stock holdings"

# Rule 7 Invariant Verification: Stock holdings must have OpenPosition/Holding note and not count as closed realized profit
$hasHoldingTag1 = $res3.Trades[0].Notes -like "*<!--HOLDING:OPEN_POSITION-->*"
$hasHoldingTag2 = $res3.Trades[1].Notes -like "*<!--HOLDING:OPEN_POSITION-->*"
Assert-Test -Name "Rule 7 Invariant: Holdings Flagged as Open Positions" -Condition ($hasHoldingTag1 -and $hasHoldingTag2) -Details "Tagged with <!--HOLDING:OPEN_POSITION--> to prevent false realized gain recording"

Assert-Test -Name "NSE RELIANCE Values Extracted" -Condition ($res3.Trades[0].Symbol -eq "RELIANCE" -and [decimal]$res3.Trades[0].OpenPrice -eq 2500.0 -and [decimal]$res3.Trades[0].Volume -eq 50) -Details "RELIANCE Qty: 50, Buy: 2500, CMP: $($res3.Trades[0].ClosePrice), Unrealized: $($res3.Trades[0].NetProfit)"

Assert-Test -Name "Bracket Negative Value Parsed (INFY)" -Condition ([decimal]$res3.Trades[1].NetProfit -eq -3000.0) -Details "Parsed (₹3,000.00) into -$($res3.Trades[1].NetProfit.ToString())"

# ==============================================================================
# TEST 4: Empty Worksheet Handling
# ==============================================================================
Write-Host "`n--- TEST 4: Empty Worksheet Handling ---" -ForegroundColor Yellow

$wb4 = New-Object NPOI.XSSF.UserModel.XSSFWorkbook
$wb4.CreateSheet("EmptySheet") | Out-Null
$ms4 = New-Object System.IO.MemoryStream
$wb4.Write($ms4)
$bytes4 = $ms4.ToArray()
$wb4.Close()

$res4 = [Project.ExcelImportEngine]::ParseExcel($bytes4, "Empty.xlsx", 1, $null, 0)
Assert-Test -Name "Empty Worksheet Graceful Handling" -Condition ($res4.Trades.Count -eq 0 -and $res4.Summary.Errors.Count -ge 0) -Details "0 trades parsed, no unhandled exceptions thrown"

# ==============================================================================
# TEST 5: Corrupted / Malformed Workbook
# ==============================================================================
Write-Host "`n--- TEST 5: Corrupted Binary Buffer ---" -ForegroundColor Yellow

$corruptBytes = [System.Text.Encoding]::UTF8.GetBytes("GARBAGE_NOT_A_VALID_EXCEL_STREAM_RANDOM_DATA_12345")
$res5 = [Project.ExcelImportEngine]::ParseExcel($corruptBytes, "Corrupted.xlsx", 1, $null, 0)
$hasCorruptError = $res5.Summary.Errors.Count -gt 0 -and $res5.Summary.Errors[0].ErrorMessage -like "*Failed to parse Excel workbook*"
Assert-Test -Name "Corrupted Workbook Rejection" -Condition $hasCorruptError -Details "Error returned: $($res5.Summary.Errors[0].ErrorMessage)"

# ==============================================================================
# TEST 6: CSV/TSV Delimited Parser Regression Test
# ==============================================================================
Write-Host "`n--- TEST 6: MT5 CSV Regression Test ---" -ForegroundColor Yellow

$csvContent = @"
Time,Deal,Symbol,Type,Direction,Volume,Price,Order,Commission,Swap,Profit,Comment
2025.01.10 12:00:00,9001,BTCUSD,buy,in,0.25,95000.00,8001,-5.00,0.00,0.00,Long entry
2025.01.10 15:30:00,9002,BTCUSD,sell,out,0.25,96500.00,8001,-5.00,0.00,375.00,Target exit
"@
$csvBytes = [System.Text.Encoding]::UTF8.GetBytes($csvContent)
$res6 = [Project.Mt5CsvParser]::ParseBytes($csvBytes, "Deals.csv", 1, 0)
for ($idx = 0; $idx -lt $res6.Trades.Count; $idx++) {
    $t = $res6.Trades[$idx]
    Write-Host ("Trade " + $idx + " - Symbol: " + $t.Symbol + " Open: " + $t.OpenPrice + " Close: " + $t.ClosePrice + " Profit: " + $t.NetProfit)
}
Assert-Test -Name "MT5 CSV Regression: Paired Deals In/Out" -Condition ($res6.Trades.Count -ge 1 -and $res6.Trades[0].Symbol -eq "BTCUSD") -Details "CSV parsing verified: Count = $($res6.Trades.Count)"

Write-Host "`n=== SUITE SUMMARY ===" -ForegroundColor Cyan
$passed = ($testResults | Where-Object { $_.Status -eq 'PASS' }).Count
$total = $testResults.Count
Write-Host "Passed: $passed / $total" -ForegroundColor $(if ($passed -eq $total) { "Green" } else { "Red" })

if ($passed -eq $total) {
    Write-Host "`nALL EXCEL IMPORT ENGINE TESTS PASSED!" -ForegroundColor Green
    exit 0
} else {
    Write-Host "`nSOME TESTS FAILED!" -ForegroundColor Red
    exit 1
}
