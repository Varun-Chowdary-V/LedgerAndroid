namespace LedgerAndroid.Src.Models;

public sealed class Party
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string DisplayWithId => string.IsNullOrWhiteSpace(Name) ? Id : $"{Id} - {Name}";
}
