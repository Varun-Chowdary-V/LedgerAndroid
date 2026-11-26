namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;

public interface IWorkbookValidator
{
    ValidationResult Validate(Workbook workbook, PaymentStatus paymentStatus, bool allowPartialDailySheets = false);
}

public sealed class ValidationResult
{
    public bool IsValid { get; set; }
    public string? ErrorMessage { get; set; }
    public List<string> Warnings { get; set; } = default;
}