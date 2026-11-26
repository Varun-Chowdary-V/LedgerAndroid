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
