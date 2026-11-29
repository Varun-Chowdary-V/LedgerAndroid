namespace LedgerAndroid.Src.Services;

using ClosedXML.Excel;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;
using System.Globalization;
using System.Text.Json;

public sealed class WorkbookParser : IWorkbookParser
{
    public async Task<Workbook> ParseAsync(Stream workbookStream, CancellationToken ct = default)
    {
        Logger.Info("Starting workbook parse");

        return await Task.Run(() =>
        {
            var result = new Workbook
            {
                LoadedAt = DateTime.UtcNow,
                IsValid = false
            };

            try
            {
                using var workbook = new XLWorkbook(workbookStream);

                // Parse & merge all matching worksheets (Sale*, Return*, Amindment*/Amendment*)
                var sales = ParseAndMergeMatchingSheets(
                    workbook,
                    Constants.IsSalesSheetName,
                    "Sale*",
                    s => ParseSingleSalesSheet(s, isHistory: false, ct),
                    list => new Workbook { Sales = list, SalesHistory = new List<Sale>(), Returns = new List<Return>(), Amendments = new List<Amendment>(), IsValid = true },
                    wb => wb.Sales,
                    ct);
                var returns = ParseAndMergeMatchingSheets(
                    workbook,
                    Constants.IsReturnSheetName,
                    "Return*",
                    s => ParseSingleReturnsSheet(s, ct),
                    list => new Workbook { Sales = new List<Sale>(), SalesHistory = new List<Sale>(), Returns = list, Amendments = new List<Amendment>(), IsValid = true },
                    wb => wb.Returns,
                    ct);
                var amendments = ParseAndMergeMatchingSheets(
                    workbook,
                    Constants.IsAmendmentSheetName,
                    "Amindment*/Amendment*",
                    s => ParseSingleAmendmentsSheet(s, ct),
                    list => new Workbook { Sales = new List<Sale>(), SalesHistory = new List<Sale>(), Returns = new List<Return>(), Amendments = list, IsValid = true },
                    wb => wb.Amendments,
                    ct);

                // Flag duplicate bill numbers
                FlagDuplicateBills(sales);

                result.Sales = sales;
                result.SalesHistory = new List<Sale>();
                result.Returns = returns;
                result.Amendments = amendments;
                result.IsValid = true;

                Logger.Info($"Workbook parsed: {sales.Count} sales, {returns.Count} returns, {amendments.Count} amendments");
            }
            catch (Exception ex)
            {
                Logger.Error("Workbook parse failed", ex);
                result.IsValid = false;
                result.ValidationError = ex.Message;
            }

            return result;
        }, ct);
    }

    private static List<T> ParseAndMergeMatchingSheets<T>(
        XLWorkbook workbook,
        Func<string, bool> namePredicate,
        string patternLabel,
        Func<IXLWorksheet, List<T>> parseSingle,
        Func<List<T>, Workbook> wrapWorkbook,
        Func<Workbook, List<T>> unwrapList,
        CancellationToken ct)
    {
        var sheets = workbook.Worksheets.Where(ws => namePredicate(ws.Name)).ToList();
        if (sheets.Count == 0)
        {
            Logger.Warning($"No sheet matching '{patternLabel}' found");
            return new List<T>();
        }

        if (sheets.Count == 1)
            return parseSingle(sheets[0]);

        var merged = wrapWorkbook(parseSingle(sheets[0]));
        for (int i = 1; i < sheets.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var next = wrapWorkbook(parseSingle(sheets[i]));
            merged = WorkbookMergeHelper.MergeWorkbooks(merged, next, deduplicate: false).MergedWorkbook;
        }

        var result = unwrapList(merged);
        Logger.Info($"Merged {sheets.Count} {patternLabel} sheets ({string.Join(", ", sheets.Select(s => $"'{s.Name}'"))}): {result.Count} rows");
        return result;
    }

    private sealed class HeaderCell
    {
        public required int Column { get; init; }
        public required string Upper { get; init; }
        public required string Compact { get; init; }
    }

    private static List<HeaderCell> ReadHeaderRow(IXLWorksheet sheet, int row)
    {
        var rowObj = sheet.Row(row);
        var lastCell = rowObj.LastCellUsed();
        var headers = new List<HeaderCell>();
        if (lastCell == null)
            return headers;

        int maxCol = Math.Max(lastCell.Address.ColumnNumber, 19);
        for (int c = 1; c <= maxCol; c++)
        {
            var raw = sheet.Cell(row, c).GetString();
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            var upper = raw.Trim().ToUpperInvariant();
            var compact = new string(upper.Where(char.IsLetterOrDigit).ToArray());
            headers.Add(new HeaderCell
            {
                Column = c,
                Upper = upper,
                Compact = compact
            });
        }
        return headers;
    }

    private static int FindHeaderRow(IXLWorksheet sheet, params string[] expectedTokens)
    {
        var lastRow = sheet.LastRowUsed();
        if (lastRow == null)
            return 1;

        int maxScan = Math.Min(5, lastRow.RowNumber());
        for (int r = 1; r <= maxScan; r++)
        {
            var headers = ReadHeaderRow(sheet, r);
            int matches = headers.Count(h => expectedTokens.Any(tok => h.Compact.Contains(tok, StringComparison.Ordinal)));
            if (matches >= 2)
                return r;
        }
        return 1;
    }

    private static int FindCol(IReadOnlyList<HeaderCell> headers, int fallbackCol, params Func<HeaderCell, bool>[] matchers)
    {
        foreach (var matcher in matchers)
        {
            var hit = headers.FirstOrDefault(matcher);
            if (hit != null)
                return hit.Column;
        }
        return fallbackCol;
    }

    private static bool IsSalespersonIdHeader(HeaderCell h) =>
        h.Upper == "ID" ||
        h.Upper.Contains("SALESPERSON ID") ||
        h.Upper.Contains("SALESMAN ID") ||
        h.Upper.Contains("SP ID") ||
        h.Upper.Contains("SMN ID") ||
        (h.Upper.Contains("ID") &&
         (h.Compact.Contains("SALESPERSON") || h.Compact.Contains("SALESMAN") || h.Compact.Contains("EMP") || h.Compact.Contains("SPID") || h.Compact.Contains("SMN")));

    private static XLCellValue GetCellValue(IXLWorksheet sheet, int row, int col) =>
        col > 0 ? sheet.Cell(row, col).Value : Blank.Value;

    private static string GetCellString(IXLWorksheet sheet, int row, int col) =>
        col > 0 ? sheet.Cell(row, col).GetString() : string.Empty;

    private sealed class SalesColumnMap
    {
        public int HeaderRow { get; init; } = 1;
        public int DataStartRow => HeaderRow + 1;
        public int MonthCol { get; init; } = 1;
        public int SalespersonNameCol { get; init; } = 2;
        public int SalespersonIdCol { get; init; } = 3; // 0 if not present
        public int BillDateCol { get; init; } = 4;
        public int BillRefNoCol { get; init; } = 5;
        public int PartyNameCol { get; init; } = 6;
        public int NetSalesCol { get; init; } = 7;
        public int CrAdjCol { get; init; } = 8;
        public int DeliveryStatusCol { get; init; } = 9;
        public int GrnRequiredCol { get; init; } = 10;
        public int GrnNumberCol { get; init; } = 11;
        public int GrnDateCol { get; init; } = 12;
        public int GrnAmountCol { get; init; } = 13;
        public int PoNumberCol { get; init; } = 14;
        public int PaymentDateCol { get; init; } = 15;
        public int PaymentAmountCol { get; init; } = 16;
        public int DamageCol { get; init; } = 17;
        public int RemarksCol { get; init; } = 18;

        public static SalesColumnMap Detect(IXLWorksheet sheet)
        {
            var headerRow = FindHeaderRow(sheet, "MONTH", "SALESPERSON", "BILL", "PARTY", "NETSALES");
            var headers = ReadHeaderRow(sheet, headerRow);
            var spIdCol = FindCol(headers, 0, IsSalespersonIdHeader);
            int offset = spIdCol > 0 ? 0 : -1;

            return new SalesColumnMap
            {
                HeaderRow = headerRow,
                MonthCol = FindCol(headers, 1, h => h.Compact.Contains("MONTH")),
                SalespersonNameCol = FindCol(headers, 2, h => !IsSalespersonIdHeader(h) && (h.Compact.Contains("SALESPERSON") || h.Compact.Contains("SALESMAN"))),
                SalespersonIdCol = spIdCol,
                BillDateCol = FindCol(headers, 4 + offset, h => h.Compact.Contains("BILLDATE"), h => h.Upper.Contains("DATE") && !h.Upper.Contains("GRN") && !h.Upper.Contains("PAY")),
                BillRefNoCol = FindCol(headers, 5 + offset, h => h.Compact.Contains("BILLREF"), h => h.Compact.Contains("REFNO"), h => h.Compact.Contains("BILLNO"), h => h.Compact.Contains("INVOICE")),
                PartyNameCol = FindCol(headers, 6 + offset, h => h.Compact.Contains("PARTYNAME"), h => h.Upper.Contains("PARTY") && !h.Compact.Contains("PARTYID") && !h.Compact.Contains("GROUP"), h => h.Upper.Contains("CUSTOMER")),
                NetSalesCol = FindCol(headers, 7 + offset, h => h.Compact.Contains("NETSALES"), h => h.Compact.Contains("NETAMOUNT")),
                CrAdjCol = FindCol(headers, 8 + offset, h => h.Compact.Contains("CRADJ"), h => h.Compact.Contains("CREDITADJ")),
                DeliveryStatusCol = FindCol(headers, 9 + offset, h => h.Upper.Contains("DELIVER")),
                GrnRequiredCol = FindCol(headers, 10 + offset, h => h.Compact.Contains("GRNREQ"), h => h.Compact.Contains("REQUIREMENT")),
                GrnNumberCol = FindCol(headers, 11 + offset, h => h.Compact.Contains("GRNNUMBER"), h => h.Compact.Contains("GRNNO")),
                GrnDateCol = FindCol(headers, 12 + offset, h => h.Compact.Contains("GRNDATE")),
                GrnAmountCol = FindCol(headers, 13 + offset, h => h.Compact.Contains("GRNAMOUNT"), h => h.Compact.Contains("GRNAMT")),
                PoNumberCol = FindCol(headers, 14 + offset, h => h.Compact.Contains("PONUMBER"), h => h.Compact.Contains("PONO")),
                PaymentDateCol = FindCol(headers, 15 + offset, h => h.Compact.Contains("PAYMENTDATE"), h => h.Compact.Contains("PAYDATE")),
                PaymentAmountCol = FindCol(headers, 16 + offset, h => h.Compact.Contains("PAYMENTAMOUNT"), h => h.Compact.Contains("PAYMENTAMT"), h => h.Upper == "AMOUNT" || h.Upper == "AMT", h => h.Upper.Contains("AMOUNT") && !h.Upper.Contains("GRN") && !h.Upper.Contains("NET")),
                DamageCol = FindCol(headers, 17 + offset, h => h.Upper.Contains("DAMAGE"), h => h.Upper.Contains("DMG")),
                RemarksCol = FindCol(headers, 18 + offset, h => h.Upper.Contains("REMARK"))
            };
        }
    }

    private sealed class ReturnColumnMap
    {
        public int HeaderRow { get; init; } = 1;
        public int DataStartRow => HeaderRow + 1;
        public int MonthCol { get; init; } = SheetColumns.ReturnMonth + 1;
        public int SalespersonNameCol { get; init; } = SheetColumns.ReturnSalespersonName + 1;
        public int SalespersonIdCol { get; init; } = SheetColumns.ReturnSalespersonId + 1; // 0 if not present
        public int BillDateCol { get; init; } = SheetColumns.ReturnBillDate + 1;
        public int BillRefNoCol { get; init; } = SheetColumns.ReturnBillRefNo + 1;
        public int PartyNameCol { get; init; } = SheetColumns.ReturnPartyName + 1;
        public int NetSalesCol { get; init; } = SheetColumns.ReturnNetSales + 1;
        public int ReasonCol { get; init; } = SheetColumns.ReturnReason + 1;

        public static ReturnColumnMap Detect(IXLWorksheet sheet)
        {
            var headerRow = FindHeaderRow(sheet, "MONTH", "SALESPERSON", "BILL", "PARTY", "REASON");
            var headers = ReadHeaderRow(sheet, headerRow);
            var spIdCol = FindCol(headers, 0, IsSalespersonIdHeader);
            int offset = spIdCol > 0 ? 0 : -1;

            return new ReturnColumnMap
            {
                HeaderRow = headerRow,
                MonthCol = FindCol(headers, 1, h => h.Compact.Contains("MONTH")),
                SalespersonNameCol = FindCol(headers, 2, h => !IsSalespersonIdHeader(h) && (h.Compact.Contains("SALESPERSON") || h.Compact.Contains("SALESMAN"))),
                SalespersonIdCol = spIdCol,
                BillDateCol = FindCol(headers, 4 + offset, h => h.Compact.Contains("BILLDATE"), h => h.Compact.Contains("RETURNDATE"), h => h.Upper.Contains("DATE")),
                BillRefNoCol = FindCol(headers, 5 + offset, h => h.Compact.Contains("BILLREF"), h => h.Compact.Contains("REFNO"), h => h.Compact.Contains("BILLNO")),
                PartyNameCol = FindCol(headers, 6 + offset, h => h.Compact.Contains("PARTYNAME"), h => h.Upper.Contains("PARTY") && !h.Compact.Contains("PARTYID"), h => h.Upper.Contains("CUSTOMER")),
                NetSalesCol = FindCol(headers, 7 + offset, h => h.Compact.Contains("NETSALES"), h => h.Compact.Contains("NETAMOUNT"), h => h.Upper.Contains("AMOUNT")),
                ReasonCol = FindCol(headers, 8 + offset, h => h.Upper.Contains("REASON"), h => h.Upper.Contains("REMARK"))
            };
        }
    }

    private sealed class AmendmentColumnMap
    {
        public int HeaderRow { get; init; } = 2;
        public int DataStartRow => HeaderRow + 1;
        public int BillDateCol { get; init; } = SheetColumns.AmendmentBillDate + 1;
        public int BillRefNoCol { get; init; } = SheetColumns.AmendmentBillRefNo + 1;
        public int PartyNameCol { get; init; } = SheetColumns.AmendmentPartyName + 1;
        public int NetSalesCol { get; init; } = SheetColumns.AmendmentNetSales + 1;
        public int AmendmentCol { get; init; } = SheetColumns.AmendmentText + 1;

        public static AmendmentColumnMap Detect(IXLWorksheet sheet)
        {
            var headerRow = FindHeaderRow(sheet, "BILLDATE", "BILLREF", "PARTY", "NETSALES", "AMIND", "AMEND");
            var headers = ReadHeaderRow(sheet, headerRow);

            return new AmendmentColumnMap
            {
                HeaderRow = headerRow,
                BillDateCol = FindCol(headers, SheetColumns.AmendmentBillDate + 1, h => h.Compact.Contains("BILLDATE"), h => h.Upper.Contains("DATE")),
                BillRefNoCol = FindCol(headers, SheetColumns.AmendmentBillRefNo + 1, h => h.Compact.Contains("BILLREF"), h => h.Compact.Contains("REFNO"), h => h.Compact.Contains("BILLNO")),
                PartyNameCol = FindCol(headers, SheetColumns.AmendmentPartyName + 1, h => h.Compact.Contains("PARTYNAME"), h => h.Upper.Contains("PARTY") && !h.Compact.Contains("PARTYID"), h => h.Upper.Contains("CUSTOMER")),
                NetSalesCol = FindCol(headers, SheetColumns.AmendmentNetSales + 1, h => h.Compact.Contains("NETSALES"), h => h.Compact.Contains("NETAMOUNT"), h => h.Upper.Contains("AMOUNT")),
                AmendmentCol = FindCol(headers, SheetColumns.AmendmentText + 1, h => h.Upper.Contains("AMIND"), h => h.Upper.Contains("AMEND"))
            };
        }
    }

    private List<Sale> ParseSingleSalesSheet(IXLWorksheet sheet, bool isHistory, CancellationToken ct)
    {
        var sheetName = sheet.Name;

        // CRITICAL: Use LastRowUsed() to skip blank formatted rows
        var lastRow = sheet.LastRowUsed();
        if (lastRow == null)
        {
            Logger.Warning($"Sheet '{sheetName}' has no data rows");
            return new List<Sale>();
        }

        var rowCount = lastRow.RowNumber();
        Logger.Info($"Sheet '{sheetName}': reading {rowCount} rows (last used row)");

        var colMap = SalesColumnMap.Detect(sheet);
        var list = new List<Sale>(rowCount > 0 ? rowCount - 1 : 0);

        for (int row = colMap.DataStartRow; row <= rowCount; row++)
        {
            ct.ThrowIfCancellationRequested();

            var sale = ParseSaleRow(sheet, row, colMap, isHistory);
            if (sale != null)
                list.Add(sale);
        }

        return list;
    }

    private Sale? ParseSaleRow(IXLWorksheet sheet, int row, SalesColumnMap cols, bool isHistory)
    {
        try
        {
            var month = GetCellString(sheet, row, cols.MonthCol);
            var salespersonRaw = GetCellString(sheet, row, cols.SalespersonNameCol);
            var rawSpId = GetCellString(sheet, row, cols.SalespersonIdCol).Trim();
            var salespersonId = IdGenerator.NormalizeSalespersonId(rawSpId);

            if (string.IsNullOrWhiteSpace(salespersonId))
            {
                salespersonId = IdGenerator.ExtractSalespersonId(salespersonRaw);
            }

            var billDateObj = GetCellValue(sheet, row, cols.BillDateCol);
            var billRefNo = GetCellString(sheet, row, cols.BillRefNoCol);
            var partyNameRaw = GetCellString(sheet, row, cols.PartyNameCol);
            var netSalesObj = GetCellValue(sheet, row, cols.NetSalesCol);
            var crAdjObj = GetCellValue(sheet, row, cols.CrAdjCol);
            var deliveryStatusRaw = GetCellString(sheet, row, cols.DeliveryStatusCol);
            var grnRequiredRaw = GetCellString(sheet, row, cols.GrnRequiredCol);
            var grnNumber = GetCellString(sheet, row, cols.GrnNumberCol);
            var grnDateObj = GetCellValue(sheet, row, cols.GrnDateCol);
            var grnAmountObj = GetCellValue(sheet, row, cols.GrnAmountCol);
            var poNumber = GetCellString(sheet, row, cols.PoNumberCol);
            var paymentDateObj = GetCellValue(sheet, row, cols.PaymentDateCol);
            var paymentAmountObj = GetCellValue(sheet, row, cols.PaymentAmountCol);
            var damageObj = GetCellValue(sheet, row, cols.DamageCol);
            var remarks = GetCellString(sheet, row, cols.RemarksCol);

            // Skip completely empty rows or repeated header rows
            if (string.IsNullOrWhiteSpace(month) &&
                string.IsNullOrWhiteSpace(salespersonRaw) &&
                string.IsNullOrWhiteSpace(billRefNo) &&
                string.IsNullOrWhiteSpace(partyNameRaw))
                return null;

            var billDate = ParseDateValue(billDateObj);
            if (billDate == DateTime.MinValue &&
                (billRefNo.Trim().Equals("BillRefNo", StringComparison.OrdinalIgnoreCase) ||
                 month.Trim().Equals("Month", StringComparison.OrdinalIgnoreCase)))
                return null;
            var cleanPartyName = IdGenerator.CleanPartyName(partyNameRaw);
            var partyId = IdGenerator.GeneratePartyId(partyNameRaw);

            return new Sale
            {
                Month = month.Trim(),
                SalespersonRaw = salespersonRaw.Trim(),
                SalespersonId = salespersonId,
                BillDate = billDate,
                BillRefNo = billRefNo.Trim(),
                PartyName = string.IsNullOrWhiteSpace(cleanPartyName) ? partyNameRaw.Trim() : cleanPartyName,
                PartyId = partyId,
                NetSales = ParseDecimalValue(netSalesObj),
                CrAdj = ParseDecimalValue(crAdjObj),
                DeliveryStatus = deliveryStatusRaw.ToDeliveryStatus(),
                GrnRequired = grnRequiredRaw.ToGrnRequired(),
                GrnNumber = grnNumber.Trim(),
                GrnDate = ParseNullableDateValue(grnDateObj),
                GrnAmount = ParseNullableDecimalValue(grnAmountObj),
                PoNumber = poNumber.Trim(),
                PaymentDate = ParseNullableDateValue(paymentDateObj),
                PaymentAmount = ParseNullableDecimalValue(paymentAmountObj),
                Damage = ParseNullableDecimalValue(damageObj),
                Remarks = remarks.Trim()
            };
        }
        catch (Exception ex)
        {
            Logger.Warning($"Failed to parse row {row}: {ex.Message}");
            return null;
        }
    }

    private List<Return> ParseSingleReturnsSheet(IXLWorksheet sheet, CancellationToken ct)
    {
        var lastRow = sheet.LastRowUsed();
        if (lastRow == null)
            return new List<Return>();

        var colMap = ReturnColumnMap.Detect(sheet);
        var rowCount = lastRow.RowNumber();
        var list = new List<Return>(rowCount > 0 ? rowCount - 1 : 0);

        for (int row = colMap.DataStartRow; row <= rowCount; row++)
        {
            ct.ThrowIfCancellationRequested();

            var ret = ParseReturnRow(sheet, row, colMap);
            if (ret != null)
                list.Add(ret);
        }

        return list;
    }

    private Return? ParseReturnRow(IXLWorksheet sheet, int row, ReturnColumnMap cols)
    {
        try
        {
            var month = GetCellString(sheet, row, cols.MonthCol);
            var salespersonRaw = GetCellString(sheet, row, cols.SalespersonNameCol);
            var rawSpId = GetCellString(sheet, row, cols.SalespersonIdCol).Trim();
            var salespersonId = IdGenerator.NormalizeSalespersonId(rawSpId);

            if (string.IsNullOrWhiteSpace(salespersonId))
            {
                salespersonId = IdGenerator.ExtractSalespersonId(salespersonRaw);
            }

            var billDateObj = GetCellValue(sheet, row, cols.BillDateCol);
            var billRefNo = GetCellString(sheet, row, cols.BillRefNoCol);
            var partyNameRaw = GetCellString(sheet, row, cols.PartyNameCol);
            var netSalesObj = GetCellValue(sheet, row, cols.NetSalesCol);
            var reason = GetCellString(sheet, row, cols.ReasonCol);

            if (string.IsNullOrWhiteSpace(month) &&
                string.IsNullOrWhiteSpace(salespersonRaw) &&
                string.IsNullOrWhiteSpace(billRefNo))
                return null;

            var billDate = ParseDateValue(billDateObj);
            if (billDate == DateTime.MinValue &&
                (billRefNo.Trim().Equals("BillRefNo", StringComparison.OrdinalIgnoreCase) ||
                 month.Trim().Equals("Month", StringComparison.OrdinalIgnoreCase)))
                return null;

            var cleanPartyName = IdGenerator.CleanPartyName(partyNameRaw);
            var partyId = IdGenerator.GeneratePartyId(partyNameRaw);

            return new Return
            {
                Month = month.Trim(),
                SalespersonRaw = salespersonRaw.Trim(),
                SalespersonId = salespersonId,
                BillDate = billDate,
                BillRefNo = billRefNo.Trim(),
                PartyName = string.IsNullOrWhiteSpace(cleanPartyName) ? partyNameRaw.Trim() : cleanPartyName,
                PartyId = partyId,
                // Store returns as negative sales so all totals, cards, and details consistently deduct/display negative values.
                NetSales = -Math.Abs(ParseDecimalValue(netSalesObj)),
                Reason = reason.Trim()
            };
        }
        catch (Exception ex)
        {
            Logger.Warning($"Failed to parse return row {row}: {ex.Message}");
            return null;
        }
    }

    private List<Amendment> ParseSingleAmendmentsSheet(IXLWorksheet sheet, CancellationToken ct)
    {
        var lastRow = sheet.LastRowUsed();
        if (lastRow == null)
            return new List<Amendment>();

        var colMap = AmendmentColumnMap.Detect(sheet);
        var rowCount = lastRow.RowNumber();
        var list = new List<Amendment>(rowCount > 0 ? rowCount - 1 : 0);

        for (int row = colMap.DataStartRow; row <= rowCount; row++)
        {
            ct.ThrowIfCancellationRequested();

            var amd = ParseAmendmentRow(sheet, row, colMap);
            if (amd != null)
                list.Add(amd);
        }

        return list;
    }

    private Amendment? ParseAmendmentRow(IXLWorksheet sheet, int row, AmendmentColumnMap cols)
    {
        try
        {
            var billDateObj = GetCellValue(sheet, row, cols.BillDateCol);
            var billRefNo = GetCellString(sheet, row, cols.BillRefNoCol);
            var partyNameRaw = GetCellString(sheet, row, cols.PartyNameCol);
            var netSalesObj = GetCellValue(sheet, row, cols.NetSalesCol);
            var amendmentText = GetCellString(sheet, row, cols.AmendmentCol);

            if (string.IsNullOrWhiteSpace(billRefNo) &&
                string.IsNullOrWhiteSpace(partyNameRaw))
                return null;

            // Skip repeated header rows if present
            if (billRefNo.Trim().Equals("BillRefNo", StringComparison.OrdinalIgnoreCase) ||
                billRefNo.Trim().Equals("Bill Ref No", StringComparison.OrdinalIgnoreCase))
                return null;

            var billDate = ParseDateValue(billDateObj);
            var cleanPartyName = IdGenerator.CleanPartyName(partyNameRaw);
            var partyId = IdGenerator.GeneratePartyId(partyNameRaw);

            return new Amendment
            {
                BillDate = billDate,
                BillRefNo = billRefNo.Trim(),
                PartyName = string.IsNullOrWhiteSpace(cleanPartyName) ? partyNameRaw.Trim() : cleanPartyName,
                PartyId = partyId,
                NetSales = ParseDecimalValue(netSalesObj),
                AmendmentText = amendmentText.Trim()
            };
        }
        catch (Exception ex)
        {
            Logger.Warning($"Failed to parse amendment row {row}: {ex.Message}");
            return null;
        }
    }

    private static DateTime ParseDateValue(XLCellValue value) =>
        ParseNullableDateValue(value) ?? DateTime.MinValue;

    private static DateTime? ParseNullableDateValue(XLCellValue value)
    {
        if (value.IsBlank)
            return null;

        if (value.IsDateTime)
            return value.GetDateTime();

        // Dates stored as plain numbers (Excel serials such as 45826); FromOADate handles Excel's 1900 quirk
        if (value.IsNumber)
        {
            var serial = value.GetNumber();
            return serial >= 1 ? DateTime.FromOADate(serial) : null;
        }

        if (value.IsText &&
            DateTime.TryParse(value.GetText(), CultureInfo.GetCultureInfo("en-IN"), DateTimeStyles.None, out var parsed))
            return parsed;

        return null;
    }

    private static decimal ParseDecimalValue(XLCellValue value)
    {
        try
        {
            if (value.IsBlank) return 0m;

            if (value.IsNumber)
                return (decimal)value.GetNumber();   // GetNumber() returns double

            // Numbers stored as text, e.g. "1,234.50"
            if (value.IsText &&
                decimal.TryParse(value.GetText(), NumberStyles.Any, CultureInfo.InvariantCulture, out var d))
                return d;

            return 0m;
        }
        catch (Exception)
        {
        }
        return 0m;
    }

    private static decimal? ParseNullableDecimalValue(XLCellValue value)
    {
        try
        {
            if (value.IsBlank) return null;

            if (value.IsNumber)
                return (decimal)value.GetNumber();   // GetNumber() returns double

            // Numbers stored as text, e.g. "1,234.50"
            if (value.IsText &&
                decimal.TryParse(value.GetText(), NumberStyles.Any, CultureInfo.InvariantCulture, out var d))
                return d;
        }
        catch (Exception)
        {
        }
        return null;
    }

    private static void FlagDuplicateBills<T>(List<T> sales) where T : Sale
    {
        var billRefCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var sale in sales)
        {
            if (!string.IsNullOrWhiteSpace(sale.BillRefNo))
            {
                if (billRefCounts.TryGetValue(sale.BillRefNo, out var count))
                    billRefCounts[sale.BillRefNo] = count + 1;
                else
                    billRefCounts[sale.BillRefNo] = 1;
            }
        }

        var duplicates = billRefCounts.Where(kvp => kvp.Value > 1).Select(kvp => kvp.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var sale in sales)
        {
            if (duplicates.Contains(sale.BillRefNo))
            {
                Logger.Warning($"Duplicate BillRefNo found: {sale.BillRefNo}");
            }
        }
    }
}
