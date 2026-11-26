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

                // Parse each required sheet
                var sales = ParseSalesSheet(workbook, Constants.SalesSheetName, false, ct);
                // Sales History option disabled - currently unused
                // var history = string.Equals(Constants.SalesSheetName, Constants.SalesHistorySheetName, StringComparison.OrdinalIgnoreCase)
                //     ? new List<Sale>()
                //     : ParseSalesSheet(workbook, Constants.SalesHistorySheetName, true, ct);

                var returns = ParseReturnsSheet(workbook, ct);
                var amendments = ParseAmendmentsSheet(workbook, ct);

                // Flag duplicate bill numbers
                FlagDuplicateBills(sales);
                // FlagDuplicateBills(history);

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

    private static IXLWorksheet? GetSheet(XLWorkbook workbook, string name) =>
        workbook.TryGetWorksheet(name, out var sheet) ? sheet : null;

    private sealed class SalesColumnMap
    {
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
            // Check if column 3 (C) has "ID" in header
            var col3Header = sheet.Cell(1, 3).GetString().Trim().ToUpperInvariant();
            if (col3Header.Contains("ID"))
            {
                // Standard 19-column layout with explicit Salesperson ID column
                return new SalesColumnMap();
            }

            // Fallback 18-column layout (e.g. Sales sheet where col 3 is Bill Date)
            return new SalesColumnMap
            {
                MonthCol = 1,
                SalespersonNameCol = 2,
                SalespersonIdCol = 0, // extracted from SalespersonName
                BillDateCol = 3,
                BillRefNoCol = 4,
                PartyNameCol = 5,
                NetSalesCol = 6,
                CrAdjCol = 7,
                DeliveryStatusCol = 8,
                GrnRequiredCol = 9,
                GrnNumberCol = 10,
                GrnDateCol = 11,
                GrnAmountCol = 12,
                PoNumberCol = 13,
                PaymentDateCol = 14,
                PaymentAmountCol = 15,
                DamageCol = 16,
                RemarksCol = 17
            };
        }
    }

    private List<Sale> ParseSalesSheet(XLWorkbook workbook, string sheetName, bool isHistory, CancellationToken ct)
    {
        var sheet = GetSheet(workbook, sheetName);
        if (sheet == null)
        {
            Logger.Warning($"Sheet '{sheetName}' not found");
            return new List<Sale>();
        }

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

        // Skip header row (row 1), start from row 2
        for (int row = 2; row <= rowCount; row++)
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
            var month = sheet.Cell(row, cols.MonthCol).GetString();
            var salespersonRaw = sheet.Cell(row, cols.SalespersonNameCol).GetString();
            var salespersonId = cols.SalespersonIdCol > 0 ? sheet.Cell(row, cols.SalespersonIdCol).GetString().Trim() : string.Empty;

            if (string.IsNullOrWhiteSpace(salespersonId))
            {
                salespersonId = IdGenerator.ExtractSalespersonId(salespersonRaw);
            }

            var billDateObj = sheet.Cell(row, cols.BillDateCol).Value;
            var billRefNo = sheet.Cell(row, cols.BillRefNoCol).GetString();
            var partyNameRaw = sheet.Cell(row, cols.PartyNameCol).GetString();
            var netSalesObj = sheet.Cell(row, cols.NetSalesCol).Value;
            var crAdjObj = sheet.Cell(row, cols.CrAdjCol).Value;
            var deliveryStatusRaw = sheet.Cell(row, cols.DeliveryStatusCol).GetString();
            var grnRequiredRaw = sheet.Cell(row, cols.GrnRequiredCol).GetString();
            var grnNumber = sheet.Cell(row, cols.GrnNumberCol).GetString();
            var grnDateObj = sheet.Cell(row, cols.GrnDateCol).Value;
            var grnAmountObj = sheet.Cell(row, cols.GrnAmountCol).Value;
            var poNumber = sheet.Cell(row, cols.PoNumberCol).GetString();
            var paymentDateObj = sheet.Cell(row, cols.PaymentDateCol).Value;
            var paymentAmountObj = sheet.Cell(row, cols.PaymentAmountCol).Value;
            var damageObj = sheet.Cell(row, cols.DamageCol).Value;
            var remarks = sheet.Cell(row, cols.RemarksCol).GetString();

            // Skip completely empty rows
            if (string.IsNullOrWhiteSpace(month) &&
                string.IsNullOrWhiteSpace(salespersonRaw) &&
                string.IsNullOrWhiteSpace(billRefNo) &&
                string.IsNullOrWhiteSpace(partyNameRaw))
                return null;

            var billDate = ParseDateValue(billDateObj);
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

    private List<Return> ParseReturnsSheet(XLWorkbook workbook, CancellationToken ct)
    {
        var sheet = GetSheet(workbook, Constants.ReturnSheetName);
        if (sheet == null)
        {
            Logger.Warning($"Sheet '{Constants.ReturnSheetName}' not found");
            return new List<Return>();
        }

        var lastRow = sheet.LastRowUsed();
        if (lastRow == null)
            return new List<Return>();

        var rowCount = lastRow.RowNumber();
        var list = new List<Return>(rowCount > 0 ? rowCount - 1 : 0);

        for (int row = 2; row <= rowCount; row++)
        {
            ct.ThrowIfCancellationRequested();

            var ret = ParseReturnRow(sheet, row);
            if (ret != null)
                list.Add(ret);
        }

        return list;
    }

    private Return? ParseReturnRow(IXLWorksheet sheet, int row)
    {
        try
        {
            var month = sheet.Cell(row, SheetColumns.ReturnMonth + 1).GetString();
            var salespersonRaw = sheet.Cell(row, SheetColumns.ReturnSalespersonName + 1).GetString();
            var salespersonId = sheet.Cell(row, SheetColumns.ReturnSalespersonId + 1).GetString().Trim();

            if (string.IsNullOrWhiteSpace(salespersonId))
            {
                salespersonId = IdGenerator.ExtractSalespersonId(salespersonRaw);
            }

            var billDateObj = sheet.Cell(row, SheetColumns.ReturnBillDate + 1).Value;
            var billRefNo = sheet.Cell(row, SheetColumns.ReturnBillRefNo + 1).GetString();
            var partyNameRaw = sheet.Cell(row, SheetColumns.ReturnPartyName + 1).GetString();
            var netSalesObj = sheet.Cell(row, SheetColumns.ReturnNetSales + 1).Value;
            var reason = sheet.Cell(row, SheetColumns.ReturnReason + 1).GetString();

            if (string.IsNullOrWhiteSpace(month) &&
                string.IsNullOrWhiteSpace(salespersonRaw) &&
                string.IsNullOrWhiteSpace(billRefNo))
                return null;

            var billDate = ParseDateValue(billDateObj);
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

    private List<Amendment> ParseAmendmentsSheet(XLWorkbook workbook, CancellationToken ct)
    {
        var sheet = GetSheet(workbook, Constants.AmendmentSheetName);
        if (sheet == null)
        {
            Logger.Warning($"Sheet '{Constants.AmendmentSheetName}' not found");
            return new List<Amendment>();
        }

        var lastRow = sheet.LastRowUsed();
        if (lastRow == null)
            return new List<Amendment>();

        var rowCount = lastRow.RowNumber();
        var list = new List<Amendment>(rowCount > 0 ? rowCount - 1 : 0);

        for (int row = 2; row <= rowCount; row++)
        {
            ct.ThrowIfCancellationRequested();

            var amd = ParseAmendmentRow(sheet, row);
            if (amd != null)
                list.Add(amd);
        }

        return list;
    }

    private Amendment? ParseAmendmentRow(IXLWorksheet sheet, int row)
    {
        try
        {
            // Amendment columns start at B (index 1 in 0-based, column 2 in 1-based)
            var billDateObj = sheet.Cell(row, SheetColumns.AmendmentBillDate + 1).Value;
            var billRefNo = sheet.Cell(row, SheetColumns.AmendmentBillRefNo + 1).GetString();
            var partyNameRaw = sheet.Cell(row, SheetColumns.AmendmentPartyName + 1).GetString();
            var netSalesObj = sheet.Cell(row, SheetColumns.AmendmentNetSales + 1).Value;
            var amendmentText = sheet.Cell(row, SheetColumns.AmendmentText + 1).GetString();

            if (string.IsNullOrWhiteSpace(billRefNo) &&
                string.IsNullOrWhiteSpace(partyNameRaw))
                return null;

            // The Amendments sheet has a header row ("BillRefNo", "Party Name", ...) above the data
            if (billRefNo.Trim().Equals("BillRefNo", StringComparison.OrdinalIgnoreCase))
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
