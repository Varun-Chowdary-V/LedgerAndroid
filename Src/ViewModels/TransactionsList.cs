using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.ViewModels;

public enum TransactionType
{
    Sales,
    Returns,
    Amendments
}

/// <summary>One display row in the transactions list (sale, return or amendment).</summary>
public sealed record TransactionRow(string Title, string Subtitle, string Detail, string AmountDisplay)
{
    public bool HasDetail => !string.IsNullOrWhiteSpace(Detail);
}

/// <summary>
/// Transactions list shown at the bottom of the dashboards, filtered by type
/// (Sales / Returns / Amendments), by the dashboard's period and (optionally) by salesperson.
/// Bind to <c>TransactionsView</c>. Call <see cref="ReloadAsync"/> whenever the period/salesperson changes.
/// </summary>
public sealed class TransactionsList : INotifyPropertyChanged
{
    private const int PageSize = 25;
    private static readonly CultureInfo India = new("en-IN");

    private readonly ISalesService _salesService;
    private readonly Func<(DateTime? From, DateTime? To)> _range;
    private readonly Func<string?> _salesperson;

    private TransactionType _type = TransactionType.Sales;
    private int _page = 1;
    private int _version;                       // guards against out-of-order async results
    private List<Amendment>? _amendmentCache;   // amendments matched to a salesperson's bills
    private bool _isLoading;
    private bool _hasMore;
    private string _summary = string.Empty;
    private string? _error;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<TransactionRow> Items { get; } = new();

    public ICommand SelectSalesCommand { get; }
    public ICommand SelectReturnsCommand { get; }
    public ICommand SelectAmendmentsCommand { get; }
    public ICommand LoadMoreCommand { get; }

    /// <param name="salespersonProvider">Canonical salesperson to restrict to, or null for everyone (admin).</param>
    public TransactionsList(
        ISalesService salesService,
        Func<(DateTime? From, DateTime? To)> rangeProvider,
        Func<string?> salespersonProvider)
    {
        _salesService = salesService;
        _range = rangeProvider;
        _salesperson = salespersonProvider;

        SelectSalesCommand = new Command(async () => await SwitchTypeAsync(TransactionType.Sales));
        SelectReturnsCommand = new Command(async () => await SwitchTypeAsync(TransactionType.Returns));
        SelectAmendmentsCommand = new Command(async () => await SwitchTypeAsync(TransactionType.Amendments));
        LoadMoreCommand = new Command(async () => await LoadMoreAsync());
    }

    public bool IsSalesSelected => _type == TransactionType.Sales;
    public bool IsReturnsSelected => _type == TransactionType.Returns;
    public bool IsAmendmentsSelected => _type == TransactionType.Amendments;

    public bool IsLoading
    {
        get => _isLoading;
        private set { _isLoading = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsEmpty)); }
    }

    public bool HasMore
    {
        get => _hasMore;
        private set { _hasMore = value; OnPropertyChanged(); }
    }

    public string Summary
    {
        get => _summary;
        private set { _summary = value; OnPropertyChanged(); }
    }

    public string? Error
    {
        get => _error;
        private set { _error = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasError)); }
    }

    public bool HasError => !string.IsNullOrEmpty(_error);

    public bool IsEmpty => !_isLoading && Items.Count == 0 && !HasError;

    private async Task SwitchTypeAsync(TransactionType type)
    {
        if (_type == type) return;
        _type = type;
        OnPropertyChanged(nameof(IsSalesSelected));
        OnPropertyChanged(nameof(IsReturnsSelected));
        OnPropertyChanged(nameof(IsAmendmentsSelected));
        await ReloadAsync();
    }

    /// <summary>Clears the list and loads the first page for the current type / period / salesperson.</summary>
    public async Task ReloadAsync()
    {
        _version++;
        _page = 1;
        _amendmentCache = null;
        Items.Clear();
        HasMore = false;
        await LoadPageAsync();
    }

    private async Task LoadMoreAsync()
    {
        if (_isLoading || !HasMore) return;
        _page++;
        await LoadPageAsync();
    }

    private async Task LoadPageAsync()
    {
        var version = _version;
        IsLoading = true;
        Error = null;

        try
        {
            var (from, to) = _range();
            var salesperson = _salesperson();
            bool showSalesperson = string.IsNullOrWhiteSpace(salesperson);

            List<TransactionRow> rows;
            int total;
            bool hasNext;
            decimal? sum = null;   // only computed for page 1

            switch (_type)
            {
                case TransactionType.Sales:
                {
                    var filter = new SalesFilter
                    {
                        SalespersonCanonical = salesperson, DateFrom = from, DateTo = to,
                        Page = _page, PageSize = PageSize
                    };
                    var result = await _salesService.GetSalesAsync(filter);
                    rows = result.Items.Select(s => ToRow(s, showSalesperson)).ToList();
                    total = result.TotalCount;
                    hasNext = result.HasNextPage;
                    if (_page == 1) sum = (await _salesService.GetSalesTotalsAsync(filter)).NetSalesSum;
                    break;
                }
                case TransactionType.Returns:
                {
                    var filter = new ReturnFilter
                    {
                        SalespersonCanonical = salesperson, DateFrom = from, DateTo = to,
                        Page = _page, PageSize = PageSize
                    };
                    var result = await _salesService.GetReturnsAsync(filter);
                    rows = result.Items.Select(r => ToRow(r, showSalesperson)).ToList();
                    total = result.TotalCount;
                    hasNext = result.HasNextPage;
                    if (_page == 1) sum = (await _salesService.GetReturnsTotalsAsync(filter)).NetSalesSum;
                    break;
                }
                default:
                {
                    if (showSalesperson)
                    {
                        var filter = new AmendmentFilter
                        {
                            DateFrom = from, DateTo = to, Page = _page, PageSize = PageSize
                        };
                        var result = await _salesService.GetAmendmentsAsync(filter);
                        rows = result.Items.Select(ToRow).ToList();
                        total = result.TotalCount;
                        hasNext = result.HasNextPage;
                        if (_page == 1) sum = (await _salesService.GetAmendmentsTotalsAsync(filter)).NetSalesSum;
                    }
                    else
                    {
                        // Amendments have no salesperson column, so match them to this salesperson's bills.
                        if (_amendmentCache is null)
                        {
                            var bills = await _salesService.GetSalesAsync(new SalesFilter
                            {
                                SalespersonCanonical = salesperson, PageSize = int.MaxValue
                            });
                            var billRefs = bills.Items
                                .Select(b => b.BillRefNo)
                                .Where(b => !string.IsNullOrWhiteSpace(b))
                                .ToHashSet(StringComparer.OrdinalIgnoreCase);

                            var all = await _salesService.GetAmendmentsAsync(new AmendmentFilter
                            {
                                DateFrom = from, DateTo = to, PageSize = int.MaxValue
                            });
                            _amendmentCache = all.Items.Where(a => billRefs.Contains(a.BillRefNo)).ToList();
                        }

                        total = _amendmentCache.Count;
                        rows = _amendmentCache.Skip((_page - 1) * PageSize).Take(PageSize).Select(ToRow).ToList();
                        hasNext = _page * PageSize < total;
                        if (_page == 1) sum = _amendmentCache.Sum(a => a.NetSales);
                    }
                    break;
                }
            }

            if (version != _version) return;   // a newer reload started; drop these results

            foreach (var row in rows)
                Items.Add(row);

            HasMore = hasNext;
            if (sum.HasValue)
                Summary = $"{total} record{(total == 1 ? "" : "s")} · Total {sum.Value.ToString("C", India)}";
        }
        catch (Exception ex)
        {
            if (version != _version) return;
            Error = $"Failed to load transactions: {ex.Message}";
            Logger.Error("Transactions load error", ex);
        }
        finally
        {
            if (version == _version)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
    }

    // ---- Row builders ----

    private static string Money(decimal value) => value.ToString("C", India);

    private static string PartyOrPlaceholder(string party) =>
        string.IsNullOrWhiteSpace(party) ? "(no party name)" : party;

    private static TransactionRow ToRow(Sale s, bool showSalesperson)
    {
        var detail = $"{s.DeliveryStatus.ToDisplayString()} · {s.PaymentStatus.ToDisplayString()}";
        if (showSalesperson && !string.IsNullOrWhiteSpace(s.SalespersonRaw))
            detail += $" · {s.SalespersonRaw}";

        return new TransactionRow(
            PartyOrPlaceholder(s.PartyName),
            $"Bill {s.BillRefNo} · {s.BillDate:dd MMM yyyy}",
            detail,
            Money(s.NetSales));
    }

    private static TransactionRow ToRow(Return r, bool showSalesperson)
    {
        var detail = r.Reason;
        if (showSalesperson && !string.IsNullOrWhiteSpace(r.SalespersonRaw))
            detail = string.IsNullOrWhiteSpace(detail) ? r.SalespersonRaw : $"{detail} · {r.SalespersonRaw}";

        return new TransactionRow(
            PartyOrPlaceholder(r.PartyName),
            $"Bill {r.BillRefNo} · {r.BillDate:dd MMM yyyy}",
            detail,
            Money(r.NetSales));
    }

    private static TransactionRow ToRow(Amendment a) =>
        new(PartyOrPlaceholder(a.PartyName),
            $"Bill {a.BillRefNo} · {a.BillDate:dd MMM yyyy}",
            a.AmendmentText,
            Money(a.NetSales));

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
