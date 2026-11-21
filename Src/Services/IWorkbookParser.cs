namespace LedgerAndroid.Src.Services;

using LedgerAndroid.Src.Models;

public interface IWorkbookParser
{
    Task<Workbook> ParseAsync(Stream workbookStream, CancellationToken ct = default);
}