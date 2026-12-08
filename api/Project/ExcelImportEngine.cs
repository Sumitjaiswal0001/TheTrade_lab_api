using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;

namespace Project
{
    public class WorksheetInfoDto
    {
        public string SheetName { get; set; }
        public int SheetIndex { get; set; }
        public int RowCount { get; set; }
        public string DetectedFormat { get; set; }
        public bool IsSummarySheet { get; set; }
        public bool RecommendedForImport { get; set; }
    }

    /// <summary>
    /// Institutional multi-format Excel (.xls and .xlsx) parser for MyTradeLab.
    /// Powered by NPOI: supports binary BIFF8 (Excel 97-2003) and OpenXML (Modern Excel).
    /// Handles multiple worksheets, worksheet selection, robust cell formatting (dates, currencies,
    /// percentages, negative brackets, cached formulas), format auto-detection (MT5 Deals, MT5 Orders,
    /// MT5 Positions, NSE Stock Holdings, Generic statements), and granular row-level error reporting.
    /// </summary>
    public static class ExcelImportEngine
    {
        private static readonly string[] RecognizedDateFormats = new[]
        {
            "yyyy.MM.dd HH:mm:ss", "yyyy.MM.dd HH:mm",
            "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm",
            "yyyy/MM/dd HH:mm:ss", "yyyy/MM/dd HH:mm",
            "dd.MM.yyyy HH:mm:ss", "dd.MM.yyyy HH:mm",
            "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm",
            "MM/dd/yyyy HH:mm:ss", "MM/dd/yyyy HH:mm",
            "dd-MMM-yyyy HH:mm:ss", "dd-MMM-yyyy",
            "yyyy-MM-ddTHH:mm:ssZ", "yyyy-MM-ddTHH:mm:ss",
            "yyyy-MM-dd", "dd/MM/yyyy", "MM/dd/yyyy"
        };

        public static bool IsExcelFile(byte[] fileBytes, string fileName)
        {
            if (fileBytes == null || fileBytes.Length < 4) return false;

            // 1. OLE2 Compound File (BIFF8 .xls 97-2003): 0xD0, 0xCF, 0x11, 0xE0
            if (fileBytes[0] == 0xD0 && fileBytes[1] == 0xCF && fileBytes[2] == 0x11 && fileBytes[3] == 0xE0)
            {
                return true;
            }

            // 2. PKZip Archive (.xlsx): 0x50, 0x4B, 0x03, 0x04
            if (fileBytes[0] == 0x50 && fileBytes[1] == 0x4B && fileBytes[2] == 0x03 && fileBytes[3] == 0x04)
            {
                return true;
            }

            // 3. Fallback on extension if length > 0
            if (!string.IsNullOrEmpty(fileName))
            {
                string ext = Path.GetExtension(fileName).ToLowerInvariant();
                if (ext == ".xlsx" || ext == ".xls") return true;
            }

            return false;
        }

        /// <summary>
        /// Inspects the workbook, enumerating all worksheets, row counts, and auto-detecting formats.
        /// Identifies summary sheets so traders are not offered summary pages for trade import.
        /// </summary>
        public static List<WorksheetInfoDto> InspectSheets(byte[] fileBytes, string fileName)
        {
            var sheetList = new List<WorksheetInfoDto>();
            if (fileBytes == null || fileBytes.Length == 0) return sheetList;

            using (var ms = new MemoryStream(fileBytes))
            {
                IWorkbook workbook = null;
                try
                {
                    workbook = WorkbookFactory.Create(ms);
                }
                catch (Exception ex)
                {
                    // If workbook could not be opened, return single error sheet
                    sheetList.Add(new WorksheetInfoDto
                    {
                        SheetName = "Error",
                        SheetIndex = 0,
                        RowCount = 0,
                        DetectedFormat = "Unreadable / Corrupted: " + ex.Message,
                        IsSummarySheet = true,
                        RecommendedForImport = false
                    });
                    return sheetList;
                }

                int numSheets = workbook.NumberOfSheets;
                for (int i = 0; i < numSheets; i++)
                {
                    ISheet sheet = workbook.GetSheetAt(i);
                    string sheetName = sheet.SheetName;
                    int rowCount = sheet.LastRowNum >= 0 ? sheet.LastRowNum + 1 : sheet.PhysicalNumberOfRows;

                    string lowerSheet = sheetName.ToLowerInvariant();
                    bool isSummary = lowerSheet.Contains("summary") || lowerSheet.Contains("account") ||
                                     lowerSheet.Contains("overview") || lowerSheet.Contains("statistics") ||
                                     lowerSheet.Contains("info");

                    // Scan first few rows to detect format
                    string format = DetectSheetFormat(sheet, out int headerRowIndex);

                    if (format.Contains("Summary") || format.Contains("Account Information"))
                    {
                        isSummary = true;
                    }

                    bool recommended = !isSummary && (format.Contains("MT5") || format.Contains("NSE") || format.Contains("Trades"));

                    sheetList.Add(new WorksheetInfoDto
                    {
                        SheetName = sheetName,
                        SheetIndex = i,
                        RowCount = rowCount,
                        DetectedFormat = format,
                        IsSummarySheet = isSummary,
                        RecommendedForImport = recommended
                    });
                }

                // If no sheet was explicitly recommended, pick the first non-summary sheet with > 1 row
                if (!sheetList.Any(s => s.RecommendedForImport) && sheetList.Count > 0)
                {
                    var fallback = sheetList.FirstOrDefault(s => !s.IsSummarySheet && s.RowCount > 1) ?? sheetList[0];
                    fallback.RecommendedForImport = true;
                }
            }

            return sheetList;
        }

        private static string DetectSheetFormat(ISheet sheet, out int headerRowIndex)
        {
            headerRowIndex = -1;
            if (sheet == null || sheet.LastRowNum < 0) return "Empty Worksheet";

            int maxScan = Math.Min(sheet.LastRowNum, 15);
            for (int r = 0; r <= maxScan; r++)
            {
                IRow row = sheet.GetRow(r);
                if (row == null) continue;

                var cellTexts = new List<string>();
                for (int c = 0; c < row.LastCellNum; c++)
                {
                    var cell = row.GetCell(c);
                    string val = cell?.ToString()?.Trim() ?? string.Empty;
                    if (!string.IsNullOrEmpty(val)) cellTexts.Add(val.ToLowerInvariant());
                }

                string joined = string.Join(" | ", cellTexts);

                // MT5 Deals History
                if ((joined.Contains("deal") || joined.Contains("ticket")) && joined.Contains("order") &&
                    (joined.Contains("direction") || joined.Contains("type")) && joined.Contains("volume") &&
                    (joined.Contains("profit") || joined.Contains("commission")))
                {
                    headerRowIndex = r;
                    return "MT5 Deals History";
                }

                // MT5 Orders History
                if (joined.Contains("order") && (joined.Contains("place time") || joined.Contains("open time") || joined.Contains("time")) &&
                    joined.Contains("type") && joined.Contains("volume") && (joined.Contains("state") || joined.Contains("status")))
                {
                    headerRowIndex = r;
                    return "MT5 Orders History";
                }

                // MT5 Positions / Open Trades
                if (joined.Contains("position") && (joined.Contains("symbol") || joined.Contains("item")) &&
                    joined.Contains("type") && joined.Contains("volume") && joined.Contains("price"))
                {
                    headerRowIndex = r;
                    return "MT5 Positions";
                }

                // NSE Stock Positions / Holdings (Zerodha, Groww, AngelOne, Upstox)
                if ((joined.Contains("scrip") || joined.Contains("symbol") || joined.Contains("stock") || joined.Contains("instrument")) &&
                    (joined.Contains("qty") || joined.Contains("quantity")) &&
                    (joined.Contains("avg") || joined.Contains("buy price") || joined.Contains("cost")) &&
                    (joined.Contains("cmp") || joined.Contains("current price") || joined.Contains("ltp") || joined.Contains("p&l") || joined.Contains("unrealized")))
                {
                    headerRowIndex = r;
                    return "NSE Stock Positions/Holdings";
                }

                // Generic Trading Journal
                if ((joined.Contains("symbol") || joined.Contains("ticker") || joined.Contains("pair")) &&
                    (joined.Contains("entry") || joined.Contains("open")) &&
                    (joined.Contains("pnl") || joined.Contains("profit") || joined.Contains("net")))
                {
                    headerRowIndex = r;
                    return "Generic Trading Journal";
                }

                // Summary / Balance sheet check
                if (joined.Contains("balance") && joined.Contains("equity") && joined.Contains("credit") && !joined.Contains("volume"))
                {
                    return "Summary / Account Details";
                }
            }

            return "Unrecognized Table Format";
        }

        public static CsvParseResult ParseExcel(byte[] fileBytes, string fileName, int destinationTradingAccountId, string targetSheetName = null, int timezoneOffsetHours = 0)
        {
            var result = new CsvParseResult();
            if (fileBytes == null || fileBytes.Length == 0)
            {
                result.Summary.Errors.Add(new CsvImportRowError
                {
                    RowNumber = 0,
                    RawLine = string.Empty,
                    ErrorMessage = "Excel file buffer is empty (0 bytes)."
                });
                return result;
            }

            using (var ms = new MemoryStream(fileBytes))
            {
                IWorkbook workbook = null;
                try
                {
                    workbook = WorkbookFactory.Create(ms);
                }
                catch (Exception ex)
                {
                    result.Summary.Errors.Add(new CsvImportRowError
                    {
                        RowNumber = 0,
                        RawLine = string.Empty,
                        ErrorMessage = $"Failed to parse Excel workbook: {ex.Message}. Ensure file is not password-protected or corrupted."
                    });
                    return result;
                }

                IFormulaEvaluator evaluator = null;
                try
                {
                    evaluator = workbook.GetCreationHelper().CreateFormulaEvaluator();
                }
                catch { }

                // Gather available sheets
                var allSheets = new List<WorksheetInfoDto>();
                for (int i = 0; i < workbook.NumberOfSheets; i++)
                {
                    ISheet s = workbook.GetSheetAt(i);
                    allSheets.Add(new WorksheetInfoDto
                    {
                        SheetName = s.SheetName,
                        SheetIndex = i,
                        RowCount = s.LastRowNum >= 0 ? s.LastRowNum + 1 : 0
                    });
                }

                // Determine target sheet
                ISheet targetSheet = null;
                if (!string.IsNullOrWhiteSpace(targetSheetName))
                {
                    targetSheet = workbook.GetSheet(targetSheetName.Trim());
                }

                if (targetSheet == null)
                {
                    // Auto-select: look for sheet with trading transactions
                    int bestHeaderIdx = -1;
                    string bestFormat = string.Empty;

                    for (int i = 0; i < workbook.NumberOfSheets; i++)
                    {
                        var s = workbook.GetSheetAt(i);
                        string fmt = DetectSheetFormat(s, out int hIdx);
                        if (!fmt.Contains("Summary") && !fmt.Contains("Unrecognized") && hIdx >= 0)
                        {
                            targetSheet = s;
                            bestFormat = fmt;
                            bestHeaderIdx = hIdx;
                            break;
                        }
                    }

                    if (targetSheet == null)
                    {
                        // Fallback to first non-empty sheet
                        for (int i = 0; i < workbook.NumberOfSheets; i++)
                        {
                            var s = workbook.GetSheetAt(i);
                            if (s.LastRowNum > 0)
                            {
                                targetSheet = s;
                                break;
                            }
                        }
                    }
                }

                if (targetSheet == null)
                {
                    result.Summary.Errors.Add(new CsvImportRowError
                    {
                        RowNumber = 0,
                        RawLine = string.Empty,
                        ErrorMessage = "Excel workbook contains no valid trading worksheets."
                    });
                    return result;
                }

                string detectedFormat = DetectSheetFormat(targetSheet, out int headerIdx);
                if (headerIdx < 0) headerIdx = 0;

                result.Summary.AvailableWorksheets = InspectSheets(fileBytes, fileName);
                result.Summary.SelectedWorksheet = targetSheet.SheetName;
                result.Summary.DetectedFormat = detectedFormat;

                // Parse transactions from targetSheet
                ParseSheetTransactions(targetSheet, headerIdx, detectedFormat, destinationTradingAccountId, timezoneOffsetHours, evaluator, result);
            }

            return result;
        }

        private static void ParseSheetTransactions(
            ISheet sheet,
            int headerRowIndex,
            string format,
            int destinationTradingAccountId,
            int timezoneOffsetHours,
            IFormulaEvaluator evaluator,
            CsvParseResult result)
        {
            IRow headerRow = sheet.GetRow(headerRowIndex);
            if (headerRow == null)
            {
                result.Summary.Errors.Add(new CsvImportRowError
                {
                    RowNumber = headerRowIndex + 1,
                    RawLine = string.Empty,
                    ErrorMessage = "Header row could not be located in selected worksheet."
                });
                return;
            }

            // Build dynamic column map from header cell names
            var colMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int c = 0; c < headerRow.LastCellNum; c++)
            {
                var cell = headerRow.GetCell(c);
                string text = GetFormattedCellValue(cell, evaluator)?.Trim() ?? string.Empty;
                if (!string.IsNullOrEmpty(text) && !colMap.ContainsKey(text))
                {
                    colMap[text] = c;
                    result.Summary.ColumnMappings[text] = $"Col #{c + 1}";
                }
            }

            int lastRow = sheet.LastRowNum;
            result.Summary.TotalRowsRead = Math.Max(0, lastRow - headerRowIndex);

            // Separate parsers based on detected format
            if (format == "NSE Stock Positions/Holdings")
            {
                ParseNseHoldingsSheet(sheet, headerRowIndex, lastRow, colMap, destinationTradingAccountId, evaluator, result);
            }
            else if (format == "MT5 Orders History")
            {
                ParseMt5OrdersSheet(sheet, headerRowIndex, lastRow, colMap, destinationTradingAccountId, timezoneOffsetHours, evaluator, result);
            }
            else
            {
                // Default: MT5 Deals / Generic closed & open trades
                ParseGenericOrDealsSheet(sheet, headerRowIndex, lastRow, colMap, destinationTradingAccountId, timezoneOffsetHours, evaluator, result);
            }
        }

        private static void ParseGenericOrDealsSheet(
            ISheet sheet,
            int headerRowIndex,
            int lastRow,
            Dictionary<string, int> colMap,
            int destinationTradingAccountId,
            int timezoneOffsetHours,
            IFormulaEvaluator evaluator,
            CsvParseResult result)
        {
            int colTicket = FindCol(colMap, "Position", "Ticket", "Deal", "ID", "#", "Position ID");
            int colTime = FindCol(colMap, "Time", "Date", "Open Time", "Execution Time", "DateTime");
            int colCloseTime = FindCol(colMap, "Close Time", "Exit Time", "Closed Time");
            int colSymbol = FindCol(colMap, "Symbol", "Item", "Instrument", "Pair", "Ticker", "Security");
            int colType = FindCol(colMap, "Type", "Direction", "Action", "Side", "Order Type");
            int colVolume = FindCol(colMap, "Volume", "Lots", "Size", "Qty", "Quantity", "Contracts");
            int colPrice = FindCol(colMap, "Price", "Open Price", "Entry Price", "Buy Price", "Rate");
            int colClosePrice = FindCol(colMap, "Close Price", "Exit Price", "Sell Price", "Close");
            int colSL = FindCol(colMap, "S / L", "S/L", "SL", "Stop Loss", "Stop");
            int colTP = FindCol(colMap, "T / P", "T/P", "TP", "Take Profit", "Target");
            int colCommission = FindCol(colMap, "Commission", "Comm", "Fee", "Brokerage");
            int colSwap = FindCol(colMap, "Swap", "Rollover", "Financing");
            int colProfit = FindCol(colMap, "Profit", "P/L", "Net Profit", "Realized P/L", "PnL", "Net PnL", "Gain");
            int colComment = FindCol(colMap, "Comment", "Notes", "Strategy", "Remark", "Description");

            for (int r = headerRowIndex + 1; r <= lastRow; r++)
            {
                IRow row = sheet.GetRow(r);
                if (row == null || IsRowBlank(row, evaluator)) continue;

                try
                {
                    string rawSymbol = GetCellVal(row, colSymbol, evaluator);
                    string rawType = GetCellVal(row, colType, evaluator);
                    string rawVolume = GetCellVal(row, colVolume, evaluator);
                    string rawPrice = GetCellVal(row, colPrice, evaluator);
                    string rawTime = GetCellVal(row, colTime, evaluator);
                    string rawProfit = GetCellVal(row, colProfit, evaluator);

                    // Skip summary subtotal footer rows (e.g. "Total:", "Balance:", "Deposit")
                    if (string.IsNullOrWhiteSpace(rawSymbol))
                    {
                        string checkLine = GetRowJoined(row, evaluator).ToLowerInvariant();
                        if (checkLine.Contains("total") || checkLine.Contains("balance") || checkLine.Contains("deposit") || checkLine.Contains("closed p/l"))
                        {
                            continue;
                        }
                    }

                    if (string.IsNullOrWhiteSpace(rawSymbol))
                    {
                        result.Summary.FailedRowsCount++;
                        result.Summary.Errors.Add(new CsvImportRowError
                        {
                            RowNumber = r + 1,
                            RawLine = GetRowJoined(row, evaluator),
                            ErrorMessage = "Symbol / Instrument identifier is missing."
                        });
                        continue;
                    }

                    // Parse direction
                    byte tradeType = 1; // Buy
                    string lowerType = rawType?.ToLowerInvariant() ?? "";
                    if (lowerType.Contains("sell") || lowerType.Contains("short"))
                    {
                        tradeType = 2; // Sell
                    }

                    // Parse numeric volume (reject missing/zero volume rather than fabricating 1.0)
                    decimal volume = ParseDecimalClean(rawVolume);
                    if (volume <= 0)
                    {
                        result.Summary.FailedRowsCount++;
                        result.Summary.Errors.Add(new CsvImportRowError
                        {
                            RowNumber = r + 1,
                            RawLine = GetRowJoined(row, evaluator),
                            ErrorMessage = $"Volume/Lot size must be greater than zero (found: '{rawVolume}')."
                        });
                        continue;
                    }

                    // Parse Open / Entry price (reject invalid/missing entry price)
                    decimal openPrice = ParseDecimalClean(rawPrice);
                    if (openPrice <= 0)
                    {
                        result.Summary.FailedRowsCount++;
                        result.Summary.Errors.Add(new CsvImportRowError
                        {
                            RowNumber = r + 1,
                            RawLine = GetRowJoined(row, evaluator),
                            ErrorMessage = $"Entry/Open price must be greater than zero (found: '{rawPrice}')."
                        });
                        continue;
                    }

                    string rawClosePrice = GetCellVal(row, colClosePrice, evaluator);
                    decimal parsedClosePrice = ParseDecimalClean(rawClosePrice);
                    if (parsedClosePrice < 0)
                    {
                        result.Summary.FailedRowsCount++;
                        result.Summary.Errors.Add(new CsvImportRowError
                        {
                            RowNumber = r + 1,
                            RawLine = GetRowJoined(row, evaluator),
                            ErrorMessage = $"Close price cannot be negative (found: '{rawClosePrice}')."
                        });
                        continue;
                    }
                    decimal? closePrice = parsedClosePrice > 0 ? (decimal?)parsedClosePrice : null;

                    // Parse SL / TP
                    decimal? stopLoss = ParseNullableDecimal(GetCellVal(row, colSL, evaluator));
                    decimal? takeProfit = ParseNullableDecimal(GetCellVal(row, colTP, evaluator));
                    decimal commission = ParseDecimalClean(GetCellVal(row, colCommission, evaluator));
                    decimal swap = ParseDecimalClean(GetCellVal(row, colSwap, evaluator));
                    decimal netProfit = ParseDecimalClean(rawProfit);

                    // Parse timestamps (reject invalid timestamps rather than fabricating UtcNow)
                    if (!TryParseDateTimeClean(rawTime, timezoneOffsetHours, out DateTime openTime))
                    {
                        result.Summary.FailedRowsCount++;
                        result.Summary.Errors.Add(new CsvImportRowError
                        {
                            RowNumber = r + 1,
                            RawLine = GetRowJoined(row, evaluator),
                            ErrorMessage = $"Entry/Open timestamp is missing or invalid (found: '{rawTime}')."
                        });
                        continue;
                    }

                    string rawCloseTime = GetCellVal(row, colCloseTime, evaluator);
                    DateTime? closeTime = null;
                    if (!string.IsNullOrWhiteSpace(rawCloseTime))
                    {
                        if (!TryParseDateTimeClean(rawCloseTime, timezoneOffsetHours, out DateTime parsedCloseDt))
                        {
                            result.Summary.FailedRowsCount++;
                            result.Summary.Errors.Add(new CsvImportRowError
                            {
                                RowNumber = r + 1,
                                RawLine = GetRowJoined(row, evaluator),
                                ErrorMessage = $"Close timestamp is invalid (found: '{rawCloseTime}')."
                            });
                            continue;
                        }
                        if (parsedCloseDt < openTime)
                        {
                            result.Summary.FailedRowsCount++;
                            result.Summary.Errors.Add(new CsvImportRowError
                            {
                                RowNumber = r + 1,
                                RawLine = GetRowJoined(row, evaluator),
                                ErrorMessage = $"Close time ({parsedCloseDt:u}) cannot precede Open time ({openTime:u})."
                            });
                            continue;
                        }
                        closeTime = parsedCloseDt;
                    }
                    else if (closePrice.HasValue)
                    {
                        // Single-timestamp closed trade sheet (e.g. MT5 Deal Time only)
                        closeTime = openTime;
                    }

                    bool isOpenTrade = !closePrice.HasValue && !closeTime.HasValue;

                    long? ticketId = ParseNullableLong(GetCellVal(row, colTicket, evaluator));
                    string comment = GetCellVal(row, colComment, evaluator);

                    var trade = new Trade
                    {
                        TradingAccountId = destinationTradingAccountId,
                        Symbol = rawSymbol.Trim().ToUpperInvariant(),
                        TradeType = tradeType,
                        Volume = volume,
                        OpenPrice = openPrice,
                        ClosePrice = closePrice,
                        StopLoss = stopLoss,
                        TakeProfit = takeProfit,
                        Commission = commission,
                        Swap = swap,
                        NetProfit = isOpenTrade ? 0m : netProfit,
                        OpenTime = openTime,
                        CloseTime = closeTime,
                        PositionTicket = ticketId,
                        TicketId = ticketId,
                        Source = "Excel",
                        Status = (byte)1,
                        IsIncomplete = false,
                        Notes = !string.IsNullOrWhiteSpace(comment) ? comment : "Imported from Excel workbook."
                    };

                    // Compute R-Multiple if SL and ClosePrice are defined
                    if (openPrice > 0 && stopLoss.HasValue && stopLoss.Value > 0 && closePrice.HasValue)
                    {
                        decimal riskDistance = Math.Abs(openPrice - stopLoss.Value);
                        if (riskDistance > 0)
                        {
                            decimal profitDistance = tradeType == 1 ? (closePrice.Value - openPrice) : (openPrice - closePrice.Value);
                            trade.RMultiple = Math.Round(profitDistance / riskDistance, 2);
                        }
                    }

                    result.Trades.Add(trade);
                    result.Summary.ValidTradesCount++;
                }
                catch (Exception ex)
                {
                    result.Summary.FailedRowsCount++;
                    result.Summary.Errors.Add(new CsvImportRowError
                    {
                        RowNumber = r + 1,
                        RawLine = GetRowJoined(row, evaluator),
                        ErrorMessage = $"Parsing error: {ex.Message}"
                    });
                }
            }
        }

        private static void ParseNseHoldingsSheet(
            ISheet sheet,
            int headerRowIndex,
            int lastRow,
            Dictionary<string, int> colMap,
            int destinationTradingAccountId,
            IFormulaEvaluator evaluator,
            CsvParseResult result)
        {
            int colScrip = FindCol(colMap, "Instrument", "Symbol", "Scrip", "Stock", "Company Name", "Security");
            int colQty = FindCol(colMap, "Qty", "Quantity", "Holding Qty", "Available Qty", "Net Qty");
            int colAvgPrice = FindCol(colMap, "Avg. cost", "Avg Price", "Avg Cost", "Buy Price", "Average Price", "Cost Price");
            int colCMP = FindCol(colMap, "LTP", "CMP", "Current Price", "Market Price", "Close Price");
            int colPnl = FindCol(colMap, "P&L", "Unrealized P&L", "Net P&L", "Profit / Loss", "Gain");

            for (int r = headerRowIndex + 1; r <= lastRow; r++)
            {
                IRow row = sheet.GetRow(r);
                if (row == null || IsRowBlank(row, evaluator)) continue;

                string rawSymbol = GetCellVal(row, colScrip, evaluator);
                if (string.IsNullOrWhiteSpace(rawSymbol)) continue;

                string lower = rawSymbol.ToLowerInvariant();
                if (lower.Contains("total") || lower.Contains("subtotal") || lower.Contains("account")) continue;

                try
                {
                    decimal qty = ParseDecimalClean(GetCellVal(row, colQty, evaluator));
                    if (qty <= 0) continue;

                    decimal avgPrice = ParseDecimalClean(GetCellVal(row, colAvgPrice, evaluator));
                    decimal cmp = ParseDecimalClean(GetCellVal(row, colCMP, evaluator));
                    decimal pnl = ParseDecimalClean(GetCellVal(row, colPnl, evaluator));

                    // Rule 7 Invariant: NSE Stock Holdings are open positions. Tag explicitly so they are NOT
                    // recorded as realized closed profits.
                    var holding = new Trade
                    {
                        TradingAccountId = destinationTradingAccountId,
                        Symbol = rawSymbol.Trim().ToUpperInvariant(),
                        TradeType = (byte)1, // Stock Long Holding
                        Volume = qty,
                        OpenPrice = avgPrice,
                        ClosePrice = null,
                        GrossProfit = 0m,
                        NetProfit = 0m, // Realized P&L is strictly 0 for open holdings
                        OpenTime = DateTime.UtcNow.Date,
                        CloseTime = null, // Open Position
                        Source = "NSE_Excel",
                        Status = (byte)1,
                        IsIncomplete = true,
                        Notes = $"<!--HOLDING:OPEN_POSITION--> NSE Stock Holding (CMP: {cmp:F2}, Unrealized P&L: {pnl:F2})"
                    };

                    result.Trades.Add(holding);
                    result.Summary.ValidTradesCount++;
                }
                catch (Exception ex)
                {
                    result.Summary.FailedRowsCount++;
                    result.Summary.Errors.Add(new CsvImportRowError
                    {
                        RowNumber = r + 1,
                        RawLine = GetRowJoined(row, evaluator),
                        ErrorMessage = $"Failed to parse NSE holding: {ex.Message}"
                    });
                }
            }
        }

        private static void ParseMt5OrdersSheet(
            ISheet sheet,
            int headerRowIndex,
            int lastRow,
            Dictionary<string, int> colMap,
            int destinationTradingAccountId,
            int timezoneOffsetHours,
            IFormulaEvaluator evaluator,
            CsvParseResult result)
        {
            int colTicket = FindCol(colMap, "Order", "Ticket", "#");
            int colTime = FindCol(colMap, "Open Time", "Time", "Setup Time");
            int colSymbol = FindCol(colMap, "Symbol", "Item");
            int colType = FindCol(colMap, "Type", "Direction");
            int colVolume = FindCol(colMap, "Volume", "Lots");
            int colPrice = FindCol(colMap, "Price", "Order Price");
            int colState = FindCol(colMap, "State", "Status");

            for (int r = headerRowIndex + 1; r <= lastRow; r++)
            {
                IRow row = sheet.GetRow(r);
                if (row == null || IsRowBlank(row, evaluator)) continue;

                string rawSymbol = GetCellVal(row, colSymbol, evaluator);
                if (string.IsNullOrWhiteSpace(rawSymbol)) continue;

                try
                {
                    string rawType = GetCellVal(row, colType, evaluator);
                    byte tradeType = (rawType != null && rawType.ToLowerInvariant().Contains("sell")) ? (byte)2 : (byte)1;
                    decimal volume = ParseDecimalClean(GetCellVal(row, colVolume, evaluator));
                    decimal price = ParseDecimalClean(GetCellVal(row, colPrice, evaluator));
                    DateTime openTime = ParseDateTimeClean(GetCellVal(row, colTime, evaluator), timezoneOffsetHours);
                    long? ticketId = ParseNullableLong(GetCellVal(row, colTicket, evaluator));
                    string state = GetCellVal(row, colState, evaluator);

                    var order = new Trade
                    {
                        TradingAccountId = destinationTradingAccountId,
                        Symbol = rawSymbol.Trim().ToUpperInvariant(),
                        TradeType = tradeType,
                        Volume = volume > 0 ? volume : 1.0m,
                        OpenPrice = price,
                        ClosePrice = price,
                        NetProfit = 0m,
                        OpenTime = openTime,
                        CloseTime = null,
                        PositionTicket = ticketId,
                        TicketId = ticketId,
                        Source = "MT5_Orders_Excel",
                        Status = (byte)1,
                        Notes = $"<!--MT5_ORDER:{ticketId}--> State: {state}"
                    };

                    result.Trades.Add(order);
                    result.Summary.ValidTradesCount++;
                }
                catch (Exception ex)
                {
                    result.Summary.FailedRowsCount++;
                    result.Summary.Errors.Add(new CsvImportRowError
                    {
                        RowNumber = r + 1,
                        RawLine = GetRowJoined(row, evaluator),
                        ErrorMessage = $"Failed to parse MT5 order: {ex.Message}"
                    });
                }
            }
        }

        private static int FindCol(Dictionary<string, int> colMap, params string[] candidateNames)
        {
            foreach (var name in candidateNames)
            {
                if (colMap.TryGetValue(name, out int idx)) return idx;
            }
            // Case-insensitive substring match
            foreach (var kv in colMap)
            {
                foreach (var name in candidateNames)
                {
                    if (kv.Key.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return kv.Value;
                    }
                }
            }
            return -1;
        }

        private static string GetCellVal(IRow row, int colIndex, IFormulaEvaluator evaluator)
        {
            if (row == null || colIndex < 0 || colIndex >= row.LastCellNum) return string.Empty;
            var cell = row.GetCell(colIndex);
            return GetFormattedCellValue(cell, evaluator);
        }

        private static string GetFormattedCellValue(ICell cell, IFormulaEvaluator evaluator)
        {
            if (cell == null) return string.Empty;

            switch (cell.CellType)
            {
                case CellType.String:
                    return cell.StringCellValue?.Trim() ?? string.Empty;

                case CellType.Numeric:
                    if (DateUtil.IsCellDateFormatted(cell))
                    {
                        var dt = cell.DateCellValue;
                        return dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                    }
                    return cell.NumericCellValue.ToString(CultureInfo.InvariantCulture);

                case CellType.Boolean:
                    return cell.BooleanCellValue ? "true" : "false";

                case CellType.Formula:
                    try
                    {
                        var evalResult = evaluator?.Evaluate(cell);
                        if (evalResult != null)
                        {
                            switch (evalResult.CellType)
                            {
                                case CellType.Numeric:
                                    if (DateUtil.IsCellDateFormatted(cell))
                                    {
                                        return cell.DateCellValue.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                                    }
                                    return evalResult.NumberValue.ToString(CultureInfo.InvariantCulture);

                                case CellType.String:
                                    return evalResult.StringValue?.Trim() ?? string.Empty;

                                case CellType.Boolean:
                                    return evalResult.BooleanValue ? "true" : "false";
                            }
                        }
                        return cell.ToString()?.Trim() ?? string.Empty;
                    }
                    catch
                    {
                        return cell.ToString()?.Trim() ?? string.Empty;
                    }

                case CellType.Blank:
                    return string.Empty;

                default:
                    return cell.ToString()?.Trim() ?? string.Empty;
            }
        }

        private static bool IsRowBlank(IRow row, IFormulaEvaluator evaluator)
        {
            if (row == null) return true;
            for (int c = 0; c < row.LastCellNum; c++)
            {
                var cell = row.GetCell(c);
                if (cell != null && !string.IsNullOrWhiteSpace(GetFormattedCellValue(cell, evaluator)))
                {
                    return false;
                }
            }
            return true;
        }

        private static string GetRowJoined(IRow row, IFormulaEvaluator evaluator)
        {
            if (row == null) return string.Empty;
            var list = new List<string>();
            for (int c = 0; c < row.LastCellNum; c++)
            {
                list.Add(GetFormattedCellValue(row.GetCell(c), evaluator));
            }
            return string.Join(" | ", list);
        }

        public static decimal ParseDecimalClean(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return 0m;

            string clean = input.Trim();

            // Check if accounting format bracket negative: "(123.45)" or "(₹ 123.45)"
            bool isNegative = false;
            if (clean.StartsWith("(") && clean.EndsWith(")"))
            {
                isNegative = true;
                clean = clean.Substring(1, clean.Length - 2).Trim();
            }

            // Extract only digits, decimal separator, and explicit minus
            var sb = new System.Text.StringBuilder();
            if (isNegative) sb.Append('-');

            foreach (char ch in clean)
            {
                if (char.IsDigit(ch) || ch == '.')
                {
                    sb.Append(ch);
                }
                else if (ch == '-' && sb.Length == 0)
                {
                    sb.Append('-');
                }
            }

            string numStr = sb.ToString();
            if (decimal.TryParse(numStr, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal val))
            {
                return val;
            }
            return 0m;
        }

        private static decimal? ParseNullableDecimal(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            decimal val = ParseDecimalClean(input);
            return val != 0m ? (decimal?)val : null;
        }

        private static long? ParseNullableLong(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            string clean = Regex.Replace(input, @"[^\d]", "");
            if (long.TryParse(clean, out long val)) return val;
            return null;
        }

        private static bool TryParseDateTimeClean(string input, int timezoneOffsetHours, out DateTime parsedDt)
        {
            parsedDt = DateTime.MinValue;
            if (string.IsNullOrWhiteSpace(input)) return false;

            string clean = input.Trim();
            foreach (var fmt in RecognizedDateFormats)
            {
                if (DateTime.TryParseExact(clean, fmt, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
                {
                    parsedDt = timezoneOffsetHours != 0 ? dt.AddHours(timezoneOffsetHours) : dt;
                    return parsedDt >= new DateTime(2000, 1, 1);
                }
            }

            if (DateTime.TryParse(clean, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime fallback))
            {
                parsedDt = timezoneOffsetHours != 0 ? fallback.AddHours(timezoneOffsetHours) : fallback;
                return parsedDt >= new DateTime(2000, 1, 1);
            }

            return false;
        }

        private static DateTime ParseDateTimeClean(string input, int timezoneOffsetHours)
        {
            return TryParseDateTimeClean(input, timezoneOffsetHours, out DateTime dt) ? dt : DateTime.UtcNow;
        }
    }
}
