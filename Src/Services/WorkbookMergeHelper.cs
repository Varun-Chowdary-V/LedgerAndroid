using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.Services;

public sealed class WorkbookMergeOutput
{
    public required Workbook MergedWorkbook { get; init; }
    public int AddedSalesCount { get; init; }
    public int UpdatedSalesCount { get; init; }
    public int PreservedSalesCount { get; init; }
    public int AddedReturnsCount { get; init; }
    public int UpdatedReturnsCount { get; init; }
    public int AddedAmendmentsCount { get; init; }
    public int UpdatedAmendmentsCount { get; init; }
    public int DuplicatesRemovedCount { get; init; }
}

/// <summary>
/// Merges incremental daily/weekly Excel uploads, deduplicates records, partitions old data
/// by Admin retention policy, compresses/decompresses GZip archives, and serializes workbooks.
/// </summary>
public static class WorkbookMergeHelper
{
    private static readonly JsonSerializerOptions ArchiveJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static void NormalizeMissingMonths(Workbook workbook)
    {
        foreach (var s in workbook.Sales)
        {
            if (string.IsNullOrWhiteSpace(s.Month) && s.BillDate.Year >= 2000)
                s.Month = s.BillDate.ToString("MMM-yyyy", CultureInfo.InvariantCulture).ToUpperInvariant();
        }

        foreach (var r in workbook.Returns)
        {
            if (string.IsNullOrWhiteSpace(r.Month) && r.BillDate.Year >= 2000)
                r.Month = r.BillDate.ToString("MMM-yyyy", CultureInfo.InvariantCulture).ToUpperInvariant();
        }
    }

    public static int DeduplicateWorkbook(Workbook workbook)
    {
        var (sales, removedSales) = DeduplicateSales(workbook.Sales);
        var (returns, removedReturns) = DeduplicateReturns(workbook.Returns);
        var (amendments, removedAmendments) = DeduplicateAmendments(workbook.Amendments);

        workbook.Sales = sales;
        workbook.Returns = returns;
        workbook.Amendments = amendments;

        return removedSales + removedReturns + removedAmendments;
    }

    public static WorkbookMergeOutput MergeWorkbooks(Workbook existing, Workbook incoming, bool deduplicate = true)
    {
        int removedFromSources = 0;

        List<Sale> existingSales = existing.Sales;
        List<Return> existingReturns = existing.Returns;
        List<Amendment> existingAmendments = existing.Amendments;

        List<Sale> incomingSales = incoming.Sales;
        List<Return> incomingReturns = incoming.Returns;
        List<Amendment> incomingAmendments = incoming.Amendments;

        if (deduplicate)
        {
            int rs1, rr1, ra1, rs2, rr2, ra2;
            (existingSales, rs1) = DeduplicateSales(existingSales);
            (existingReturns, rr1) = DeduplicateReturns(existingReturns);
            (existingAmendments, ra1) = DeduplicateAmendments(existingAmendments);

            (incomingSales, rs2) = DeduplicateSales(incomingSales);
            (incomingReturns, rr2) = DeduplicateReturns(incomingReturns);
            (incomingAmendments, ra2) = DeduplicateAmendments(incomingAmendments);

            removedFromSources = rs1 + rr1 + ra1 + rs2 + rr2 + ra2;
        }

        var (mergedSales, addedSales, updatedSales) = MergeSales(existingSales, incomingSales, deduplicate);
        var (mergedReturns, addedReturns, updatedReturns) = MergeReturns(existingReturns, incomingReturns, deduplicate);
        var (mergedAmendments, addedAmendments, updatedAmendments) = MergeAmendments(existingAmendments, incomingAmendments, deduplicate);

        var preservedSales = Math.Max(0, existingSales.Count - updatedSales);

        var merged = new Workbook
        {
            Sales = mergedSales,
            SalesHistory = new List<Sale>(),
            Returns = mergedReturns,
            Amendments = mergedAmendments,
            LoadedAt = DateTime.UtcNow,
            IsValid = true
        };

        return new WorkbookMergeOutput
        {
            MergedWorkbook = merged,
            AddedSalesCount = addedSales,
            UpdatedSalesCount = updatedSales,
            PreservedSalesCount = preservedSales,
            AddedReturnsCount = addedReturns,
            UpdatedReturnsCount = updatedReturns,
            AddedAmendmentsCount = addedAmendments,
            UpdatedAmendmentsCount = updatedAmendments,
            DuplicatesRemovedCount = removedFromSources
        };
    }

    public static (Workbook Retained, Workbook Expired) PartitionByRetention(Workbook source, DateTime cutoffDate)
    {
        var cutoff = cutoffDate.Date;

        bool IsExpired(DateTime billDate) => billDate.Year >= 2000 && billDate.Date < cutoff;

        var retained = new Workbook
        {
            Sales = source.Sales.Where(s => !IsExpired(s.BillDate)).Select(CloneSale).ToList(),
            SalesHistory = new List<Sale>(),
            Returns = source.Returns.Where(r => !IsExpired(r.BillDate)).Select(CloneReturn).ToList(),
            Amendments = source.Amendments.Where(a => !IsExpired(a.BillDate)).Select(CloneAmendment).ToList(),
            LoadedAt = source.LoadedAt,
            IsValid = true
        };

        var expired = new Workbook
        {
            Sales = source.Sales.Where(s => IsExpired(s.BillDate)).Select(CloneSale).ToList(),
            SalesHistory = new List<Sale>(),
            Returns = source.Returns.Where(r => IsExpired(r.BillDate)).Select(CloneReturn).ToList(),
            Amendments = source.Amendments.Where(a => IsExpired(a.BillDate)).Select(CloneAmendment).ToList(),
            LoadedAt = DateTime.UtcNow,
            IsValid = true
        };

        return (retained, expired);
    }

    public static byte[] CompressWorkbookArchive(Workbook archive, out long uncompressedBytes)
    {
        var json = JsonSerializer.Serialize(archive, ArchiveJsonOptions);
        var raw = Encoding.UTF8.GetBytes(json);
        uncompressedBytes = raw.LongLength;

        using var ms = new MemoryStream();
        using (var gzip = new GZipStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            gzip.Write(raw, 0, raw.Length);
        }
        return ms.ToArray();
    }

    public static Workbook? DecompressWorkbookArchive(byte[]? gzipBytes)
    {
        if (gzipBytes == null || gzipBytes.Length == 0)
            return null;

        try
        {
            using var input = new MemoryStream(gzipBytes);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gzip.CopyTo(output);
            var json = Encoding.UTF8.GetString(output.ToArray());
            var wb = JsonSerializer.Deserialize<Workbook>(json, ArchiveJsonOptions);
            if (wb != null)
            {
                wb.Sales ??= new List<Sale>();
                wb.SalesHistory ??= new List<Sale>();
                wb.Returns ??= new List<Return>();
                wb.Amendments ??= new List<Amendment>();
                wb.IsValid = true;
            }
            return wb;
        }
        catch (Exception ex)
        {
            Logger.Warning($"Failed to decompress retention archive: {ex.Message}");
            return null;
        }
    }

    public static byte[] SerializeToXlsxBytes(Workbook workbook)
    {
        using var xl = new XLWorkbook();

        WriteSalesSheet(xl, workbook.Sales);
        WriteReturnsSheet(xl, workbook.Returns);
        WriteAmendmentsSheet(xl, workbook.Amendments);

        using var ms = new MemoryStream();
        xl.SaveAs(ms);
        return ms.ToArray();
    }

    private static (List<Sale> Items, int RemovedCount) DeduplicateSales(IReadOnlyList<Sale> source)
    {
        var list = new List<Sale>(source.Count);
        var byKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int removed = 0;

        foreach (var raw in source)
        {
            var s = CloneSale(raw);
            var key = BuildSaleKey(s);
            if (byKey.TryGetValue(key, out var existingIdx))
            {
                list[existingIdx] = MergeSaleRecord(list[existingIdx], s);
                removed++;
            }
            else
            {
                byKey[key] = list.Count;
                list.Add(s);
            }
        }

        return (list, removed);
    }

    private static (List<Return> Items, int RemovedCount) DeduplicateReturns(IReadOnlyList<Return> source)
    {
        var list = new List<Return>(source.Count);
        var byKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int removed = 0;

        foreach (var raw in source)
        {
            var r = CloneReturn(raw);
            var key = BuildReturnKey(r);
            if (byKey.TryGetValue(key, out var existingIdx))
            {
                list[existingIdx] = MergeReturnRecord(list[existingIdx], r);
                removed++;
            }
            else
            {
                byKey[key] = list.Count;
                list.Add(r);
            }
        }

        return (list, removed);
    }

    private static (List<Amendment> Items, int RemovedCount) DeduplicateAmendments(IReadOnlyList<Amendment> source)
    {
        var list = new List<Amendment>(source.Count);
        var byKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int removed = 0;

        foreach (var raw in source)
        {
            var a = CloneAmendment(raw);
            var key = BuildAmendmentKey(a);
            if (byKey.TryGetValue(key, out var existingIdx))
            {
                list[existingIdx] = MergeAmendmentRecord(list[existingIdx], a);
                removed++;
            }
            else
            {
                byKey[key] = list.Count;
                list.Add(a);
            }
        }

        return (list, removed);
    }

    private static (List<Sale> Items, int Added, int Updated) MergeSales(
        IReadOnlyList<Sale> existing,
        IReadOnlyList<Sale> incoming,
        bool deduplicate)
    {
        var merged = new List<Sale>(existing.Count + incoming.Count);
        var indexMap = new Dictionary<(string Key, int Occur), int>();
        var existingCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var s in existing)
        {
            var key = BuildSaleKey(s);
            int occur = 0;
            if (!deduplicate)
            {
                existingCounts.TryGetValue(key, out occur);
                existingCounts[key] = occur + 1;
            }

            if (!indexMap.ContainsKey((key, occur)))
            {
                indexMap[(key, occur)] = merged.Count;
                merged.Add(CloneSale(s));
            }
        }

        int added = 0;
        int updated = 0;
        var incomingCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var s in incoming)
        {
            var key = BuildSaleKey(s);
            int occur = 0;
            if (!deduplicate)
            {
                incomingCounts.TryGetValue(key, out occur);
                incomingCounts[key] = occur + 1;
            }

            if (indexMap.TryGetValue((key, occur), out var targetIdx))
            {
                merged[targetIdx] = MergeSaleRecord(merged[targetIdx], s);
                updated++;
            }
            else
            {
                indexMap[(key, occur)] = merged.Count;
                merged.Add(CloneSale(s));
                added++;
            }
        }

        var ordered = merged.OrderByDescending(s => s.BillDate).ToList();
        return (ordered, added, updated);
    }

    private static (List<Return> Items, int Added, int Updated) MergeReturns(
        IReadOnlyList<Return> existing,
        IReadOnlyList<Return> incoming,
        bool deduplicate)
    {
        var merged = new List<Return>(existing.Count + incoming.Count);
        var indexMap = new Dictionary<(string Key, int Occur), int>();
        var existingCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var r in existing)
        {
            var key = BuildReturnKey(r);
            int occur = 0;
            if (!deduplicate)
            {
                existingCounts.TryGetValue(key, out occur);
                existingCounts[key] = occur + 1;
            }

            if (!indexMap.ContainsKey((key, occur)))
            {
                indexMap[(key, occur)] = merged.Count;
                merged.Add(CloneReturn(r));
            }
        }

        int added = 0;
        int updated = 0;
        var incomingCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var r in incoming)
        {
            var key = BuildReturnKey(r);
            int occur = 0;
            if (!deduplicate)
            {
                incomingCounts.TryGetValue(key, out occur);
                incomingCounts[key] = occur + 1;
            }

            if (indexMap.TryGetValue((key, occur), out var targetIdx))
            {
                merged[targetIdx] = MergeReturnRecord(merged[targetIdx], r);
                updated++;
            }
            else
            {
                indexMap[(key, occur)] = merged.Count;
                merged.Add(CloneReturn(r));
                added++;
            }
        }

        var ordered = merged.OrderByDescending(r => r.BillDate).ToList();
        return (ordered, added, updated);
    }

    private static (List<Amendment> Items, int Added, int Updated) MergeAmendments(
        IReadOnlyList<Amendment> existing,
        IReadOnlyList<Amendment> incoming,
        bool deduplicate)
    {
        var merged = new List<Amendment>(existing.Count + incoming.Count);
        var indexMap = new Dictionary<(string Key, int Occur), int>();
        var existingCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var a in existing)
        {
            var key = BuildAmendmentKey(a);
            int occur = 0;
            if (!deduplicate)
            {
                existingCounts.TryGetValue(key, out occur);
                existingCounts[key] = occur + 1;
            }

            if (!indexMap.ContainsKey((key, occur)))
            {
                indexMap[(key, occur)] = merged.Count;
                merged.Add(CloneAmendment(a));
            }
        }

        int added = 0;
        int updated = 0;
        var incomingCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var a in incoming)
        {
            var key = BuildAmendmentKey(a);
            int occur = 0;
            if (!deduplicate)
            {
                incomingCounts.TryGetValue(key, out occur);
                incomingCounts[key] = occur + 1;
            }

            if (indexMap.TryGetValue((key, occur), out var targetIdx))
            {
                merged[targetIdx] = MergeAmendmentRecord(merged[targetIdx], a);
                updated++;
            }
            else
            {
                indexMap[(key, occur)] = merged.Count;
                merged.Add(CloneAmendment(a));
                added++;
            }
        }

        var ordered = merged.OrderByDescending(a => a.BillDate).ToList();
        return (ordered, added, updated);
    }

    private static string BuildSaleKey(Sale s)
    {
        var cleanRef = (s.BillRefNo ?? string.Empty).Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(cleanRef))
            return $"{cleanRef}|{s.BillDate:yyyyMMdd}";

        var cleanParty = (s.PartyName ?? string.Empty).Trim().ToUpperInvariant();
        return $"__NOREF__|{cleanParty}|{s.BillDate:yyyyMMdd}|{s.NetSales:F2}";
    }

    private static string BuildReturnKey(Return r)
    {
        var cleanRef = (r.BillRefNo ?? string.Empty).Trim().ToUpperInvariant();
        var amt = Math.Round(Math.Abs(r.NetSales), 2);
        if (!string.IsNullOrEmpty(cleanRef))
            return $"{cleanRef}|{r.BillDate:yyyyMMdd}|{amt:F2}";

        var cleanParty = (r.PartyName ?? string.Empty).Trim().ToUpperInvariant();
        return $"__NOREF__|{cleanParty}|{r.BillDate:yyyyMMdd}|{amt:F2}";
    }

    private static string BuildAmendmentKey(Amendment a)
    {
        var cleanRef = (a.BillRefNo ?? string.Empty).Trim().ToUpperInvariant();
        var cleanText = (a.AmendmentText ?? string.Empty).Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(cleanRef))
            return $"{cleanRef}|{a.BillDate:yyyyMMdd}|{cleanText}";

        var cleanParty = (a.PartyName ?? string.Empty).Trim().ToUpperInvariant();
        return $"__NOREF__|{cleanParty}|{a.BillDate:yyyyMMdd}|{a.NetSales:F2}|{cleanText}";
    }

    private static Sale MergeSaleRecord(Sale ex, Sale inc)
    {
        // Guard against a zero-amount cancelled/dummy duplicate overwriting a valid billed party/amount.
        bool preferIncomingIdentity = inc.NetSales != 0 || ex.NetSales == 0;
        var primary = preferIncomingIdentity ? inc : ex;
        var secondary = preferIncomingIdentity ? ex : inc;

        var billDate = primary.BillDate.Year >= 2000 ? primary.BillDate : secondary.BillDate;
        var poNumber = !string.IsNullOrWhiteSpace(inc.PoNumber) ? inc.PoNumber.Trim() : ex.PoNumber;
        var grnNumber = !string.IsNullOrWhiteSpace(inc.GrnNumber) ? inc.GrnNumber.Trim() : ex.GrnNumber;
        var grnDate = inc.GrnDate ?? ex.GrnDate;
        var grnAmount = inc.GrnAmount ?? ex.GrnAmount;

        var delivery = (ex.DeliveryStatus == DeliveryStatus.Delivered || inc.DeliveryStatus == DeliveryStatus.Delivered)
            ? DeliveryStatus.Delivered
            : (inc.DeliveryStatus != DeliveryStatus.Unknown ? inc.DeliveryStatus : ex.DeliveryStatus);

        var grnRequired = (ex.GrnRequired == GrnRequired.Yes ||
                           inc.GrnRequired == GrnRequired.Yes ||
                           !string.IsNullOrWhiteSpace(poNumber) ||
                           !string.IsNullOrWhiteSpace(grnNumber))
            ? GrnRequired.Yes
            : (inc.GrnRequired != GrnRequired.Unknown ? inc.GrnRequired : ex.GrnRequired);

        var hasIncomingDirectPayment = inc.HasDirectPaymentRecorded;
        var paymentDate = hasIncomingDirectPayment ? inc.PaymentDate : ex.PaymentDate;
        var paymentAmount = hasIncomingDirectPayment ? inc.PaymentAmount : ex.PaymentAmount;

        return new Sale
        {
            Month = !string.IsNullOrWhiteSpace(primary.Month) ? primary.Month : secondary.Month,
            SalespersonRaw = !string.IsNullOrWhiteSpace(primary.SalespersonRaw) ? primary.SalespersonRaw : secondary.SalespersonRaw,
            SalespersonId = !string.IsNullOrWhiteSpace(primary.SalespersonId) ? primary.SalespersonId : secondary.SalespersonId,
            BillDate = billDate,
            BillRefNo = !string.IsNullOrWhiteSpace(primary.BillRefNo) ? primary.BillRefNo : secondary.BillRefNo,
            PartyName = !string.IsNullOrWhiteSpace(primary.PartyName) ? primary.PartyName : secondary.PartyName,
            PartyId = !string.IsNullOrWhiteSpace(primary.PartyId) ? primary.PartyId : secondary.PartyId,
            NetSales = primary.NetSales != 0 ? primary.NetSales : secondary.NetSales,
            CrAdj = primary.CrAdj != 0 ? primary.CrAdj : secondary.CrAdj,
            DeliveryStatus = delivery,
            GrnRequired = grnRequired,
            GrnNumber = grnNumber,
            GrnDate = grnDate,
            GrnAmount = grnAmount,
            PoNumber = poNumber,
            PaymentDate = paymentDate,
            PaymentAmount = paymentAmount,
            Damage = inc.Damage ?? ex.Damage,
            Remarks = !string.IsNullOrWhiteSpace(inc.Remarks) ? inc.Remarks : ex.Remarks,
            IsDuplicateBillRef = false
        };
    }

    private static Return MergeReturnRecord(Return ex, Return inc)
    {
        var amount = inc.NetSales != 0 ? -Math.Abs(inc.NetSales) : -Math.Abs(ex.NetSales);
        return new Return
        {
            Month = !string.IsNullOrWhiteSpace(inc.Month) ? inc.Month : ex.Month,
            SalespersonRaw = !string.IsNullOrWhiteSpace(inc.SalespersonRaw) ? inc.SalespersonRaw : ex.SalespersonRaw,
            SalespersonId = !string.IsNullOrWhiteSpace(inc.SalespersonId) ? inc.SalespersonId : ex.SalespersonId,
            BillDate = inc.BillDate.Year >= 2000 ? inc.BillDate : ex.BillDate,
            BillRefNo = !string.IsNullOrWhiteSpace(inc.BillRefNo) ? inc.BillRefNo : ex.BillRefNo,
            PartyName = !string.IsNullOrWhiteSpace(inc.PartyName) ? inc.PartyName : ex.PartyName,
            PartyId = !string.IsNullOrWhiteSpace(inc.PartyId) ? inc.PartyId : ex.PartyId,
            NetSales = amount,
            Reason = !string.IsNullOrWhiteSpace(inc.Reason) ? inc.Reason : ex.Reason
        };
    }

    private static Amendment MergeAmendmentRecord(Amendment ex, Amendment inc) => new()
    {
        BillDate = inc.BillDate.Year >= 2000 ? inc.BillDate : ex.BillDate,
        BillRefNo = !string.IsNullOrWhiteSpace(inc.BillRefNo) ? inc.BillRefNo : ex.BillRefNo,
        PartyName = !string.IsNullOrWhiteSpace(inc.PartyName) ? inc.PartyName : ex.PartyName,
        PartyId = !string.IsNullOrWhiteSpace(inc.PartyId) ? inc.PartyId : ex.PartyId,
        NetSales = inc.NetSales != 0 ? inc.NetSales : ex.NetSales,
        AmendmentText = !string.IsNullOrWhiteSpace(inc.AmendmentText) ? inc.AmendmentText : ex.AmendmentText
    };

    private static Sale CloneSale(Sale s) => new()
    {
        Month = s.Month,
        SalespersonRaw = s.SalespersonRaw,
        SalespersonId = s.SalespersonId,
        BillDate = s.BillDate,
        BillRefNo = s.BillRefNo,
        PartyName = s.PartyName,
        PartyId = s.PartyId,
        NetSales = s.NetSales,
        CrAdj = s.CrAdj,
        DeliveryStatus = s.DeliveryStatus,
        GrnRequired = s.GrnRequired,
        GrnNumber = s.GrnNumber,
        GrnDate = s.GrnDate,
        GrnAmount = s.GrnAmount,
        PoNumber = s.PoNumber,
        PaymentDate = s.PaymentDate,
        PaymentAmount = s.PaymentAmount,
        Damage = s.Damage,
        Remarks = s.Remarks,
        IsDuplicateBillRef = s.IsDuplicateBillRef
    };

    private static Return CloneReturn(Return r) => new()
    {
        Month = r.Month,
        SalespersonRaw = r.SalespersonRaw,
        SalespersonId = r.SalespersonId,
        BillDate = r.BillDate,
        BillRefNo = r.BillRefNo,
        PartyName = r.PartyName,
        PartyId = r.PartyId,
        NetSales = -Math.Abs(r.NetSales),
        Reason = r.Reason
    };

    private static Amendment CloneAmendment(Amendment a) => new()
    {
        BillDate = a.BillDate,
        BillRefNo = a.BillRefNo,
        PartyName = a.PartyName,
        PartyId = a.PartyId,
        NetSales = a.NetSales,
        AmendmentText = a.AmendmentText
    };

    private static void WriteSalesSheet(XLWorkbook xl, IReadOnlyList<Sale> sales)
    {
        var sheet = xl.Worksheets.Add(Constants.SalesSheetName);
        var headers = new[]
        {
            "Month", "Salesperson Name", "Salesperson ID", "Bill Date", "BillRefNo",
            "Party Name", "Net Sales", "CR Adj", "Delivery Status", "GRN Required",
            "GRN Number", "GRN Date", "GRN Amount", "PO Number", "Payment Date",
            "Payment Amount", "Damage", "Remarks"
        };

        for (int c = 0; c < headers.Length; c++)
            sheet.Cell(1, c + 1).Value = headers[c];

        for (int i = 0; i < sales.Count; i++)
        {
            var s = sales[i];
            var r = i + 2;
            var month = string.IsNullOrWhiteSpace(s.Month) && s.BillDate.Year >= 2000
                ? s.BillDate.ToString("MMM-yyyy", CultureInfo.InvariantCulture).ToUpperInvariant()
                : s.Month;

            sheet.Cell(r, 1).Value = month;
            sheet.Cell(r, 2).Value = string.IsNullOrWhiteSpace(s.SalespersonRaw) ? s.SalespersonId : s.SalespersonRaw;
            sheet.Cell(r, 3).Value = s.SalespersonId;
            if (s.BillDate.Year >= 1900)
            {
                sheet.Cell(r, 4).Value = s.BillDate.Date;
                sheet.Cell(r, 4).Style.DateFormat.Format = "dd-MMM-yyyy";
            }
            sheet.Cell(r, 5).Value = s.BillRefNo;
            sheet.Cell(r, 6).Value = s.PartyName;
            sheet.Cell(r, 7).Value = (double)s.NetSales;
            sheet.Cell(r, 8).Value = (double)s.CrAdj;
            sheet.Cell(r, 9).Value = s.DeliveryStatus == DeliveryStatus.Unknown ? string.Empty : s.DeliveryStatus.ToDisplayString();
            sheet.Cell(r, 10).Value = s.GrnRequired == GrnRequired.Unknown ? string.Empty : s.GrnRequired.ToDisplayString();
            sheet.Cell(r, 11).Value = s.GrnNumber;
            if (s.GrnDate.HasValue && s.GrnDate.Value.Year >= 1900)
            {
                sheet.Cell(r, 12).Value = s.GrnDate.Value.Date;
                sheet.Cell(r, 12).Style.DateFormat.Format = "dd-MMM-yyyy";
            }
            if (s.GrnAmount.HasValue)
                sheet.Cell(r, 13).Value = (double)s.GrnAmount.Value;
            sheet.Cell(r, 14).Value = s.PoNumber;
            if (s.PaymentDate.HasValue && s.PaymentDate.Value.Year >= 1900)
            {
                sheet.Cell(r, 15).Value = s.PaymentDate.Value.Date;
                sheet.Cell(r, 15).Style.DateFormat.Format = "dd-MMM-yyyy";
            }
            if (s.PaymentAmount.HasValue)
                sheet.Cell(r, 16).Value = (double)s.PaymentAmount.Value;
            if (s.Damage.HasValue)
                sheet.Cell(r, 17).Value = (double)s.Damage.Value;
            sheet.Cell(r, 18).Value = s.Remarks;
        }

        var widths = new[] { 12d, 24d, 14d, 14d, 16d, 30d, 14d, 12d, 16d, 14d, 16d, 14d, 14d, 16d, 14d, 14d, 12d, 22d };
        for (int c = 0; c < widths.Length; c++)
            sheet.Column(c + 1).Width = widths[c];
    }

    private static void WriteReturnsSheet(XLWorkbook xl, IReadOnlyList<Return> returns)
    {
        var sheet = xl.Worksheets.Add(Constants.ReturnSheetName);
        var headers = new[]
        {
            "Month", "Salesperson Name", "Salesperson ID", "Bill Date",
            "BillRefNo", "Party Name", "Net Sales", "Reason"
        };

        for (int c = 0; c < headers.Length; c++)
            sheet.Cell(1, c + 1).Value = headers[c];

        for (int i = 0; i < returns.Count; i++)
        {
            var ret = returns[i];
            var r = i + 2;
            var month = string.IsNullOrWhiteSpace(ret.Month) && ret.BillDate.Year >= 2000
                ? ret.BillDate.ToString("MMM-yyyy", CultureInfo.InvariantCulture).ToUpperInvariant()
                : ret.Month;

            sheet.Cell(r, 1).Value = month;
            sheet.Cell(r, 2).Value = string.IsNullOrWhiteSpace(ret.SalespersonRaw) ? ret.SalespersonId : ret.SalespersonRaw;
            sheet.Cell(r, 3).Value = ret.SalespersonId;
            if (ret.BillDate.Year >= 1900)
            {
                sheet.Cell(r, 4).Value = ret.BillDate.Date;
                sheet.Cell(r, 4).Style.DateFormat.Format = "dd-MMM-yyyy";
            }
            sheet.Cell(r, 5).Value = ret.BillRefNo;
            sheet.Cell(r, 6).Value = ret.PartyName;
            sheet.Cell(r, 7).Value = (double)(-Math.Abs(ret.NetSales));
            sheet.Cell(r, 8).Value = ret.Reason;
        }

        var widths = new[] { 12d, 24d, 14d, 14d, 16d, 30d, 14d, 26d };
        for (int c = 0; c < widths.Length; c++)
            sheet.Column(c + 1).Width = widths[c];
    }

    private static void WriteAmendmentsSheet(XLWorkbook xl, IReadOnlyList<Amendment> amendments)
    {
        var sheet = xl.Worksheets.Add(Constants.AmendmentSheetName);
        sheet.Cell(1, 2).Value = "Bill Date";
        sheet.Cell(1, 3).Value = "BillRefNo";
        sheet.Cell(1, 4).Value = "Party Name";
        sheet.Cell(1, 5).Value = "Net Sales";
        sheet.Cell(1, 6).Value = "Amendment";

        for (int i = 0; i < amendments.Count; i++)
        {
            var a = amendments[i];
            var r = i + 2;
            if (a.BillDate.Year >= 1900)
            {
                sheet.Cell(r, 2).Value = a.BillDate.Date;
                sheet.Cell(r, 2).Style.DateFormat.Format = "dd-MMM-yyyy";
            }
            sheet.Cell(r, 3).Value = a.BillRefNo;
            sheet.Cell(r, 4).Value = a.PartyName;
            sheet.Cell(r, 5).Value = (double)a.NetSales;
            sheet.Cell(r, 6).Value = a.AmendmentText;
        }

        var widths = new[] { 8d, 14d, 16d, 30d, 14d, 28d };
        for (int c = 0; c < widths.Length; c++)
            sheet.Column(c + 1).Width = widths[c];
    }
}
