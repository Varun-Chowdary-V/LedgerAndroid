using ClosedXML.Excel;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.Services;

public sealed class ReportExportService : IReportExportService
{
    public async Task<ReportExportResult> ExportPendingDocumentsReportAsync(
        string periodDescription,
        string? salespersonLabel,
        DocumentOverviewSummary overview,
        IReadOnlyList<SaleDocumentTrackingItem> oldPendingItems,
        IReadOnlyList<SaleDocumentTrackingItem> allUncollectedItems,
        CancellationToken ct = default)
    {
        try
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var fileName = $"SriIndira_PO_GRN_Pending_{stamp}.xlsx";
            var outputPath = ResolveOutputPath(fileName);

            await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                using var workbook = new XLWorkbook();

                // Sheet 1: Summary
                var summary = workbook.Worksheets.Add("Summary");
                summary.Cell(1, 1).Value = "Sri Indira Marketing - PO & GRN Status Report";
                summary.Cell(1, 1).Style.Font.Bold = true;
                summary.Cell(1, 1).Style.Font.FontSize = 14;

                summary.Cell(2, 1).Value = "Generated";
                summary.Cell(2, 2).Value = DateTime.Now.ToString("dd-MMM-yyyy hh:mm tt");
                summary.Cell(3, 1).Value = "Period";
                summary.Cell(3, 2).Value = string.IsNullOrWhiteSpace(periodDescription) ? "All Time" : periodDescription;
                summary.Cell(4, 1).Value = "Salesperson Scope";
                summary.Cell(4, 2).Value = string.IsNullOrWhiteSpace(salespersonLabel) ? "All Salespeople" : salespersonLabel;

                var kpis = new (string Metric, int Count, decimal Amount)[]
                {
                    ("Required Bills Total", overview.RequiredBillsCount, overview.RequiredBillsAmount),
                    ("Both PO & GRN Collected", overview.BothCollectedCount, overview.BothCollectedAmount),
                    ("GRN Received", overview.GrnReceivedCount, overview.GrnReceivedAmount),
                    ("PO Received", overview.PoReceivedCount, overview.PoReceivedAmount),
                    ("Pending (Delivered)", overview.PendingDeliveredCount, overview.PendingDeliveredAmount),
                    ("Awaiting Delivery", overview.AwaitingDeliveryCount, overview.AwaitingDeliveryAmount),
                    ("Old Pending (> 1 Month)", overview.OldPendingCount, overview.OldPendingAmount)
                };

                summary.Cell(6, 1).Value = "Metric";
                summary.Cell(6, 2).Value = "Bills Count";
                summary.Cell(6, 3).Value = "Amount (INR)";
                StyleHeaderRow(summary, 6, 3);

                for (int i = 0; i < kpis.Length; i++)
                {
                    var r = 7 + i;
                    summary.Cell(r, 1).Value = kpis[i].Metric;
                    summary.Cell(r, 2).Value = kpis[i].Count;
                    summary.Cell(r, 3).Value = (double)kpis[i].Amount;
                    summary.Cell(r, 3).Style.NumberFormat.Format = "#,##0.00";
                }

                summary.Column(1).Width = 34;
                summary.Column(2).Width = 22;
                summary.Column(3).Width = 20;

                // Sheet 2: Old Pending (> 1 Month)
                var oldSheet = workbook.Worksheets.Add("Old Pending (>1 Month)");
                WriteDocumentSheet(oldSheet, oldPendingItems, ct);

                // Sheet 3: All Uncollected Pending
                var pendingSheet = workbook.Worksheets.Add("All Uncollected");
                WriteDocumentSheet(pendingSheet, allUncollectedItems, ct);

                workbook.SaveAs(outputPath);
            }, ct);

            return new ReportExportResult
            {
                Success = true,
                FilePath = outputPath,
                FileName = fileName,
                Message = BuildSavedMessage(fileName, outputPath)
            };
        }
        catch (OperationCanceledException)
        {
            return new ReportExportResult { Success = false, ErrorMessage = "Report export canceled." };
        }
        catch (Exception ex)
        {
            Logger.Error("Pending report export failed", ex);
            return new ReportExportResult { Success = false, ErrorMessage = $"Export failed: {ex.Message}" };
        }
    }

    public async Task<ReportExportResult> ExportAnalyticsReportAsync(
        string headerTitle,
        string periodDescription,
        decimal netSalesAmount,
        decimal grossSalesAmount,
        int salesCount,
        decimal returnsAmount,
        int returnsCount,
        decimal amendmentsAmount,
        int amendmentsCount,
        decimal paidAmount,
        int paidCount,
        decimal notReceivedAmount,
        int notReceivedCount,
        IReadOnlyList<SalespersonSummaryCard> salespersonCards,
        CancellationToken ct = default)
    {
        try
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var fileName = $"SriIndira_Analytics_{stamp}.xlsx";
            var outputPath = ResolveOutputPath(fileName);

            await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                using var workbook = new XLWorkbook();

                var summary = workbook.Worksheets.Add("Analytics Summary");
                summary.Cell(1, 1).Value = $"Sri Indira Marketing - {headerTitle}";
                summary.Cell(1, 1).Style.Font.Bold = true;
                summary.Cell(1, 1).Style.Font.FontSize = 14;

                summary.Cell(2, 1).Value = "Generated";
                summary.Cell(2, 2).Value = DateTime.Now.ToString("dd-MMM-yyyy hh:mm tt");
                summary.Cell(3, 1).Value = "Period";
                summary.Cell(3, 2).Value = string.IsNullOrWhiteSpace(periodDescription) ? "All Time" : periodDescription;

                summary.Cell(5, 1).Value = "Category";
                summary.Cell(5, 2).Value = "Bills Count";
                summary.Cell(5, 3).Value = "Amount (INR)";
                StyleHeaderRow(summary, 5, 3);

                var rows = new (string Label, int Count, decimal Amount)[]
                {
                    ("Net Sales (Sales + Returns)", salesCount, netSalesAmount),
                    ("Gross Sales", salesCount, grossSalesAmount),
                    ("Returns", returnsCount, returnsAmount),
                    ("Amendments", amendmentsCount, amendmentsAmount),
                    ("Paid Bills (GRN / Direct)", paidCount, paidAmount),
                    ("Pending / Not Received Bills", notReceivedCount, notReceivedAmount)
                };

                for (int i = 0; i < rows.Length; i++)
                {
                    var r = 6 + i;
                    summary.Cell(r, 1).Value = rows[i].Label;
                    summary.Cell(r, 2).Value = rows[i].Count;
                    summary.Cell(r, 3).Value = (double)rows[i].Amount;
                    summary.Cell(r, 3).Style.NumberFormat.Format = "#,##0.00";
                }

                summary.Column(1).Width = 34;
                summary.Column(2).Width = 22;
                summary.Column(3).Width = 22;

                if (salespersonCards.Count > 0)
                    WriteSalespersonSummarySheet(workbook, salespersonCards, ct);

                workbook.SaveAs(outputPath);
            }, ct);

            return new ReportExportResult
            {
                Success = true,
                FilePath = outputPath,
                FileName = fileName,
                Message = BuildSavedMessage(fileName, outputPath)
            };
        }
        catch (OperationCanceledException)
        {
            return new ReportExportResult { Success = false, ErrorMessage = "Report export canceled." };
        }
        catch (Exception ex)
        {
            Logger.Error("Analytics report export failed", ex);
            return new ReportExportResult { Success = false, ErrorMessage = $"Export failed: {ex.Message}" };
        }
    }

    public async Task<ReportExportResult> ExportSalesLedgerReportAsync(
        DateTime? fromDate,
        DateTime? toDate,
        string? salespersonLabel,
        LedgerExportSnapshot snapshot,
        IReadOnlyList<SalespersonSummaryCard>? salespersonCards = null,
        CancellationToken ct = default)
    {
        try
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var rangeSlug = fromDate.HasValue && toDate.HasValue
                ? $"{fromDate.Value:yyyyMMdd}_to_{toDate.Value:yyyyMMdd}"
                : fromDate.HasValue
                    ? $"from_{fromDate.Value:yyyyMMdd}"
                    : toDate.HasValue
                        ? $"to_{toDate.Value:yyyyMMdd}"
                        : "AllTime";
            var fileName = $"SriIndira_SalesLedger_{rangeSlug}_{stamp}.xlsx";
            var outputPath = ResolveOutputPath(fileName);

            var periodDescription = fromDate.HasValue && toDate.HasValue
                ? $"{fromDate.Value:dd-MMM-yyyy} to {toDate.Value:dd-MMM-yyyy}"
                : fromDate.HasValue
                    ? $"From {fromDate.Value:dd-MMM-yyyy}"
                    : toDate.HasValue
                        ? $"Up to {toDate.Value:dd-MMM-yyyy}"
                        : "All Available Dates";

            await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                using var workbook = new XLWorkbook();

                WriteLedgerSummarySheet(workbook, periodDescription, salespersonLabel, snapshot);
                WriteSalesRegisterSheet(workbook, snapshot.SalesItems, ct);
                WriteReturnsRegisterSheet(workbook, snapshot.Returns, ct);
                WriteAmendmentsRegisterSheet(workbook, snapshot.Amendments, ct);

                var pendingItems = snapshot.SalesItems
                    .Where(i => i.RequirementMode != DocumentRequirementMode.NotRequired && !i.IsCollected)
                    .OrderByDescending(i => i.IsOlderThanOneMonth)
                    .ThenByDescending(i => i.AgeDays)
                    .ThenByDescending(i => i.SaleItem.BillDate)
                    .ToList();
                WritePendingLedgerSheet(workbook, pendingItems, ct);

                if (salespersonCards is { Count: > 0 })
                    WriteSalespersonSummarySheet(workbook, salespersonCards, ct);

                workbook.SaveAs(outputPath);
            }, ct);

            return new ReportExportResult
            {
                Success = true,
                FilePath = outputPath,
                FileName = fileName,
                Message = BuildSavedMessage(fileName, outputPath)
            };
        }
        catch (OperationCanceledException)
        {
            return new ReportExportResult { Success = false, ErrorMessage = "Report export canceled." };
        }
        catch (Exception ex)
        {
            Logger.Error("Full ledger report export failed", ex);
            return new ReportExportResult { Success = false, ErrorMessage = $"Export failed: {ex.Message}" };
        }
    }

    private static void WriteSalespersonSummarySheet(
        XLWorkbook workbook,
        IReadOnlyList<SalespersonSummaryCard> salespersonCards,
        CancellationToken ct)
    {
        var spSheet = workbook.Worksheets.Add("Salesperson Summary");
        var headers = new[]
        {
            "Salesperson ID", "Name", "Bills", "Net Sales (INR)", "Gross Sales (INR)",
            "Paid / GRN Bills", "Paid / GRN Amount (INR)", "Pending Bills", "Pending (INR)",
            "Returns Bills", "Returns (INR)"
        };

        for (int c = 0; c < headers.Length; c++)
            spSheet.Cell(1, c + 1).Value = headers[c];
        StyleHeaderRow(spSheet, 1, headers.Length);

        for (int i = 0; i < salespersonCards.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var card = salespersonCards[i];
            var r = i + 2;
            spSheet.Cell(r, 1).Value = card.Id;
            spSheet.Cell(r, 2).Value = card.DisplayName;
            spSheet.Cell(r, 3).Value = card.BillCount;
            spSheet.Cell(r, 4).Value = (double)card.NetSalesAmount;
            spSheet.Cell(r, 5).Value = (double)card.TotalSalesAmount;
            spSheet.Cell(r, 6).Value = card.PaidCount;
            spSheet.Cell(r, 7).Value = (double)card.PaidAmount;
            spSheet.Cell(r, 8).Value = card.NotReceivedCount;
            spSheet.Cell(r, 9).Value = (double)card.NotReceivedAmount;
            spSheet.Cell(r, 10).Value = card.ReturnsCount;
            spSheet.Cell(r, 11).Value = (double)card.ReturnsAmount;

            foreach (var col in new[] { 4, 5, 7, 9, 11 })
                spSheet.Cell(r, col).Style.NumberFormat.Format = "#,##0.00";
        }

        var widths = new[] { 16d, 28d, 10d, 18d, 18d, 12d, 18d, 18d, 18d, 14d, 16d };
        for (int c = 0; c < widths.Length; c++)
            spSheet.Column(c + 1).Width = widths[c];
    }

    private static void WriteLedgerSummarySheet(
        XLWorkbook workbook,
        string periodDescription,
        string? salespersonLabel,
        LedgerExportSnapshot snapshot)
    {
        var sheet = workbook.Worksheets.Add("Summary");
        sheet.Cell(1, 1).Value = "Sri Indira Marketing - Sales & PO/GRN Ledger Export";
        sheet.Cell(1, 1).Style.Font.Bold = true;
        sheet.Cell(1, 1).Style.Font.FontSize = 14;

        sheet.Cell(2, 1).Value = "Generated";
        sheet.Cell(2, 2).Value = DateTime.Now.ToString("dd-MMM-yyyy hh:mm tt");
        sheet.Cell(3, 1).Value = "Date Range";
        sheet.Cell(3, 2).Value = periodDescription;
        sheet.Cell(4, 1).Value = "Salesperson Filter";
        sheet.Cell(4, 2).Value = string.IsNullOrWhiteSpace(salespersonLabel) ? "All Salespeople" : salespersonLabel;

        sheet.Cell(6, 1).Value = "Ledger Category";
        sheet.Cell(6, 2).Value = "Bills / Rows";
        sheet.Cell(6, 3).Value = "Amount (INR)";
        StyleHeaderRow(sheet, 6, 3);

        var netSalesAmount = snapshot.SalesTotals.NetSalesSum + snapshot.ReturnsTotals.NetSalesSum;
        var ledgerRows = new (string Label, int Count, decimal Amount)[]
        {
            ("Net Sales (Gross Sales + Returns)", snapshot.SalesTotals.BillCount, netSalesAmount),
            ("Gross Sales", snapshot.SalesTotals.BillCount, snapshot.SalesTotals.NetSalesSum),
            ("Returns", snapshot.ReturnsTotals.BillCount, snapshot.ReturnsTotals.NetSalesSum),
            ("Amendments", snapshot.AmendmentsTotals.BillCount, snapshot.AmendmentsTotals.NetSalesSum),
            ("Paid / GRN Received Bills", snapshot.PaymentTotals.PaidCount, snapshot.PaymentTotals.PaidAmount),
            ("Pending / Not Paid Bills", snapshot.PaymentTotals.NotReceivedCount, snapshot.PaymentTotals.NotReceivedAmount)
        };

        int row = 7;
        foreach (var item in ledgerRows)
        {
            sheet.Cell(row, 1).Value = item.Label;
            sheet.Cell(row, 2).Value = item.Count;
            sheet.Cell(row, 3).Value = (double)item.Amount;
            sheet.Cell(row, 3).Style.NumberFormat.Format = "#,##0.00";
            row++;
        }

        row++;
        sheet.Cell(row, 1).Value = "PO / GRN Tracking Category";
        sheet.Cell(row, 2).Value = "Bills Count";
        sheet.Cell(row, 3).Value = "Amount (INR)";
        StyleHeaderRow(sheet, row, 3);
        row++;

        var ov = snapshot.DocumentOverview;
        var docRows = new (string Label, int Count, decimal Amount)[]
        {
            ("Total Bills Requiring PO/GRN", ov.RequiredBillsCount, ov.RequiredBillsAmount),
            ("PO & GRN Collected", ov.BothCollectedCount, ov.BothCollectedAmount),
            ("GRN Received (Any)", ov.GrnReceivedCount, ov.GrnReceivedAmount),
            ("PO Received (Any)", ov.PoReceivedCount, ov.PoReceivedAmount),
            ("Delivered - Pending PO/GRN (<= 1M)", ov.PendingDeliveredCount, ov.PendingDeliveredAmount),
            ("Awaiting Delivery (<= 1M)", ov.AwaitingDeliveryCount, ov.AwaitingDeliveryAmount),
            ("Old Pending (> 1 Month)", ov.OldPendingCount, ov.OldPendingAmount)
        };

        foreach (var item in docRows)
        {
            sheet.Cell(row, 1).Value = item.Label;
            sheet.Cell(row, 2).Value = item.Count;
            sheet.Cell(row, 3).Value = (double)item.Amount;
            sheet.Cell(row, 3).Style.NumberFormat.Format = "#,##0.00";
            row++;
        }

        sheet.Column(1).Width = 38;
        sheet.Column(2).Width = 22;
        sheet.Column(3).Width = 22;
    }

    private static void WriteSalesRegisterSheet(
        XLWorkbook workbook,
        IReadOnlyList<SaleDocumentTrackingItem> items,
        CancellationToken ct)
    {
        var sheet = workbook.Worksheets.Add("Sales");
        var headers = new[]
        {
            "Month", "Bill Date", "Bill Ref No", "Salesperson", "Party Group", "Party / Branch",
            "Net Sales (INR)", "CR Adj (INR)", "Delivery Status", "PO/GRN Rule", "PO / GRN State",
            "Payment / GRN Status", "PO Number", "GRN Number", "GRN Date", "GRN Amount (INR)",
            "Payment Date", "Payment Amount (INR)", "Damage (INR)", "Remarks"
        };

        for (int c = 0; c < headers.Length; c++)
            sheet.Cell(1, c + 1).Value = headers[c];
        StyleHeaderRow(sheet, 1, headers.Length);

        if (items.Count == 0)
        {
            sheet.Cell(2, 1).Value = "No sales records in selected date range.";
        }
        else
        {
            for (int i = 0; i < items.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var item = items[i];
                var s = item.SaleItem;
                var r = i + 2;

                sheet.Cell(r, 1).Value = s.Month;
                if (s.BillDate.Year >= 2000)
                {
                    sheet.Cell(r, 2).Value = s.BillDate;
                    sheet.Cell(r, 2).Style.DateFormat.Format = "dd-MMM-yyyy";
                }
                sheet.Cell(r, 3).Value = s.BillRefNo;
                sheet.Cell(r, 4).Value = item.SalespersonDisplay;
                sheet.Cell(r, 5).Value = item.PartyGroupDisplayName;
                sheet.Cell(r, 6).Value = s.PartyName;
                sheet.Cell(r, 7).Value = (double)s.NetSales;
                sheet.Cell(r, 7).Style.NumberFormat.Format = "#,##0.00";
                sheet.Cell(r, 8).Value = (double)s.CrAdj;
                sheet.Cell(r, 8).Style.NumberFormat.Format = "#,##0.00";
                sheet.Cell(r, 9).Value = item.IsDelivered ? "Delivered" : "Not Delivered";
                sheet.Cell(r, 10).Value = item.RequirementMode.ToDisplayLabel();
                sheet.Cell(r, 11).Value = item.MissingSummary;
                sheet.Cell(r, 12).Value = s.PaymentStatusSummary;
                sheet.Cell(r, 13).Value = s.PoNumber;
                sheet.Cell(r, 14).Value = s.GrnNumber;
                if (s.GrnDate.HasValue && s.GrnDate.Value.Year >= 2000)
                {
                    sheet.Cell(r, 15).Value = s.GrnDate.Value;
                    sheet.Cell(r, 15).Style.DateFormat.Format = "dd-MMM-yyyy";
                }
                if (s.GrnAmount.HasValue)
                {
                    sheet.Cell(r, 16).Value = (double)s.GrnAmount.Value;
                    sheet.Cell(r, 16).Style.NumberFormat.Format = "#,##0.00";
                }
                if (s.PaymentDate.HasValue && s.PaymentDate.Value.Year >= 2000)
                {
                    sheet.Cell(r, 17).Value = s.PaymentDate.Value;
                    sheet.Cell(r, 17).Style.DateFormat.Format = "dd-MMM-yyyy";
                }
                if (s.PaymentAmount.HasValue)
                {
                    sheet.Cell(r, 18).Value = (double)s.PaymentAmount.Value;
                    sheet.Cell(r, 18).Style.NumberFormat.Format = "#,##0.00";
                }
                if (s.Damage.HasValue)
                {
                    sheet.Cell(r, 19).Value = (double)s.Damage.Value;
                    sheet.Cell(r, 19).Style.NumberFormat.Format = "#,##0.00";
                }
                sheet.Cell(r, 20).Value = s.Remarks;
            }
        }

        var widths = new[] { 12d, 14d, 16d, 24d, 22d, 34d, 16d, 14d, 15d, 18d, 18d, 22d, 16d, 16d, 14d, 16d, 14d, 16d, 14d, 28d };
        for (int c = 0; c < widths.Length; c++)
            sheet.Column(c + 1).Width = widths[c];
    }

    private static void WriteReturnsRegisterSheet(
        XLWorkbook workbook,
        IReadOnlyList<Return> returns,
        CancellationToken ct)
    {
        var sheet = workbook.Worksheets.Add("Returns");
        var headers = new[] { "Month", "Return Date", "Bill Ref No", "Salesperson", "Party Name", "Net Amount (INR)", "Reason" };
        for (int c = 0; c < headers.Length; c++)
            sheet.Cell(1, c + 1).Value = headers[c];
        StyleHeaderRow(sheet, 1, headers.Length);

        if (returns.Count == 0)
        {
            sheet.Cell(2, 1).Value = "No return records in selected date range.";
        }
        else
        {
            for (int i = 0; i < returns.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var ret = returns[i];
                var r = i + 2;
                sheet.Cell(r, 1).Value = ret.Month;
                if (ret.BillDate.Year >= 2000)
                {
                    sheet.Cell(r, 2).Value = ret.BillDate;
                    sheet.Cell(r, 2).Style.DateFormat.Format = "dd-MMM-yyyy";
                }
                sheet.Cell(r, 3).Value = ret.BillRefNo;
                sheet.Cell(r, 4).Value = !string.IsNullOrWhiteSpace(ret.SalespersonId)
                    ? $"{ret.SalespersonRaw} ({ret.SalespersonId})".Trim()
                    : ret.SalespersonRaw;
                sheet.Cell(r, 5).Value = ret.PartyName;
                sheet.Cell(r, 6).Value = (double)ret.NetSales;
                sheet.Cell(r, 6).Style.NumberFormat.Format = "#,##0.00";
                sheet.Cell(r, 7).Value = ret.Reason;
            }
        }

        var widths = new[] { 12d, 14d, 16d, 26d, 34d, 16d, 30d };
        for (int c = 0; c < widths.Length; c++)
            sheet.Column(c + 1).Width = widths[c];
    }

    private static void WriteAmendmentsRegisterSheet(
        XLWorkbook workbook,
        IReadOnlyList<Amendment> amendments,
        CancellationToken ct)
    {
        var sheet = workbook.Worksheets.Add("Amendments");
        var headers = new[] { "Bill Date", "Bill Ref No", "Party Name", "Net Sales (INR)", "Amendment" };
        for (int c = 0; c < headers.Length; c++)
            sheet.Cell(1, c + 1).Value = headers[c];
        StyleHeaderRow(sheet, 1, headers.Length);

        if (amendments.Count == 0)
        {
            sheet.Cell(2, 1).Value = "No amendment records in selected date range.";
        }
        else
        {
            for (int i = 0; i < amendments.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var amd = amendments[i];
                var r = i + 2;
                if (amd.BillDate.Year >= 2000)
                {
                    sheet.Cell(r, 1).Value = amd.BillDate;
                    sheet.Cell(r, 1).Style.DateFormat.Format = "dd-MMM-yyyy";
                }
                sheet.Cell(r, 2).Value = amd.BillRefNo;
                sheet.Cell(r, 3).Value = amd.PartyName;
                sheet.Cell(r, 4).Value = (double)amd.NetSales;
                sheet.Cell(r, 4).Style.NumberFormat.Format = "#,##0.00";
                sheet.Cell(r, 5).Value = amd.AmendmentText;
            }
        }

        var widths = new[] { 14d, 16d, 34d, 16d, 36d };
        for (int c = 0; c < widths.Length; c++)
            sheet.Column(c + 1).Width = widths[c];
    }

    private static void WritePendingLedgerSheet(
        XLWorkbook workbook,
        IReadOnlyList<SaleDocumentTrackingItem> items,
        CancellationToken ct)
    {
        var sheet = workbook.Worksheets.Add("Pending PO-GRN");
        var headers = new[]
        {
            "Bill Date", "Age (Days)", "Over 1 Month", "Bill Ref No", "Salesperson",
            "Party Group", "Party / Branch", "Amount (INR)", "Delivery Status",
            "Requirement Rule", "Status", "PO Number", "GRN Number", "GRN Date", "Remarks"
        };

        for (int c = 0; c < headers.Length; c++)
            sheet.Cell(1, c + 1).Value = headers[c];
        StyleHeaderRow(sheet, 1, headers.Length);

        if (items.Count == 0)
        {
            sheet.Cell(2, 1).Value = "No pending PO / GRN bills in selected date range.";
        }
        else
        {
            for (int i = 0; i < items.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var item = items[i];
                var s = item.SaleItem;
                var r = i + 2;
                if (s.BillDate.Year >= 2000)
                {
                    sheet.Cell(r, 1).Value = s.BillDate;
                    sheet.Cell(r, 1).Style.DateFormat.Format = "dd-MMM-yyyy";
                }
                sheet.Cell(r, 2).Value = item.AgeDays;
                sheet.Cell(r, 3).Value = item.IsOlderThanOneMonth ? "Yes (>1M)" : "No";
                sheet.Cell(r, 4).Value = s.BillRefNo;
                sheet.Cell(r, 5).Value = item.SalespersonDisplay;
                sheet.Cell(r, 6).Value = item.PartyGroupDisplayName;
                sheet.Cell(r, 7).Value = s.PartyName;
                sheet.Cell(r, 8).Value = (double)s.NetSales;
                sheet.Cell(r, 8).Style.NumberFormat.Format = "#,##0.00";
                sheet.Cell(r, 9).Value = item.IsDelivered ? "Delivered" : "Not Delivered";
                sheet.Cell(r, 10).Value = item.RequirementMode.ToDisplayLabel();
                sheet.Cell(r, 11).Value = item.MissingSummary;
                sheet.Cell(r, 12).Value = s.PoNumber;
                sheet.Cell(r, 13).Value = s.GrnNumber;
                if (s.GrnDate.HasValue && s.GrnDate.Value.Year >= 2000)
                {
                    sheet.Cell(r, 14).Value = s.GrnDate.Value;
                    sheet.Cell(r, 14).Style.DateFormat.Format = "dd-MMM-yyyy";
                }
                sheet.Cell(r, 15).Value = s.Remarks;
            }
        }

        var widths = new[] { 14d, 12d, 13d, 16d, 24d, 22d, 34d, 16d, 15d, 18d, 18d, 16d, 16d, 14d, 28d };
        for (int c = 0; c < widths.Length; c++)
            sheet.Column(c + 1).Width = widths[c];
    }

    public async Task<ReportExportResult> ExportWorkbookArchiveAsync(byte[] xlsxBytes, string fileNamePrefix, CancellationToken ct = default)
    {
        if (xlsxBytes == null || xlsxBytes.Length == 0)
            return new ReportExportResult { Success = false, ErrorMessage = "Archive workbook is empty." };

        try
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var safePrefix = string.IsNullOrWhiteSpace(fileNamePrefix) ? "SriIndira_RetentionArchive" : fileNamePrefix.Trim();
            var fileName = $"{safePrefix}_{stamp}.xlsx";
            var outputPath = ResolveOutputPath(fileName);

            await File.WriteAllBytesAsync(outputPath, xlsxBytes, ct);
            return new ReportExportResult
            {
                Success = true,
                FilePath = outputPath,
                FileName = fileName,
                Message = BuildSavedMessage(fileName, outputPath)
            };
        }
        catch (Exception ex)
        {
            Logger.Error("Archive workbook export failed", ex);
            return new ReportExportResult { Success = false, ErrorMessage = $"Archive export failed: {ex.Message}" };
        }
    }

    public async Task<OperationResult> OpenOrShareFileAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return OperationResult.Fail("Exported report file was not found.");

        try
        {
#if WINDOWS
            var opened = await Launcher.Default.OpenAsync(new OpenFileRequest
            {
                Title = Path.GetFileName(filePath),
                File = new ReadOnlyFile(filePath)
            });
            return opened
                ? OperationResult.Ok("Opened exported report.")
                : OperationResult.Fail($"Saved at {filePath}, but no default .xlsx viewer could open automatically.");
#else
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = Path.GetFileName(filePath),
                File = new ShareFile(filePath)
            });
            return OperationResult.Ok("Report shared.");
#endif
        }
        catch (Exception ex)
        {
            Logger.Warning($"OpenOrShareFileAsync error: {ex.Message}");
            return OperationResult.Fail($"Could not open report: {ex.Message}");
        }
    }

    private static void WriteDocumentSheet(
        IXLWorksheet sheet,
        IReadOnlyList<SaleDocumentTrackingItem> items,
        CancellationToken ct)
    {
        var headers = new[]
        {
            "Age (Days)", "Over 1 Month", "Bill Date", "Bill Ref No", "Party Group",
            "Location / Branch", "Salesperson", "Bill Amount (INR)", "Requirement Rule",
            "Stock Delivered", "Status", "PO Number", "GRN Number", "GRN Date", "GRN Amount (INR)"
        };

        for (int c = 0; c < headers.Length; c++)
            sheet.Cell(1, c + 1).Value = headers[c];
        StyleHeaderRow(sheet, 1, headers.Length);

        for (int i = 0; i < items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var item = items[i];
            var sale = item.SaleItem;
            var r = i + 2;

            sheet.Cell(r, 1).Value = item.AgeDays;
            sheet.Cell(r, 2).Value = item.IsOlderThanOneMonth ? "Yes" : "No";
            sheet.Cell(r, 3).Value = sale.BillDate.ToString("dd-MMM-yyyy");
            sheet.Cell(r, 4).Value = sale.BillRefNo;
            sheet.Cell(r, 5).Value = item.PartyGroupDisplayName;
            sheet.Cell(r, 6).Value = item.LocationDisplay;
            sheet.Cell(r, 7).Value = item.SalespersonDisplay;
            sheet.Cell(r, 8).Value = (double)sale.NetSales;
            sheet.Cell(r, 8).Style.NumberFormat.Format = "#,##0.00";
            sheet.Cell(r, 9).Value = item.RequirementLabel;
            sheet.Cell(r, 10).Value = item.IsDelivered ? "Delivered" : "Awaiting Delivery";
            sheet.Cell(r, 11).Value = item.CollectionStateLabel;
            sheet.Cell(r, 12).Value = sale.PoNumber;
            sheet.Cell(r, 13).Value = sale.GrnNumber;
            sheet.Cell(r, 14).Value = sale.GrnDate.HasValue ? sale.GrnDate.Value.ToString("dd-MMM-yyyy") : string.Empty;
            if (sale.GrnAmount.HasValue)
            {
                sheet.Cell(r, 15).Value = (double)sale.GrnAmount.Value;
                sheet.Cell(r, 15).Style.NumberFormat.Format = "#,##0.00";
            }
        }

        var widths = new[] { 12d, 14d, 14d, 16d, 26d, 24d, 22d, 16d, 18d, 18d, 22d, 16d, 16d, 14d, 16d };
        for (int c = 0; c < widths.Length; c++)
            sheet.Column(c + 1).Width = widths[c];
    }

    private static void StyleHeaderRow(IXLWorksheet sheet, int row, int columnCount)
    {
        var range = sheet.Range(row, 1, row, columnCount);
        range.Style.Font.Bold = true;
        range.Style.Fill.BackgroundColor = XLColor.FromArgb(0x0F, 0x76, 0x6E);
        range.Style.Font.FontColor = XLColor.White;
    }

    private static string ResolveOutputPath(string fileName)
    {
#if WINDOWS
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var downloads = string.IsNullOrWhiteSpace(userProfile)
            ? string.Empty
            : Path.Combine(userProfile, "Downloads");

        if (!string.IsNullOrWhiteSpace(downloads) && Directory.Exists(downloads))
            return Path.Combine(downloads, fileName);

        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (!string.IsNullOrWhiteSpace(docs) && Directory.Exists(docs))
            return Path.Combine(docs, fileName);
#endif
        var dir = FileSystem.CacheDirectory;
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, fileName);
    }

    private static string BuildSavedMessage(string fileName, string fullPath) =>
#if WINDOWS
        $"Saved report to {fullPath}";
#else
        $"Exported {fileName} ({fullPath})";
#endif
}
