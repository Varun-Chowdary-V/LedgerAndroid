using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;

namespace LedgerAndroid.Src.ViewModels;

public class TableViewModel<T> : BaseViewModel where T : Sale, new()
{
    private readonly ISalesService _salesService;
    private readonly IAliasService _aliasService;
    private string _searchText = string.Empty;
    private DateTime? _dateFrom;
    private DateTime? _dateTo;
    private string? _partyName;
    private DeliveryStatus? _deliveryStatus;
    private string? _salespersonCanonical;
    private ObservableCollection<T> _items = new();
    private int _totalCount;
    private string? _totalsText;
    private bool _isLoading;

    public ObservableCollection<T> Items
    {
        get => _items;
        set
        {
            _items = value;
            OnPropertyChanged();
        }
    }

    public string TotalsText
    {
        get => _totalsText ?? string.Empty;
        set
        {
            _totalsText = value;
            OnPropertyChanged();
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            _isLoading = value;
            OnPropertyChanged();
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            _searchText = value;
            OnPropertyChanged();
            // Apply filter when search changes
            if (FilterChanged != null) FilterChanged();
        }
    }

    public DateTime? DateFrom
    {
        get => _dateFrom;
        set
        {
            _dateFrom = value;
            OnPropertyChanged();
            if (FilterChanged != null) FilterChanged();
        }
    }

    public DateTime? DateTo
    {
        get => _dateTo;
        set
        {
            _dateTo = value;
            OnPropertyChanged();
            if (FilterChanged != null) FilterChanged();
        }
    }

    public string? PartyName
    {
        get => _partyName;
        set
        {
            _partyName = value;
            OnPropertyChanged();
            if (FilterChanged != null) FilterChanged();
        }
    }

    public DeliveryStatus? DeliveryStatus
    {
        get => _deliveryStatus;
        set
        {
            _deliveryStatus = value;
            OnPropertyChanged();
            if (FilterChanged != null) FilterChanged();
        }
    }

    public string? SalespersonCanonical
    {
        get => _salespersonCanonical;
        set
        {
            _salespersonCanonical = value;
            OnPropertyChanged();
            if (FilterChanged != null) FilterChanged();
        }
    }

    public int TotalCount
    {
        get => _totalCount;
        set
        {
            _totalCount = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TotalPages));
        }
    }

    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
    public int TotalPages => (int)Math.Ceiling(TotalCount / (double)PageSize);

    public event Action? FilterChanged;

    public TableViewModel(ISalesService salesService, IAliasService aliasService)
    {
        _salesService = salesService;
        _aliasService = aliasService;
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var result = await _salesService.GetSalesAsync(new SalesFilter
            {
                SearchText = SearchText,
                DateFrom = DateFrom,
                DateTo = DateTo,
                PartyName = PartyName,
                DeliveryStatus = DeliveryStatus,
                SalespersonCanonical = SalespersonCanonical,
                Page = Page,
                PageSize = PageSize
            });

            Items = new ObservableCollection<T>(result.Items);
            TotalCount = result.TotalCount;
            Page = result.Page;
            TotalsText = $"Bill Count: {result.Items.Count(N => N != null)}, Net Sales: {result.Items.Sum(i => i.PaymentStatus == PaymentStatus.Paid ? i.PaymentAmount ?? 0m : 0m):C}";
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to load sales data");
        }
        finally
        {
            IsLoading = false;
        }
    }
}