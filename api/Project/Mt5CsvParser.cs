using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Project
{
    public class CsvImportRowError
    {
        public int RowNumber { get; set; }
        public string RawLine { get; set; }
        public string ErrorMessage { get; set; }
    }

    public class CsvAccountAdjustment
    {
        public long DealId { get; set; }
        public DateTime TimeUtc { get; set; }
        public string Type { get; set; } // "deposit", "withdrawal", "credit"
        public decimal Amount { get; set; }
        public string Comment { get; set; }
    }

    public class CsvImportSummary
    {
        public int TotalRowsRead { get; set; }
        public int ValidTradesCount { get; set; }
        public int DuplicateCount { get; set; }
        public int FailedRowsCount { get; set; }
        public int SkippedRowsCount { get; set; }
        public int AccountAdjustmentsCount { get; set; }
        public string DetectedFormat { get; set; }
        public string SelectedWorksheet { get; set; }
        public List<WorksheetInfoDto> AvailableWorksheets { get; set; } = new List<WorksheetInfoDto>();
        public Dictionary<string, string> ColumnMappings { get; set; } = new Dictionary<string, string>();
        public List<CsvImportRowError> Errors { get; set; } = new List<CsvImportRowError>();
    }

    public class CsvParseResult
    {
        public List<Trade> Trades { get; set; } = new List<Trade>();
        public List<CsvAccountAdjustment> Adjustments { get; set; } = new List<CsvAccountAdjustment>();
        public CsvImportSummary Summary { get; set; } = new CsvImportSummary();
    }

    /// <summary>
    /// Institutional multi-format CSV/TSV/HTML parser for MetaTrader 5 and generic trading journals.
    /// Handles UTF-16LE, UTF-16BE, UTF-8 BOM, tab/comma/semicolon delimiters, paired in/out deals,
    /// single-row closed trades, open trades, and balance adjustments with full row-level audit errors.
    /// </summary>
    public static class Mt5CsvParser
    {
        private static readonly string[] DateFormats = new[]
        {
            "yyyy.MM.dd HH:mm:ss", "yyyy.MM.dd HH:mm",
            "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm",
            "yyyy/MM/dd HH:mm:ss", "yyyy/MM/dd HH:mm",
            "dd.MM.yyyy HH:mm:ss", "dd.MM.yyyy HH:mm",
            "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm",
            "MM/dd/yyyy HH:mm:ss", "MM/dd/yyyy HH:mm",
            "yyyy-MM-ddTHH:mm:ssZ", "yyyy-MM-ddTHH:mm:ss",
            "yyyy-MM-dd"
        };

        /// <summary>
        /// Detects encoding from raw byte buffer (handles MT5 UTF-16LE exports with or without BOM).
        /// </summary>
        public static string DecodeContent(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return string.Empty;

            // 1. Check BOM
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            }
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            }
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            }

            // 2. Heuristic check for UTF-16LE without BOM (common in Windows clipboard / file copy)
            int checkLen = Math.Min(bytes.Length, 120);
            int zeroEvenCount = 0;
            for (int i = 1; i < checkLen; i += 2)
            {
                if (bytes[i] == 0) zeroEvenCount++;
            }
            if (zeroEvenCount > (checkLen / 4))
            {
                return Encoding.Unicode.GetString(bytes);
            }

            // 3. UTF-8 or Windows-1252 fallback
            try
            {
                var utf8Strict = new UTF8Encoding(false, true);
                return utf8Strict.GetString(bytes);
            }
            catch
            {
                return Encoding.GetEncoding("windows-1252").GetString(bytes);
            }
        }

        public static bool IsZipArchive(byte[] bytes)
        {
            return bytes != null && bytes.Length >= 4 && bytes[0] == 0x50 && bytes[1] == 0x4B && bytes[2] == 0x03 && bytes[3] == 0x04;
        }

        public static CsvParseResult ParseBytes(byte[] fileBytes, string fileName, int destinationTradingAccountId, int timezoneOffsetHours = 0)
        {
            var result = new CsvParseResult();
            if (fileBytes == null || fileBytes.Length == 0)
            {
                result.Summary.Errors.Add(new CsvImportRowError
                {
                    RowNumber = 0,
                    RawLine = string.Empty,
                    ErrorMessage = "Attached file buffer is empty (0 bytes)."
                });
                return result;
            }

            // 1. Check if OpenXML Excel archive (.xlsx ZIP)
            if (IsZipArchive(fileBytes))
            {
                try
                {
                    string tsvFromExcel = ExtractTsvFromOpenXml(fileBytes);
                    if (!string.IsNullOrWhiteSpace(tsvFromExcel))
                    {
                        return ParseDelimitedText(tsvFromExcel, destinationTradingAccountId, timezoneOffsetHours);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[Mt5CsvParser] OpenXml extraction fallback: {ex.Message}");
                }
            }

            // 2. Decode text using multi-encoding detector (handles UTF-16LE, UTF-16BE, UTF-8 BOM, ANSI)
            string decodedText = DecodeContent(fileBytes);
            if (string.IsNullOrWhiteSpace(decodedText))
            {
                result.Summary.Errors.Add(new CsvImportRowError
                {
                    RowNumber = 0,
                    RawLine = string.Empty,
                    ErrorMessage = "File content could not be decoded into readable text."
                });
                return result;
            }

            // 3. Check if XML SpreadsheetML report (MT5 XML / Excel 2003 XML)
            if (decodedText.IndexOf("<Workbook", StringComparison.OrdinalIgnoreCase) >= 0 &&
                decodedText.IndexOf("<Table", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string tsvFromXml = ExtractTsvFromSpreadsheetML(decodedText);
                if (!string.IsNullOrWhiteSpace(tsvFromXml))
                {
                    return ParseDelimitedText(tsvFromXml, destinationTradingAccountId, timezoneOffsetHours);
                }
            }

            // 4. Check if HTML report (ReportHistory.html or HTML disguised as .xlsx/.xls)
            if (decodedText.IndexOf("<html", StringComparison.OrdinalIgnoreCase) >= 0 ||
                decodedText.IndexOf("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase) >= 0 ||
                decodedText.IndexOf("ReportHistory", StringComparison.OrdinalIgnoreCase) >= 0 ||
                (decodedText.IndexOf("<table", StringComparison.OrdinalIgnoreCase) >= 0 && decodedText.IndexOf("<tr", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return ParseHtmlReport(decodedText, destinationTradingAccountId, timezoneOffsetHours);
            }

            // 5. Delimited text (CSV, TSV, Semicolon)
            return ParseDelimitedText(decodedText, destinationTradingAccountId, timezoneOffsetHours);
        }

        public static CsvParseResult Parse(string content, int destinationTradingAccountId, int timezoneOffsetHours = 0)
        {
            var result = new CsvParseResult();
            if (string.IsNullOrWhiteSpace(content))
            {
                result.Summary.Errors.Add(new CsvImportRowError
                {
                    RowNumber = 0,
                    RawLine = string.Empty,
                    ErrorMessage = "File content is empty."
                });
                return result;
            }

            // Check if SpreadsheetML XML
            if (content.IndexOf("<Workbook", StringComparison.OrdinalIgnoreCase) >= 0 &&
                content.IndexOf("<Table", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string tsvFromXml = ExtractTsvFromSpreadsheetML(content);
                if (!string.IsNullOrWhiteSpace(tsvFromXml))
                {
                    return ParseDelimitedText(tsvFromXml, destinationTradingAccountId, timezoneOffsetHours);
                }
            }

            // Check if HTML report
            if (content.IndexOf("<html", StringComparison.OrdinalIgnoreCase) >= 0 ||
                content.IndexOf("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase) >= 0 ||
                content.IndexOf("ReportHistory", StringComparison.OrdinalIgnoreCase) >= 0 ||
                (content.IndexOf("<table", StringComparison.OrdinalIgnoreCase) >= 0 && content.IndexOf("<tr", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return ParseHtmlReport(content, destinationTradingAccountId, timezoneOffsetHours);
            }

            return ParseDelimitedText(content, destinationTradingAccountId, timezoneOffsetHours);
        }

        private static bool IsCandleBarExport(string[] headers, List<string> lines)
        {
            if (headers == null || headers.Length == 0) return false;
            string joined = string.Join(" ", headers).ToLowerInvariant().Replace("<", "").Replace(">", "");
            
            bool hasOhlc = joined.Contains("open") && joined.Contains("high") && joined.Contains("low") && joined.Contains("close");
            bool hasDeals = joined.Contains("deal") || joined.Contains("profit") || joined.Contains("commission") || joined.Contains("pnl") || joined.Contains("direction");
            
            if (hasOhlc && !hasDeals) return true;

            // Check raw line 0 or line 1 for MT5 bar format (<DATE>\t<TIME>\t<OPEN>\t<HIGH>...)
            string firstLine = lines.FirstOrDefault() ?? "";
            if (firstLine.IndexOf("<OPEN>", StringComparison.OrdinalIgnoreCase) >= 0 ||
                firstLine.IndexOf("<HIGH>", StringComparison.OrdinalIgnoreCase) >= 0 ||
                firstLine.IndexOf("<TICKVOL>", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return false;
        }

        private static int GetColumnIndex(string cellRef)
        {
            if (string.IsNullOrEmpty(cellRef)) return -1;
            int col = 0;
            for (int i = 0; i < cellRef.Length; i++)
            {
                char ch = cellRef[i];
                if (char.IsLetter(ch))
                {
                    col = col * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
                }
                else break;
            }
            return col - 1; // 0-based column index
        }

        private static string ExtractTsvFromOpenXml(byte[] fileBytes)
        {
            using (var ms = new MemoryStream(fileBytes))
            using (var archive = new ZipArchive(ms, ZipArchiveMode.Read))
            {
                // 1. Read Shared Strings (xl/sharedStrings.xml)
                var sharedStrings = new List<string>();
                var ssEntry = archive.GetEntry("xl/sharedStrings.xml") ?? archive.GetEntry("xl/SharedStrings.xml");
                if (ssEntry != null)
                {
                    using (var stream = ssEntry.Open())
                    {
                        var xdoc = XDocument.Load(stream);
                        XNamespace ns = xdoc.Root.Name.Namespace;
                        foreach (var si in xdoc.Root.Elements(ns + "si"))
                        {
                            var sb = new StringBuilder();
                            foreach (var t in si.Descendants(ns + "t"))
                            {
                                sb.Append(t.Value);
                            }
                            sharedStrings.Add(sb.ToString());
                        }
                    }
                }

                // 2. Locate main worksheet
                var sheetEntry = archive.GetEntry("xl/worksheets/sheet1.xml")
                              ?? archive.Entries.FirstOrDefault(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml"));
                if (sheetEntry == null) return string.Empty;

                var tsvLines = new List<string>();
                using (var stream = sheetEntry.Open())
                {
                    var xdoc = XDocument.Load(stream);
                    XNamespace ns = xdoc.Root.Name.Namespace;
                    var sheetData = xdoc.Root.Element(ns + "sheetData");
                    if (sheetData == null) return string.Empty;

                    foreach (var row in sheetData.Elements(ns + "row"))
                    {
                        var cellDict = new SortedDictionary<int, string>();
                        foreach (var c in row.Elements(ns + "c"))
                        {
                            string r = (string)c.Attribute("r");
                            int colIdx = GetColumnIndex(r);
                            string t = (string)c.Attribute("t");
                            string val = string.Empty;
                            if (t == "s") // Shared String index
                            {
                                var v = c.Element(ns + "v");
                                if (v != null && int.TryParse(v.Value, out int idx) && idx >= 0 && idx < sharedStrings.Count)
                                {
                                    val = sharedStrings[idx];
                                }
                            }
                            else if (t == "inlineStr")
                            {
                                var inlineT = c.Descendants(ns + "t").FirstOrDefault();
                                if (inlineT != null) val = inlineT.Value;
                            }
                            else
                            {
                                var v = c.Element(ns + "v");
                                if (v != null) val = v.Value;
                            }
                            string cleanVal = val?.Trim().Replace("\t", " ") ?? string.Empty;
                            if (colIdx >= 0)
                            {
                                cellDict[colIdx] = cleanVal;
                            }
                            else
                            {
                                cellDict[cellDict.Count] = cleanVal;
                            }
                        }

                        if (cellDict.Count > 0)
                        {
                            int maxCol = cellDict.Keys.Max();
                            var rowValues = new string[maxCol + 1];
                            for (int col = 0; col <= maxCol; col++)
                            {
                                rowValues[col] = cellDict.TryGetValue(col, out string cv) ? cv : string.Empty;
                            }
                            if (rowValues.Any(v => !string.IsNullOrEmpty(v)))
                            {
                                tsvLines.Add(string.Join("\t", rowValues));
                            }
                        }
                    }
                }
                return string.Join("\n", tsvLines);
            }
        }

        private static string ExtractTsvFromSpreadsheetML(string xmlContent)
        {
            try
            {
                var xdoc = XDocument.Parse(xmlContent);
                XNamespace ss = "urn:schemas-microsoft-com:office:spreadsheet";
                var tsvLines = new List<string>();

                foreach (var row in xdoc.Descendants(ss + "Row"))
                {
                    int currentCol = 0;
                    var cellDict = new SortedDictionary<int, string>();
                    foreach (var cell in row.Elements(ss + "Cell"))
                    {
                        var idxAttr = cell.Attribute(ss + "Index");
                        if (idxAttr != null && int.TryParse(idxAttr.Value, out int idxVal) && idxVal > 0)
                        {
                            currentCol = idxVal - 1;
                        }

                        var data = cell.Element(ss + "Data");
                        cellDict[currentCol] = data?.Value?.Trim().Replace("\t", " ") ?? string.Empty;
                        currentCol++;
                    }

                    if (cellDict.Count > 0)
                    {
                        int maxCol = cellDict.Keys.Max();
                        var rowValues = new string[maxCol + 1];
                        for (int col = 0; col <= maxCol; col++)
                        {
                            rowValues[col] = cellDict.TryGetValue(col, out string cv) ? cv : string.Empty;
                        }
                        if (rowValues.Any(v => !string.IsNullOrEmpty(v)))
                        {
                            tsvLines.Add(string.Join("\t", rowValues));
                        }
                    }
                }
                return string.Join("\n", tsvLines);
            }
            catch
            {
                return string.Empty;
            }
        }

        private static CsvParseResult ParseDelimitedText(string content, int targetAccountId, int tzOffsetHours)
        {
            var result = new CsvParseResult();
            var lines = content.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None)
                               .Select(l => l.Trim())
                               .Where(l => !string.IsNullOrEmpty(l))
                               .ToList();

            result.Summary.TotalRowsRead = lines.Count;
            if (lines.Count < 2)
            {
                result.Summary.Errors.Add(new CsvImportRowError
                {
                    RowNumber = 1,
                    RawLine = lines.FirstOrDefault() ?? string.Empty,
                    ErrorMessage = "File must contain at least a header row and one trade row."
                });
                result.Summary.FailedRowsCount = lines.Count;
                return result;
            }

            // Detect delimiter: tab, semicolon, comma
            char delimiter = DetectDelimiter(lines.Take(10));

            // Dynamically scan for the true header row (up to first 30 lines)
            int headerLineIndex = 0;
            string[] rawHeaders = SplitRow(lines[0], delimiter);
            Dictionary<string, int> headerMap = BuildHeaderIndexMap(rawHeaders);

            for (int i = 0; i < Math.Min(lines.Count, 30); i++)
            {
                string[] candidate = SplitRow(lines[i], delimiter);
                var candidateMap = BuildHeaderIndexMap(candidate);
                int matchedCount = 0;
                if (candidateMap.ContainsKey("deal") || candidateMap.ContainsKey("ticket") || candidateMap.ContainsKey("order")) matchedCount++;
                if (candidateMap.ContainsKey("symbol")) matchedCount++;
                if (candidateMap.ContainsKey("type") || candidateMap.ContainsKey("direction")) matchedCount++;
                if (candidateMap.ContainsKey("volume")) matchedCount++;
                if (candidateMap.ContainsKey("profit") || candidateMap.ContainsKey("netprofit")) matchedCount++;
                if (candidateMap.ContainsKey("price") || candidateMap.ContainsKey("openprice")) matchedCount++;

                if (matchedCount >= 2)
                {
                    headerLineIndex = i;
                    rawHeaders = candidate;
                    headerMap = candidateMap;
                    break;
                }
            }

            // Check if file is Candlestick Bar export instead of closed trade history
            if (IsCandleBarExport(rawHeaders, lines))
            {
                result.Summary.FailedRowsCount = lines.Count;
                result.Summary.Errors.Add(new CsvImportRowError
                {
                    RowNumber = 1,
                    RawLine = lines[0],
                    ErrorMessage = "This file appears to be historical candlestick bar data (OHLCV) rather than closed trade history. To visualize or backtest candle data, please import it into the Backtest Studio / Historical Replay."
                });
                return result;
            }

            var inDeals = new Dictionary<long, List<RawDealRecord>>();
            var outDeals = new List<RawDealRecord>();
            var singleRowTrades = new List<Trade>();

            for (int i = headerLineIndex + 1; i < lines.Count; i++)
            {
                int rowNumber = i + 1;
                string line = lines[i].Trim();
                if (string.IsNullOrWhiteSpace(line)) continue;

                string[] cells = SplitRow(line, delimiter);

                // Dynamically update headerMap if a sub-table header is encountered (e.g. section transition to Deals)
                var rowHeaderMap = BuildHeaderIndexMap(cells);
                int subHeaderMatch = 0;
                if (rowHeaderMap.ContainsKey("deal") || rowHeaderMap.ContainsKey("ticket") || rowHeaderMap.ContainsKey("order")) subHeaderMatch++;
                if (rowHeaderMap.ContainsKey("symbol")) subHeaderMatch++;
                if (rowHeaderMap.ContainsKey("type") || rowHeaderMap.ContainsKey("direction")) subHeaderMatch++;
                if (rowHeaderMap.ContainsKey("volume")) subHeaderMatch++;
                if (rowHeaderMap.ContainsKey("profit") || rowHeaderMap.ContainsKey("netprofit")) subHeaderMatch++;
                if (subHeaderMatch >= 2)
                {
                    headerMap = rowHeaderMap;
                    continue;
                }

                // Check if this line is a section heading, report title, or summary row:
                string joined = string.Join(" ", cells).ToLowerInvariant();
                if (cells.Length < 3 || 
                    joined.StartsWith("orders") || joined.StartsWith("deals") || joined.StartsWith("positions") ||
                    joined.StartsWith("summary") || joined.StartsWith("closed p/l") || joined.StartsWith("open positions") ||
                    joined.StartsWith("working orders") || joined.StartsWith("balance:") || joined.StartsWith("equity:") ||
                    joined.StartsWith("total ") || joined.StartsWith("report") || joined.StartsWith("account:"))
                {
                    // Ignore section titles and summary lines safely without logging as a trade error
                    continue;
                }

                try
                {
                    var deal = MapCellsToDeal(cells, headerMap, rowNumber, tzOffsetHours, out string rowError);
                    if (deal == null)
                    {
                        result.Summary.Errors.Add(new CsvImportRowError
                        {
                            RowNumber = rowNumber,
                            RawLine = line,
                            ErrorMessage = rowError ?? "Could not interpret row as trade or balance operation."
                        });
                        result.Summary.FailedRowsCount++;
                        continue;
                    }

                    if (deal.IsBalanceOperation)
                    {
                        result.Adjustments.Add(new CsvAccountAdjustment
                        {
                            DealId = deal.DealId,
                            TimeUtc = deal.TimeUtc,
                            Type = deal.Profit >= 0 ? "deposit" : "withdrawal",
                            Amount = Math.Abs(deal.Profit),
                            Comment = deal.Comment
                        });
                        result.Summary.AccountAdjustmentsCount++;
                    }
                    else if (deal.IsSingleRowTrade)
                    {
                        var trade = CreateTradeFromSingleRow(deal, targetAccountId);
                        singleRowTrades.Add(trade);
                    }
                    else if (deal.Direction == "in")
                    {
                        long key = deal.PositionId > 0 ? deal.PositionId : (deal.OrderId > 0 ? deal.OrderId : deal.DealId);
                        if (!inDeals.TryGetValue(key, out var list))
                        {
                            list = new List<RawDealRecord>();
                            inDeals[key] = list;
                        }
                        list.Add(deal);
                    }
                    else if (deal.Direction == "out" || deal.Direction == "in/out" || deal.Direction == "inout")
                    {
                        outDeals.Add(deal);
                    }
                    else
                    {
                        // Direction unspecified: if profit is non-zero, treat as exit deal
                        if (deal.Profit != 0 || deal.ClosePrice > 0)
                        {
                            outDeals.Add(deal);
                        }
                        else
                        {
                            long key = deal.PositionId > 0 ? deal.PositionId : deal.DealId;
                            if (!inDeals.TryGetValue(key, out var list))
                            {
                                list = new List<RawDealRecord>();
                                inDeals[key] = list;
                            }
                            list.Add(deal);
                        }
                    }
                }
                catch (Exception ex)
                {
                    result.Summary.Errors.Add(new CsvImportRowError
                    {
                        RowNumber = rowNumber,
                        RawLine = line,
                        ErrorMessage = ex.Message
                    });
                    result.Summary.FailedRowsCount++;
                }
            }

            // Match paired In/Out deals
            var matchedPairTrades = MatchDeals(inDeals, outDeals, targetAccountId);

            // Also handle orphaned In deals (open trades currently active)
            var openTrades = inDeals.Values
                .SelectMany(list => list)
                .Where(v => !v.WasMatched)
                .Select(v => CreateOpenTrade(v, targetAccountId))
                .ToList();

            result.Trades.AddRange(singleRowTrades);
            result.Trades.AddRange(matchedPairTrades);
            result.Trades.AddRange(openTrades);

            result.Summary.ValidTradesCount = result.Trades.Count;
            return result;
        }

        private static CsvParseResult ParseHtmlReport(string html, int targetAccountId, int tzOffsetHours)
        {
            var result = new CsvParseResult();
            try
            {
                // Match table rows in the HTML content
                var trMatches = Regex.Matches(html, @"<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                result.Summary.TotalRowsRead = trMatches.Count;

                var inDeals = new Dictionary<long, List<RawDealRecord>>();
                var outDeals = new List<RawDealRecord>();
                var headerMap = new Dictionary<string, int>();

                int rowNum = 0;
                foreach (Match tr in trMatches)
                {
                    rowNum++;
                    string trContent = tr.Groups[1].Value;
                    var cellMatches = Regex.Matches(trContent, @"<(?:td|th)[^>]*>(.*?)</(?:td|th)>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                    var cells = cellMatches.Cast<Match>().Select(m => CleanHtmlText(m.Groups[1].Value)).ToArray();

                    if (cells.Length < 4) continue;

                    if (cells.Any(c => c.Equals("deal", StringComparison.OrdinalIgnoreCase) || c.Equals("ticket", StringComparison.OrdinalIgnoreCase)))
                    {
                        headerMap = BuildHeaderIndexMap(cells);
                        continue;
                    }

                    if (headerMap.Count == 0) continue;

                    var deal = MapCellsToDeal(cells, headerMap, rowNum, tzOffsetHours, out string error);
                    if (deal == null)
                    {
                        if (!string.IsNullOrEmpty(error))
                        {
                            result.Summary.FailedRowsCount++;
                            result.Summary.Errors.Add(new CsvImportRowError { RowNumber = rowNum, RawLine = string.Join(" | ", cells), ErrorMessage = error });
                        }
                        continue;
                    }

                    if (deal.IsBalanceOperation)
                    {
                        result.Adjustments.Add(new CsvAccountAdjustment
                        {
                            DealId = deal.DealId,
                            TimeUtc = deal.TimeUtc,
                            Type = deal.Profit >= 0 ? "deposit" : "withdrawal",
                            Amount = Math.Abs(deal.Profit),
                            Comment = deal.Comment
                        });
                        result.Summary.AccountAdjustmentsCount++;
                    }
                    else if (deal.Direction == "in")
                    {
                        long key = deal.PositionId > 0 ? deal.PositionId : (deal.OrderId > 0 ? deal.OrderId : deal.DealId);
                        if (!inDeals.TryGetValue(key, out var list))
                        {
                            list = new List<RawDealRecord>();
                            inDeals[key] = list;
                        }
                        list.Add(deal);
                    }
                    else
                    {
                        outDeals.Add(deal);
                    }
                }

                var matched = MatchDeals(inDeals, outDeals, targetAccountId);
                var openTrades = inDeals.Values
                    .SelectMany(list => list)
                    .Where(v => !v.WasMatched)
                    .Select(v => CreateOpenTrade(v, targetAccountId))
                    .ToList();

                result.Trades.AddRange(matched);
                result.Trades.AddRange(openTrades);
                result.Summary.ValidTradesCount = result.Trades.Count;
            }
            catch (Exception ex)
            {
                result.Summary.Errors.Add(new CsvImportRowError
                {
                    RowNumber = 0,
                    RawLine = "HTML Document",
                    ErrorMessage = $"HTML Report parsing failed: {ex.Message}"
                });
            }
            return result;
        }

        private static List<Trade> MatchDeals(Dictionary<long, List<RawDealRecord>> inDeals, List<RawDealRecord> outDeals, int targetAccountId)
        {
            var trades = new List<Trade>();
            // Track aggregated entry state per position key so scale-ins & partial exits compute exact weighted averages and prorated entry commissions
            var entryState = new Dictionary<long, RawDealRecord>();
            foreach (var kv in inDeals)
            {
                var list = kv.Value;
                if (list == null || list.Count == 0) continue;
                decimal totalEntryVol = list.Sum(d => d.Volume);
                decimal weightedOpen = totalEntryVol > 0m
                    ? Math.Round(list.Sum(d => d.Volume * d.Price) / totalEntryVol, 5)
                    : list[0].Price;
                entryState[kv.Key] = new RawDealRecord
                {
                    DealId = list[0].DealId,
                    OrderId = list[0].OrderId,
                    PositionId = list[0].PositionId,
                    Symbol = list[0].Symbol,
                    OrderType = list[0].OrderType,
                    Direction = list[0].Direction,
                    Volume = totalEntryVol,
                    RemainingVolume = totalEntryVol,
                    Price = weightedOpen,
                    StopLoss = list.Select(d => d.StopLoss).FirstOrDefault(sl => sl.HasValue && sl.Value > 0m),
                    TakeProfit = list.Select(d => d.TakeProfit).FirstOrDefault(tp => tp.HasValue && tp.Value > 0m),
                    Commission = list.Sum(d => d.Commission),
                    Swap = list.Sum(d => d.Swap),
                    Fee = list.Sum(d => d.Fee),
                    TimeUtc = list.Min(d => d.TimeUtc),
                    Comment = list[0].Comment
                };
            }

            foreach (var outDeal in outDeals.OrderBy(d => d.TimeUtc).ThenBy(d => d.DealId))
            {
                long key = outDeal.PositionId > 0 ? outDeal.PositionId : (outDeal.OrderId > 0 ? outDeal.OrderId : outDeal.DealId);
                RawDealRecord inDeal = null;
                decimal entryCommission = 0m;
                decimal remainingVol = 0m;

                if (entryState.TryGetValue(key, out inDeal))
                {
                    if (inDeals.TryGetValue(key, out var rawInList))
                    {
                        foreach (var r in rawInList) r.WasMatched = true;
                    }

                    decimal ratio = inDeal.Volume > 0m ? Math.Min(1.0m, outDeal.Volume / inDeal.Volume) : 1.0m;
                    entryCommission = Math.Round(inDeal.Commission * ratio, 2);
                    inDeal.RemainingVolume = Math.Max(0m, inDeal.RemainingVolume - outDeal.Volume);
                    inDeal.AllocatedCommission += entryCommission;

                    if (inDeal.RemainingVolume <= 0.00001m)
                    {
                        // Allocate any penny rounding difference so exact inDeal.Commission is preserved without double-counting
                        decimal diff = inDeal.Commission - inDeal.AllocatedCommission;
                        entryCommission += diff;
                        inDeal.AllocatedCommission = inDeal.Commission;
                        inDeal.RemainingVolume = 0m;
                    }
                    remainingVol = inDeal.RemainingVolume;
                }

                DateTime openTime = inDeal != null ? inDeal.TimeUtc : outDeal.TimeUtc;
                decimal openPrice = inDeal != null ? inDeal.Price : (outDeal.OpenPrice > 0 ? outDeal.OpenPrice : outDeal.Price);
                decimal closePrice = outDeal.Price;
                decimal totalCommission = Math.Round(entryCommission + outDeal.Commission, 2);
                decimal grossProfit = outDeal.Profit;
                if (!outDeal.HasProfitValue && openPrice > 0m && closePrice > 0m)
                {
                    byte inferredType = inDeal != null
                        ? (byte)(inDeal.OrderType.Equals("buy", StringComparison.OrdinalIgnoreCase) ? 1 : 2)
                        : (byte)(outDeal.OrderType.Equals("sell", StringComparison.OrdinalIgnoreCase) ? 1 : 2);
                    var calc = InstrumentSpecificationService.Instance.CalculateRealizedPnL(
                        null, "MT5", outDeal.Symbol ?? inDeal?.Symbol, inferredType, outDeal.Volume, openPrice, closePrice);
                    if (calc.IsAvailable) grossProfit = calc.GrossProfit;
                }
                decimal netProfit = Math.Round(grossProfit + totalCommission + outDeal.Swap + outDeal.Fee, 2);
                byte tradeType = 1; // Default BUY
                if (inDeal != null)
                {
                    tradeType = (byte)(inDeal.OrderType.Equals("buy", StringComparison.OrdinalIgnoreCase) ? 1 : 2);
                }
                else if (outDeal.OrderType.Equals("sell", StringComparison.OrdinalIgnoreCase) || outDeal.Direction.Equals("out", StringComparison.OrdinalIgnoreCase))
                {
                    tradeType = (byte)(outDeal.OrderType.Equals("sell", StringComparison.OrdinalIgnoreCase) ? 1 : 2);
                }

                long ticket = outDeal.DealId > 0 ? outDeal.DealId : (outDeal.PositionId > 0 ? outDeal.PositionId : DateTime.UtcNow.Ticks);
                string symbol = !string.IsNullOrWhiteSpace(outDeal.Symbol) ? outDeal.Symbol : (inDeal != null ? inDeal.Symbol : "XAUUSD");
                long durationSec = (long)Math.Max(0, (outDeal.TimeUtc - openTime).TotalSeconds);
                string sessionTag = TradeReconciliationEngine.DetermineTradingSession(outDeal.TimeUtc);

                var trade = new Trade
                {
                    TicketId = ticket,
                    PositionTicket = outDeal.PositionId > 0 ? (long?)outDeal.PositionId : null,
                    TradingAccountId = targetAccountId,
                    Symbol = symbol.ToUpperInvariant().Trim(),
                    TradeType = tradeType,
                    Volume = outDeal.Volume > 0 ? outDeal.Volume : 0.01m,
                    EntryVolume = inDeal != null ? inDeal.Volume : outDeal.Volume,
                    ExitVolume = outDeal.Volume,
                    RemainingVolume = remainingVol,
                    TradeDurationSeconds = durationSec,
                    OpenPrice = openPrice,
                    ClosePrice = closePrice,
                    StopLoss = outDeal.StopLoss ?? (inDeal != null ? inDeal.StopLoss : null),
                    TakeProfit = outDeal.TakeProfit ?? (inDeal != null ? inDeal.TakeProfit : null),
                    OpenTime = openTime,
                    CloseTime = outDeal.TimeUtc,
                    Commission = totalCommission,
                    Swap = outDeal.Swap,
                    Fee = outDeal.Fee,
                    GrossProfit = grossProfit,
                    NetProfit = netProfit,
                    SetupStrategy = "MT5 CSV Import",
                    SessionName = sessionTag,
                    Notes = $"<!--MT5_DEAL:{{\"deal\":{outDeal.DealId},\"order\":{outDeal.OrderId},\"pos\":{outDeal.PositionId},\"src\":\"CSV\"}}-->\n{outDeal.Comment}".Trim(),
                    Source = "CSV",
                    Status = 1,
                    IsAggregated = false,
                    IsIncomplete = inDeal == null
                };

                // Compute R-Multiple using centralized RiskEngine
                trade.RMultiple = RiskEngine.CalculateRMultiple(trade.OpenPrice, trade.ClosePrice, trade.StopLoss, trade.TradeType);

                trades.Add(trade);
            }
            return trades;
        }

        private static Trade CreateTradeFromSingleRow(RawDealRecord d, int targetAccountId)
        {
            decimal totalComm = Math.Round(d.Commission, 2);
            byte tradeType = (byte)(d.OrderType.Equals("sell", StringComparison.OrdinalIgnoreCase) ? 2 : 1);
            decimal openPrice = d.OpenPrice > 0 ? d.OpenPrice : d.Price;
            decimal closePrice = d.ClosePrice > 0 ? d.ClosePrice : d.Price;
            decimal grossProfit = d.Profit;
            if (!d.HasProfitValue && openPrice > 0m && closePrice > 0m)
            {
                var calc = InstrumentSpecificationService.Instance.CalculateRealizedPnL(
                    null, "MT5", d.Symbol, tradeType, d.Volume, openPrice, closePrice);
                if (calc.IsAvailable) grossProfit = calc.GrossProfit;
            }
            decimal netProfit = d.NetProfit.HasValue ? d.NetProfit.Value : Math.Round(grossProfit + totalComm + d.Swap + d.Fee, 2);
            DateTime openTime = d.OpenTimeUtc ?? d.TimeUtc;
            DateTime closeTime = d.CloseTimeUtc ?? d.TimeUtc;
            long durationSec = (long)Math.Max(0, (closeTime - openTime).TotalSeconds);
            string sessionTag = TradeReconciliationEngine.DetermineTradingSession(closeTime);

            var trade = new Trade
            {
                TicketId = d.DealId > 0 ? (long?)d.DealId : null,
                PositionTicket = d.PositionId > 0 ? (long?)d.PositionId : null,
                TradingAccountId = targetAccountId,
                Symbol = !string.IsNullOrWhiteSpace(d.Symbol) ? d.Symbol.ToUpperInvariant().Trim() : "UNKNOWN",
                TradeType = tradeType,
                Volume = d.Volume > 0 ? d.Volume : 0.01m,
                EntryVolume = d.Volume,
                ExitVolume = d.Volume,
                RemainingVolume = 0m,
                TradeDurationSeconds = durationSec,
                OpenPrice = openPrice,
                ClosePrice = closePrice,
                StopLoss = d.StopLoss,
                TakeProfit = d.TakeProfit,
                OpenTime = openTime,
                CloseTime = closeTime,
                Commission = totalComm,
                Swap = d.Swap,
                Fee = d.Fee,
                GrossProfit = grossProfit,
                NetProfit = netProfit,
                SetupStrategy = "MT5 CSV Import",
                SessionName = sessionTag,
                Notes = $"<!--MT5_DEAL:{{\"deal\":{d.DealId},\"order\":{d.OrderId},\"pos\":{d.PositionId},\"src\":\"CSV\"}}-->\n{d.Comment}".Trim(),
                Source = "CSV",
                Status = 1,
                IsAggregated = false,
                IsIncomplete = false
            };

            trade.RMultiple = RiskEngine.CalculateRMultiple(trade.OpenPrice, trade.ClosePrice, trade.StopLoss, trade.TradeType);

            return trade;
        }

        private static Trade CreateOpenTrade(RawDealRecord d, int targetAccountId)
        {
            byte tradeType = (byte)(d.OrderType.Equals("sell", StringComparison.OrdinalIgnoreCase) ? 2 : 1);
            return new Trade
            {
                TicketId = d.DealId > 0 ? (long?)d.DealId : null,
                PositionTicket = d.PositionId > 0 ? (long?)d.PositionId : null,
                TradingAccountId = targetAccountId,
                Symbol = !string.IsNullOrWhiteSpace(d.Symbol) ? d.Symbol.ToUpperInvariant().Trim() : "UNKNOWN",
                TradeType = tradeType,
                Volume = d.Volume > 0 ? d.Volume : 0.01m,
                EntryVolume = d.Volume > 0 ? d.Volume : 0.01m,
                RemainingVolume = d.Volume > 0 ? d.Volume : 0.01m,
                OpenPrice = d.Price,
                ClosePrice = null,
                StopLoss = d.StopLoss,
                TakeProfit = d.TakeProfit,
                OpenTime = d.TimeUtc,
                CloseTime = null,
                Commission = d.Commission,
                Swap = d.Swap,
                Fee = d.Fee,
                GrossProfit = 0,
                NetProfit = 0,
                SetupStrategy = "MT5 Open Position Import",
                SessionName = TradeReconciliationEngine.DetermineTradingSession(d.TimeUtc),
                Notes = $"<!--MT5_DEAL:{{\"deal\":{d.DealId},\"order\":{d.OrderId},\"pos\":{d.PositionId},\"status\":\"OPEN\"}}-->\n{d.Comment}".Trim(),
                Source = "CSV",
                Status = 1,
                IsAggregated = false,
                IsIncomplete = true
            };
        }

        private static RawDealRecord MapCellsToDeal(string[] cells, Dictionary<string, int> map, int rowNum, int tzOffsetHours, out string error)
        {
            error = null;
            string joined = string.Join(" ", cells).ToLowerInvariant();

            // Detect balance adjustment operation
            if (joined.Contains("balance") || joined.Contains("deposit") || joined.Contains("withdrawal") || joined.Contains("credit"))
            {
                decimal profitVal = ExtractDecimal(GetMappedCell(cells, map, "profit") ?? cells.LastOrDefault());
                DateTime timeVal = ParseDate(GetMappedCell(cells, map, "time") ?? cells.FirstOrDefault(), tzOffsetHours);
                long idVal = ExtractLong(GetMappedCell(cells, map, "deal") ?? cells.FirstOrDefault());

                return new RawDealRecord
                {
                    DealId = idVal,
                    IsBalanceOperation = true,
                    TimeUtc = timeVal,
                    Profit = profitVal,
                    Comment = GetMappedCell(cells, map, "comment") ?? "Account Balance Operation"
                };
            }

            // Extract values via synonym mapping
            string symbol = GetMappedCell(cells, map, "symbol");
            string timeStr = GetMappedCell(cells, map, "time");
            string openTimeStr = GetMappedCell(cells, map, "opentime");
            string closeTimeStr = GetMappedCell(cells, map, "closetime");
            string typeStr = GetMappedCell(cells, map, "type") ?? "";
            string dirStr = GetMappedCell(cells, map, "direction") ?? "";
            string volStr = GetMappedCell(cells, map, "volume");
            string priceStr = GetMappedCell(cells, map, "price");
            string openPriceStr = GetMappedCell(cells, map, "openprice");
            string closePriceStr = GetMappedCell(cells, map, "closeprice");
            string profitStr = GetMappedCell(cells, map, "profit");
            string commStr = GetMappedCell(cells, map, "commission");
            string swapStr = GetMappedCell(cells, map, "swap");
            string feeStr = GetMappedCell(cells, map, "fee");
            string slStr = GetMappedCell(cells, map, "stoploss");
            string tpStr = GetMappedCell(cells, map, "takeprofit");
            string dealIdStr = GetMappedCell(cells, map, "deal");
            string orderIdStr = GetMappedCell(cells, map, "order");
            string posIdStr = GetMappedCell(cells, map, "position");
            string comment = GetMappedCell(cells, map, "comment") ?? "";

            // If header mapping couldn't resolve symbol or volume, attempt standard index fallbacks
            if (string.IsNullOrWhiteSpace(symbol) || string.IsNullOrWhiteSpace(volStr))
            {
                if (cells.Length >= 6 && (cells[0].Contains(".") || cells[0].Contains("-") || cells[0].Contains(":")))
                {
                    timeStr = cells[0];
                    dealIdStr = cells[1];
                    symbol = cells[2];
                    typeStr = cells[3];
                    dirStr = cells.Length > 4 ? cells[4] : "";
                    volStr = cells.Length > 5 ? cells[5] : "";
                    priceStr = cells.Length > 6 ? cells[6] : "";
                    orderIdStr = cells.Length > 7 ? cells[7] : "";
                    commStr = cells.Length > 8 ? cells[8] : "";
                    feeStr = cells.Length > 9 ? cells[9] : "";
                    swapStr = cells.Length > 10 ? cells[10] : "";
                    profitStr = cells.Length > 11 ? cells[11] : "";
                    comment = cells.Length > 12 ? cells[12] : "";
                }
                else if (cells.Length >= 6)
                {
                    dealIdStr = cells[0];
                    timeStr = cells[1];
                    orderIdStr = cells[2];
                    symbol = cells[3];
                    typeStr = cells[4];
                    dirStr = cells.Length > 5 ? cells[5] : "";
                    volStr = cells.Length > 6 ? cells[6] : "";
                    priceStr = cells.Length > 7 ? cells[7] : "";
                    commStr = cells.Length > 8 ? cells[8] : "";
                    swapStr = cells.Length > 9 ? cells[9] : "";
                    profitStr = cells.Length > 10 ? cells[10] : "";
                }
            }

            if (string.IsNullOrWhiteSpace(symbol))
            {
                error = $"Row {rowNum}: Financial symbol is missing or could not be identified.";
                return null;
            }

            decimal volume = ExtractDecimal(volStr);
            if (volume <= 0)
            {
                error = $"Row {rowNum}: Volume/Lot size must be greater than zero (found: '{volStr}').";
                return null;
            }

            decimal price = ExtractDecimal(priceStr);
            decimal openPrice = ExtractDecimal(openPriceStr);
            decimal closePrice = ExtractDecimal(closePriceStr);

            if (price <= 0 && openPrice <= 0 && closePrice <= 0)
            {
                error = $"Row {rowNum}: Execution price is missing or invalid.";
                return null;
            }
            if (openPrice < 0 || closePrice < 0 || price < 0)
            {
                error = $"Row {rowNum}: Execution price cannot be negative.";
                return null;
            }

            string primaryTimeStr = !string.IsNullOrWhiteSpace(timeStr) ? timeStr : (!string.IsNullOrWhiteSpace(closeTimeStr) ? closeTimeStr : openTimeStr);
            if (!TryParseDate(primaryTimeStr, tzOffsetHours, out DateTime timeUtc))
            {
                error = $"Row {rowNum}: Execution timestamp is missing or invalid ('{primaryTimeStr}').";
                return null;
            }

            DateTime? openTimeUtc = null;
            if (!string.IsNullOrWhiteSpace(openTimeStr))
            {
                if (!TryParseDate(openTimeStr, tzOffsetHours, out DateTime parsedOpen))
                {
                    error = $"Row {rowNum}: Open timestamp is invalid ('{openTimeStr}').";
                    return null;
                }
                openTimeUtc = parsedOpen;
            }

            DateTime? closeTimeUtc = null;
            if (!string.IsNullOrWhiteSpace(closeTimeStr))
            {
                if (!TryParseDate(closeTimeStr, tzOffsetHours, out DateTime parsedClose))
                {
                    error = $"Row {rowNum}: Close timestamp is invalid ('{closeTimeStr}').";
                    return null;
                }
                closeTimeUtc = parsedClose;
            }

            if (openTimeUtc.HasValue && closeTimeUtc.HasValue && closeTimeUtc.Value < openTimeUtc.Value)
            {
                error = $"Row {rowNum}: Close time ({closeTimeUtc.Value:u}) cannot precede Open time ({openTimeUtc.Value:u}).";
                return null;
            }

            bool isSingleRow = (openPrice > 0 && closePrice > 0) || (openTimeUtc.HasValue && closeTimeUtc.HasValue);

            long dealId = ExtractLong(dealIdStr);
            long orderId = ExtractLong(orderIdStr);
            long posId = ExtractLong(posIdStr);
            if (posId == 0) posId = orderId > 0 ? orderId : dealId;

            return new RawDealRecord
            {
                DealId = dealId,
                OrderId = orderId,
                PositionId = posId,
                Symbol = symbol,
                OrderType = typeStr.ToLowerInvariant(),
                Direction = dirStr.ToLowerInvariant(),
                Volume = volume,
                Price = price > 0 ? price : (closePrice > 0 ? closePrice : openPrice),
                OpenPrice = openPrice,
                ClosePrice = closePrice,
                StopLoss = ExtractNullableDecimal(slStr),
                TakeProfit = ExtractNullableDecimal(tpStr),
                Commission = ExtractDecimal(commStr),
                Swap = ExtractDecimal(swapStr),
                Fee = ExtractDecimal(feeStr),
                Profit = ExtractDecimal(profitStr),
                HasProfitValue = !string.IsNullOrWhiteSpace(profitStr),
                TimeUtc = timeUtc,
                OpenTimeUtc = openTimeUtc,
                CloseTimeUtc = closeTimeUtc,
                Comment = comment,
                IsSingleRowTrade = isSingleRow
            };
        }

        private static char DetectDelimiter(IEnumerable<string> lines)
        {
            int tabs = 0, semis = 0, commas = 0;
            foreach (var l in lines)
            {
                tabs += l.Count(c => c == '\t');
                semis += l.Count(c => c == ';');
                commas += l.Count(c => c == ',');
            }
            if (tabs >= semis && tabs >= commas && tabs > 0) return '\t';
            if (semis > commas && semis > 0) return ';';
            return ',';
        }

        private static string[] SplitRow(string row, char delimiter)
        {
            if (string.IsNullOrEmpty(row)) return new string[0];
            var result = new List<string>();
            bool inQuotes = false;
            var sb = new StringBuilder();

            for (int i = 0; i < row.Length; i++)
            {
                char c = row[i];
                if (c == '\"')
                {
                    inQuotes = !inQuotes;
                }
                else if (c == delimiter && !inQuotes)
                {
                    result.Add(sb.ToString().Trim().Trim('\"'));
                    sb.Clear();
                }
                else
                {
                    sb.Append(c);
                }
            }
            result.Add(sb.ToString().Trim().Trim('\"'));
            return result.ToArray();
        }

        private static Dictionary<string, int> BuildHeaderIndexMap(string[] headers)
        {
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < headers.Length; i++)
            {
                string h = headers[i].Trim().ToLowerInvariant().Replace(" ", "").Replace("_", "").Replace("-", "").Replace("/", "");
                if (string.IsNullOrEmpty(h)) continue;

                if (MatchesAny(h, "deal", "ticket", "orderid", "id", "ticketid", "dealid", "#")) map["deal"] = i;
                else if (MatchesAny(h, "order", "orderticket")) map["order"] = i;
                else if (MatchesAny(h, "position", "positionid", "pos")) map["position"] = i;
                else if (MatchesAny(h, "opentime", "entrytime", "timeopen", "dateopen")) map["opentime"] = i;
                else if (MatchesAny(h, "closetime", "exittime", "timeclose", "dateclose")) map["closetime"] = i;
                else if (MatchesAny(h, "time", "date", "timestamp", "datetime")) map["time"] = i;
                else if (MatchesAny(h, "symbol", "item", "instrument", "pair", "currency", "asset")) map["symbol"] = i;
                else if (MatchesAny(h, "direction", "side", "dir")) map["direction"] = i;
                else if (MatchesAny(h, "type", "action", "cmd")) map["type"] = i;
                else if (MatchesAny(h, "volume", "lots", "size", "qty", "amount")) map["volume"] = i;
                else if (MatchesAny(h, "openprice", "inprice", "entryprice", "priceopen")) map["openprice"] = i;
                else if (MatchesAny(h, "closeprice", "outprice", "exitprice", "priceclose")) map["closeprice"] = i;
                else if (MatchesAny(h, "price", "rate", "execprice")) map["price"] = i;
                else if (MatchesAny(h, "sl", "stoploss", "s/l", "s.l.")) map["stoploss"] = i;
                else if (MatchesAny(h, "tp", "takeprofit", "t/p", "t.p.")) map["takeprofit"] = i;
                else if (MatchesAny(h, "comment", "notes", "memo")) map["comment"] = i;
                else if (h == "comm" || MatchesAny(h, "commission", "taxes")) map["commission"] = i;
                else if (MatchesAny(h, "swap", "rollover", "financing", "interest")) map["swap"] = i;
                else if (MatchesAny(h, "fee", "fees")) map["fee"] = i;
                else if (MatchesAny(h, "profit", "netprofit", "pnl", "grossprofit", "closedpl")) map["profit"] = i;
            }
            return map;
        }

        private static bool MatchesAny(string header, params string[] synonyms)
        {
            return synonyms.Any(s => header.Equals(s, StringComparison.OrdinalIgnoreCase) || header.Contains(s));
        }

        private static string GetMappedCell(string[] cells, Dictionary<string, int> map, string key)
        {
            if (map.TryGetValue(key, out int idx) && idx >= 0 && idx < cells.Length)
            {
                return cells[idx].Trim();
            }
            return null;
        }

        public static decimal ExtractDecimal(string val)
        {
            if (string.IsNullOrWhiteSpace(val)) return 0m;
            string clean = val.Trim().Replace("$", "").Replace("€", "").Replace("£", "").Replace("US$", "").Replace(" ", "").Replace("\u00A0", "");
            if (clean.StartsWith("(") && clean.EndsWith(")"))
            {
                clean = "-" + clean.Substring(1, clean.Length - 2);
            }
            if (clean.EndsWith("-"))
            {
                clean = "-" + clean.Substring(0, clean.Length - 1);
            }

            // Standard decimal dot
            if (decimal.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal res))
            {
                return res;
            }

            // European decimal comma (e.g. 1.234,56 or 1234,56)
            if (clean.Contains(",") && !clean.Contains("."))
            {
                clean = clean.Replace(',', '.');
                if (decimal.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out res))
                {
                    return res;
                }
            }

            return 0m;
        }

        public static decimal? ExtractNullableDecimal(string val)
        {
            if (string.IsNullOrWhiteSpace(val) || val == "--" || val == "-" || val == "0" || val == "0.0") return null;
            decimal d = ExtractDecimal(val);
            return d > 0 ? (decimal?)d : null;
        }

        public static long ExtractLong(string val)
        {
            if (string.IsNullOrWhiteSpace(val)) return 0;
            string clean = Regex.Replace(val, @"[^\d]", "");
            if (long.TryParse(clean, out long res)) return res;
            return 0;
        }

        public static bool TryParseDate(string val, int tzOffsetHours, out DateTime parsedUtc)
        {
            parsedUtc = DateTime.MinValue;
            if (string.IsNullOrWhiteSpace(val)) return false;
            string clean = val.Trim().Replace("/", "-").Replace(".", "-");

            foreach (var fmt in DateFormats)
            {
                if (DateTime.TryParseExact(clean, fmt, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
                {
                    parsedUtc = DateTime.SpecifyKind(dt.AddHours(-tzOffsetHours), DateTimeKind.Utc);
                    return parsedUtc >= new DateTime(2000, 1, 1);
                }
            }

            if (DateTime.TryParse(clean, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsed))
            {
                parsedUtc = DateTime.SpecifyKind(parsed.AddHours(-tzOffsetHours), DateTimeKind.Utc);
                return parsedUtc >= new DateTime(2000, 1, 1);
            }

            return false;
        }

        public static DateTime ParseDate(string val, int tzOffsetHours = 0)
        {
            return TryParseDate(val, tzOffsetHours, out DateTime parsed) ? parsed : DateTime.UtcNow;
        }

        private static string CleanHtmlText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            string noTags = Regex.Replace(raw, @"<[^>]*>", " ");
            return System.Net.WebUtility.HtmlDecode(noTags).Trim();
        }

        private class RawDealRecord
        {
            public long DealId { get; set; }
            public long OrderId { get; set; }
            public long PositionId { get; set; }
            public string Symbol { get; set; }
            public string OrderType { get; set; }
            public string Direction { get; set; }
            public decimal Volume { get; set; }
            public decimal Price { get; set; }
            public decimal OpenPrice { get; set; }
            public decimal ClosePrice { get; set; }
            public decimal? StopLoss { get; set; }
            public decimal? TakeProfit { get; set; }
            public decimal Commission { get; set; }
            public decimal Swap { get; set; }
            public decimal Fee { get; set; }
            public decimal Profit { get; set; }
            public bool HasProfitValue { get; set; }
            public decimal? NetProfit { get; set; }
            public DateTime TimeUtc { get; set; }
            public DateTime? OpenTimeUtc { get; set; }
            public DateTime? CloseTimeUtc { get; set; }
            public string Comment { get; set; }
            public bool IsBalanceOperation { get; set; }
            public bool IsSingleRowTrade { get; set; }
            public bool WasMatched { get; set; }
            public decimal RemainingVolume { get; set; }
            public decimal AllocatedCommission { get; set; }
        }
    }
}
