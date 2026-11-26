namespace LedgerAndroid.Src.Services;

using ClosedXML.Excel;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;

public sealed class WorkbookValidator : IWorkbookValidator
{
    public ValidationResult Validate(Workbook workbook, PaymentStatus paymentStatus, bool allowPartialDailySheets = false)
    {
        var result = new ValidationResult { IsValid = true };

        // Check required sheets exist (Sales History option disabled)
        var requiredSheets = new[] { Constants.SalesSheetName, /* Constants.SalesHistorySheetName, */ Constants.ReturnSheetName, Constants.AmendmentSheetName };

        if (allowPartialDailySheets)
        {
            if (workbook.Sales.Count == 0 && workbook.Returns.Count == 0 && workbook.Amendments.Count == 0)
            {
                result.IsValid = false;
                result.ErrorMessage = "Workbook must contain at least one row in Sales, RETURN, or Amindment sheets.";
                return result;
            }
        }
        else if (workbook.Sales.Count == 0 /* && workbook.SalesHistory.Count == 0 */)
        {
            result.IsValid = false;
            result.ErrorMessage = "Workbook must contain data in the Sales sheet";
            return result;
        }

        // Validate Sales sheet columns if present
        if (workbook.Sales.Count > 0)
        {
            var firstSale = workbook.Sales.First();
            // Check required fields exist
            if (string.IsNullOrWhiteSpace(firstSale.Month))
            {
                result.IsValid = false;
                result.ErrorMessage = "Sales sheet is missing required 'Month' column";
                return result;
            }
        }

        // Validate Returns sheet if present
        if (workbook.Returns.Count > 0)
        {
            var firstReturn = workbook.Returns.First();
            if (string.IsNullOrWhiteSpace(firstReturn.Month))
            {
                result.IsValid = false;
                result.ErrorMessage = "Returns sheet is missing required 'Month' column";
                return result;
            }
        }

        // Validate Amendments sheet if present
        if (workbook.Amendments.Count > 0)
        {
            var firstAmendment = workbook.Amendments.First();
            if (string.IsNullOrWhiteSpace(firstAmendment.BillRefNo))
            {
                result.IsValid = false;
                result.ErrorMessage = "Amendments sheet is missing required 'BillRefNo' column";
                return result;
            }
        }

        result.Warnings = new List<string>();

        // Warn if most payment statuses are Not Recorded
        var totalBills = workbook.Sales.Count /* + workbook.SalesHistory.Count */ + workbook.Returns.Count;
        var paidBills = workbook.Sales.Count(s => s.PaymentStatus == PaymentStatus.Paid)
                      /* + workbook.SalesHistory.Count(s => s.PaymentStatus == PaymentStatus.Paid) */;

        if (totalBills > 0 && (paidBills / totalBills) < 0.01m)
        {
            result.Warnings.Add("Most bills have Payment / GRN Status 'Not Recorded'. Record a GRN (or Payment Date + Amount for non-GRN bills) to mark 'Paid'.");
        }

        return result;
    }

}