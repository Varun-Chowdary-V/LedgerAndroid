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

        var workbook = new XLWorkbook(workbookStream);
        var result = new Workbook
        {
            LoadedAt = DateTime.UtcNow,
            IsValid = false
        };

        try
        {
            // Parse each required sheet
            var sales = ParseSalesSheet(workbook, Constants.SalesSheetName, false, ct);
            var history = ParseSalesSheet(workbook, Constants.SalesHistorySheetName, true, ct);
            var returns = ParseReturnsSheet(workbook, ct);
            var amendments = ParseAmendmentsSheet(workbook, ct);

            // Flag duplicate bill numbers
            FlagDuplicateBills(sales);
            FlagDuplicateBills(history);

            result.Sales = sales;
            result.SalesHistory = history;
            result.Returns = returns;
            result.Amendments = amendments;
            result.IsValid = true;

            Logger.Info($"Workbook parsed: {sales.Count} sales, {history.Count} history, {returns.Count} returns, {amendments.Count} amendments");
        }
        catch (Exception ex)
        {
            Logger.Error("Workbook parse failed", ex);
            result.IsValid = false;
            result.ValidationError = ex.Message;

        }

        return result;
    }

    private static IXLWorksheet? GetSheet(XLWorkbook workbook, string name) =>
        workbook.TryGetWorksheet(name, out var sheet) ? sheet : null;

    private List<Sale> ParseSalesSheet(XLWorkbook workbook, string sheetName, bool isHistory, CancellationToken ct)
    {
        var sheet = GetSheet(workbook, sheetName);
        if (sheet == null)
        {
            Logger.Warning($"Sheet '{sheetName}' not found");
            return new List<Sale>();
        }

        // CRITICAL: Use LastRowUsed() to skip the ~1M blank formatted rows
        var lastRow = sheet.LastRowUsed();
        if (lastRow == null)
        {
            Logger.Warning($"Sheet '{sheetName}' has no data rows");
            return new List<Sale>();
        }

        var rowCount = lastRow.RowNumber();
        Logger.Info($"Sheet '{sheetName}': reading {rowCount} rows (last used row)");

        var list = new List<Sale>(rowCount > 0 ? rowCount - 1 : 0); // -1 for header

        // Skip header row (row 1), start from row 2
        for (int row = 2; row <= rowCount; row++)
        {
            ct.ThrowIfCancellationRequested();

            var sale = ParseSaleRow(sheet, row, isHistory);
            if (sale != null)
                list.Add(sale);
        }

        return list;
    }

    private Sale? ParseSaleRow(IXLWorksheet sheet, int row, bool isHistory)
    {
        try
        {
            var month = sheet.Cell(row, SheetColumns.Month + 1).GetString();
            var salespersonRaw = sheet.Cell(row, SheetColumns.SalespersonName + 1).GetString();
            var billDateObj = sheet.Cell(row, SheetColumns.BillDate + 1).Value;
            var billRefNo = sheet.Cell(row, SheetColumns.BillRefNo + 1).GetString();
            var partyName = sheet.Cell(row, SheetColumns.PartyName + 1).GetString();
            var netSalesObj = sheet.Cell(row, SheetColumns.NetSales + 1).Value;
            var crAdjObj = sheet.Cell(row, SheetColumns.CrAdj + 1).Value;
            var deliveryStatusRaw = sheet.Cell(row, SheetColumns.DeliveryStatus + 1).GetString();
            var grnRequiredRaw = sheet.Cell(row, SheetColumns.GrnRequired + 1).GetString();
            var grnNumber = sheet.Cell(row, SheetColumns.GrnNumber + 1).GetString();
            var grnDateObj = sheet.Cell(row, SheetColumns.GrnDate + 1).Value;
            var grnAmountObj = sheet.Cell(row, SheetColumns.GrnAmount + 1).Value;
            var poNumber = sheet.Cell(row, SheetColumns.PoNumber + 1).GetString();
            var paymentDateObj = sheet.Cell(row, SheetColumns.PaymentDate + 1).Value;
            var paymentAmountObj = sheet.Cell(row, SheetColumns.PaymentAmount + 1).Value;
            var damageObj = sheet.Cell(row, SheetColumns.Damage + 1).Value;
            var remarks = sheet.Cell(row, SheetColumns.Remarks + 1).GetString();

            // Skip completely empty rows
            if (string.IsNullOrWhiteSpace(month) &&
                string.IsNullOrWhiteSpace(salespersonRaw) &&
                string.IsNullOrWhiteSpace(billRefNo) &&
                string.IsNullOrWhiteSpace(partyName))
                return null;

            var billDate = ParseDateValue(billDateObj);

            return new Sale
            {
                Month = month.Trim(),
                SalespersonRaw = salespersonRaw.Trim(),
                SalespersonCanonical = string.Empty, // Will be resolved by AliasService
                BillDate = billDate,
                BillRefNo = billRefNo.Trim(),
                PartyName = partyName.Trim(),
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
            var billDateObj = sheet.Cell(row, SheetColumns.ReturnBillDate + 1).Value;
            var billRefNo = sheet.Cell(row, SheetColumns.ReturnBillRefNo + 1).GetString();
            var partyName = sheet.Cell(row, SheetColumns.ReturnPartyName + 1).GetString();
            var netSalesObj = sheet.Cell(row, SheetColumns.ReturnNetSales + 1).Value;
            var reason = sheet.Cell(row, SheetColumns.ReturnReason + 1).GetString();

            if (string.IsNullOrWhiteSpace(month) &&
                string.IsNullOrWhiteSpace(salespersonRaw) &&
                string.IsNullOrWhiteSpace(billRefNo))
                return null;

            var billDate = ParseDateValue(billDateObj);

            return new Return
            {
                Month = month.Trim(),
                SalespersonRaw = salespersonRaw.Trim(),
                SalespersonCanonical = string.Empty,
                BillDate = billDate,
                BillRefNo = billRefNo.Trim(),
                PartyName = partyName.Trim(),
                NetSales = ParseDecimalValue(netSalesObj),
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
            var partyName = sheet.Cell(row, SheetColumns.AmendmentPartyName + 1).GetString();
            var netSalesObj = sheet.Cell(row, SheetColumns.AmendmentNetSales + 1).Value;
            var amendmentText = sheet.Cell(row, SheetColumns.AmendmentText + 1).GetString();

            if (string.IsNullOrWhiteSpace(billRefNo) &&
                string.IsNullOrWhiteSpace(partyName))
                return null;

            // The Amendments sheet has a header row ("BillRefNo", "Party Name", ...) above the data
            if (billRefNo.Trim().Equals("BillRefNo", StringComparison.OrdinalIgnoreCase))
                return null;

            var billDate = ParseDateValue(billDateObj);

            return new Amendment
            {
                BillDate = billDate,
                BillRefNo = billRefNo.Trim(),
                PartyName = partyName.Trim(),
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
                // Can't modify immutable record, would need to recreate
                // For now, we track this in a separate collection or log it
                Logger.Warning($"Duplicate BillRefNo found: {sale.BillRefNo}");
            }
        }
    }
}