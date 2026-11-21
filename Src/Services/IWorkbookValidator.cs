namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;

public interface IWorkbookValidator
{
    ValidationResult Validate(Workbook workbook);
}

public sealed class ValidationResult
{
    public bool IsValid { get; init; }
    public string? ErrorMessage { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}