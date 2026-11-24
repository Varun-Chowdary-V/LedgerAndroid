namespace LedgerAndroid.Src.Models;

public sealed class OperationResult
{
    public bool Success { get; init; }
    public string? Message { get; init; }
    public string? ErrorMessage { get; init; }

    public static OperationResult Ok(string message = "Operation completed successfully.") =>
        new() { Success = true, Message = message };

    public static OperationResult Fail(string error) =>
        new() { Success = false, ErrorMessage = error };
}
