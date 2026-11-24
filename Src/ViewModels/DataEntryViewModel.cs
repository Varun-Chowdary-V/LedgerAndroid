using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.ViewModels;

public sealed class DataEntryViewModel : BaseViewModel
{
    private static readonly CultureInfo IndiaCulture = new("en-IN");

    private readonly ISalesService _salesService;
    private readonly IAliasService _aliasService;

    private int _selectedTab = 0;
    private string? _successMessage;
    private string? _errorMessage;

    // Dropdown collections
    public ObservableCollection<Salesperson> Salespeople { get; } = new();
    public ObservableCollection<Party> Parties { get; } = new();
    public ObservableCollection<Sale> ExistingSales { get; } = new();

    public IReadOnlyList<DeliveryStatus> DeliveryStatuses { get; } = new[]
    {
        DeliveryStatus.Delivered,
        DeliveryStatus.NotDelivered,
        DeliveryStatus.Unknown
    };

    public IReadOnlyList<GrnRequired> GrnRequiredOptions { get; } = new[]
    {
        GrnRequired.Yes,
        GrnRequired.No,
        GrnRequired.Unknown
    };

    public IReadOnlyList<PaymentStatus> PaymentStatuses { get; } = new[]
    {
        PaymentStatus.Paid,
        PaymentStatus.NotRecorded
    };

    public IReadOnlyList<string> ReturnReasons { get; } = new[]
    {
        "Damaged Goods",
        "Wrong Product Shipped",
        "Expiry / Near Expiry",
        "Party Returned",
        "Excess Billing",
        "Quality Issue",
        "Other"
    };

    // ==========================================
    // Tab Navigation
    // ==========================================
    public int SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (SetProperty(ref _selectedTab, value))
            {
                OnPropertyChanged(nameof(IsSaleTab));
                OnPropertyChanged(nameof(IsPaymentTab));
                OnPropertyChanged(nameof(IsReturnTab));
                OnPropertyChanged(nameof(IsAmendmentTab));
                OnPropertyChanged(nameof(IsSalesmanTab));
                OnPropertyChanged(nameof(IsPartyTab));
                ClearMessages();
            }
        }
    }

    public bool IsSaleTab => SelectedTab == 0;
    public bool IsPaymentTab => SelectedTab == 1;
    public bool IsReturnTab => SelectedTab == 2;
    public bool IsAmendmentTab => SelectedTab == 3;
    public bool IsSalesmanTab => SelectedTab == 4;
    public bool IsPartyTab => SelectedTab == 5;

    public string? SuccessMessage
    {
        get => _successMessage;
        set => SetProperty(ref _successMessage, value);
    }

    public string? StatusErrorMessage
    {
        get => _errorMessage;
        set => SetProperty(ref _errorMessage, value);
    }

    // ==========================================
    // Form 1: New Sale Fields
    // ==========================================
    private string _saleBillRefNo = string.Empty;
    private DateTime _saleBillDate = DateTime.Today;
    private Salesperson? _saleSelectedSalesperson;
    private Party? _saleSelectedParty;
    private string _saleNetSalesText = string.Empty;
    private DeliveryStatus _saleDeliveryStatus = DeliveryStatus.Delivered;
    private GrnRequired _saleGrnRequired = GrnRequired.No;
    private string _saleGrnNumber = string.Empty;
    private string _salePoNumber = string.Empty;
    private bool _saleIsPaid;
    private DateTime _salePaymentDate = DateTime.Today;
    private string _salePaymentAmountText = string.Empty;
    private string _saleRemarks = string.Empty;

    public string SaleBillRefNo { get => _saleBillRefNo; set => SetProperty(ref _saleBillRefNo, value); }
    public DateTime SaleBillDate { get => _saleBillDate; set => SetProperty(ref _saleBillDate, value); }
    public Salesperson? SaleSelectedSalesperson { get => _saleSelectedSalesperson; set => SetProperty(ref _saleSelectedSalesperson, value); }
    public Party? SaleSelectedParty { get => _saleSelectedParty; set => SetProperty(ref _saleSelectedParty, value); }
    public string SaleNetSalesText { get => _saleNetSalesText; set => SetProperty(ref _saleNetSalesText, value); }
    public DeliveryStatus SaleDeliveryStatus { get => _saleDeliveryStatus; set => SetProperty(ref _saleDeliveryStatus, value); }
    public GrnRequired SaleGrnRequired { get => _saleGrnRequired; set => SetProperty(ref _saleGrnRequired, value); }
    public string SaleGrnNumber { get => _saleGrnNumber; set => SetProperty(ref _saleGrnNumber, value); }
    public string SalePoNumber { get => _salePoNumber; set => SetProperty(ref _salePoNumber, value); }
    public bool SaleIsPaid
    {
        get => _saleIsPaid;
        set
        {
            if (SetProperty(ref _saleIsPaid, value) && value && string.IsNullOrWhiteSpace(SalePaymentAmountText))
            {
                SalePaymentAmountText = SaleNetSalesText;
            }
        }
    }
    public DateTime SalePaymentDate { get => _salePaymentDate; set => SetProperty(ref _salePaymentDate, value); }
    public string SalePaymentAmountText { get => _salePaymentAmountText; set => SetProperty(ref _salePaymentAmountText, value); }
    public string SaleRemarks { get => _saleRemarks; set => SetProperty(ref _saleRemarks, value); }

    // ==========================================
    // Form 2: Payment Status of Sale Fields
    // ==========================================
    private Sale? _paymentSelectedSale;
    private PaymentStatus _paymentSelectedStatus = PaymentStatus.Paid;
    private DateTime _paymentDate = DateTime.Today;
    private string _paymentAmountText = string.Empty;

    public Sale? PaymentSelectedSale
    {
        get => _paymentSelectedSale;
        set
        {
            if (SetProperty(ref _paymentSelectedSale, value) && value != null)
            {
                PaymentAmountText = value.NetSales.ToString("F2");
                PaymentSelectedStatus = value.PaymentStatus == PaymentStatus.Paid ? PaymentStatus.Paid : PaymentStatus.Paid;
                PaymentDate = value.PaymentDate ?? DateTime.Today;
            }
        }
    }
    public PaymentStatus PaymentSelectedStatus { get => _paymentSelectedStatus; set => SetProperty(ref _paymentSelectedStatus, value); }
    public DateTime PaymentDate { get => _paymentDate; set => SetProperty(ref _paymentDate, value); }
    public string PaymentAmountText { get => _paymentAmountText; set => SetProperty(ref _paymentAmountText, value); }

    // ==========================================
    // Form 3: New Return Fields
    // ==========================================
    private string _returnBillRefNo = string.Empty;
    private DateTime _returnBillDate = DateTime.Today;
    private Salesperson? _returnSelectedSalesperson;
    private Party? _returnSelectedParty;
    private string _returnNetSalesText = string.Empty;
    private string _returnSelectedReason = "Damaged Goods";

    public string ReturnBillRefNo { get => _returnBillRefNo; set => SetProperty(ref _returnBillRefNo, value); }
    public DateTime ReturnBillDate { get => _returnBillDate; set => SetProperty(ref _returnBillDate, value); }
    public Salesperson? ReturnSelectedSalesperson { get => _returnSelectedSalesperson; set => SetProperty(ref _returnSelectedSalesperson, value); }
    public Party? ReturnSelectedParty { get => _returnSelectedParty; set => SetProperty(ref _returnSelectedParty, value); }
    public string ReturnNetSalesText { get => _returnNetSalesText; set => SetProperty(ref _returnNetSalesText, value); }
    public string ReturnSelectedReason { get => _returnSelectedReason; set => SetProperty(ref _returnSelectedReason, value); }

    // ==========================================
    // Form 4: New Amendment Fields
    // ==========================================
    private string _amendmentBillRefNo = string.Empty;
    private DateTime _amendmentBillDate = DateTime.Today;
    private Party? _amendmentSelectedParty;
    private string _amendmentNetSalesText = string.Empty;
    private string _amendmentText = string.Empty;

    public string AmendmentBillRefNo { get => _amendmentBillRefNo; set => SetProperty(ref _amendmentBillRefNo, value); }
    public DateTime AmendmentBillDate { get => _amendmentBillDate; set => SetProperty(ref _amendmentBillDate, value); }
    public Party? AmendmentSelectedParty { get => _amendmentSelectedParty; set => SetProperty(ref _amendmentSelectedParty, value); }
    public string AmendmentNetSalesText { get => _amendmentNetSalesText; set => SetProperty(ref _amendmentNetSalesText, value); }
    public string AmendmentText { get => _amendmentText; set => SetProperty(ref _amendmentText, value); }

    // ==========================================
    // Form 5: New Salesman Fields
    // ==========================================
    private string _salesmanId = string.Empty;
    private string _salesmanDisplayName = string.Empty;
    private string _salesmanAliasesText = string.Empty;
    private bool _salesmanIsAdminOnly;

    public string SalesmanId { get => _salesmanId; set => SetProperty(ref _salesmanId, value); }
    public string SalesmanDisplayName { get => _salesmanDisplayName; set => SetProperty(ref _salesmanDisplayName, value); }
    public string SalesmanAliasesText { get => _salesmanAliasesText; set => SetProperty(ref _salesmanAliasesText, value); }
    public bool SalesmanIsAdminOnly { get => _salesmanIsAdminOnly; set => SetProperty(ref _salesmanIsAdminOnly, value); }

    // ==========================================
    // Form 6: New Party Fields
    // ==========================================
    private string _partyName = string.Empty;
    private string _partyCustomId = string.Empty;

    public string PartyName
    {
        get => _partyName;
        set
        {
            if (SetProperty(ref _partyName, value))
            {
                OnPropertyChanged(nameof(PreviewPartyId));
            }
        }
    }

    public string PartyCustomId { get => _partyCustomId; set => SetProperty(ref _partyCustomId, value); }
    public string PreviewPartyId => string.IsNullOrWhiteSpace(PartyName) ? "PTY..." : IdGenerator.GeneratePartyId(PartyName);

    // ==========================================
    // Commands
    // ==========================================
    public ICommand SwitchTabCommand { get; }
    public ICommand SaveSaleCommand { get; }
    public ICommand SavePaymentStatusCommand { get; }
    public ICommand SaveReturnCommand { get; }
    public ICommand SaveAmendmentCommand { get; }
    public ICommand SaveSalesmanCommand { get; }
    public ICommand SavePartyCommand { get; }
    public ICommand RefreshLookupsCommand { get; }

    public DataEntryViewModel(ISalesService salesService, IAliasService aliasService)
    {
        _salesService = salesService;
        _aliasService = aliasService;

        SwitchTabCommand = new Command<object>(param =>
        {
            if (int.TryParse(param?.ToString(), out var idx))
                SelectedTab = idx;
        });

        SaveSaleCommand = new Command(async () => await SaveSaleAsync());
        SavePaymentStatusCommand = new Command(async () => await SavePaymentStatusAsync());
        SaveReturnCommand = new Command(async () => await SaveReturnAsync());
        SaveAmendmentCommand = new Command(async () => await SaveAmendmentAsync());
        SaveSalesmanCommand = new Command(async () => await SaveSalesmanAsync());
        SavePartyCommand = new Command(async () => await SavePartyAsync());
        RefreshLookupsCommand = new Command(async () => await LoadLookupsAsync());

        _ = LoadLookupsAsync();
    }

    public async Task LoadLookupsAsync()
    {
        IsBusy = true;
        try
        {
            // Load salespeople
            Salespeople.Clear();
            foreach (var sp in _aliasService.GetAllSalespeople())
            {
                Salespeople.Add(sp);
            }

            // Load parties
            Parties.Clear();
            var partyList = await _salesService.GetDistinctPartyListAsync();
            foreach (var p in partyList)
            {
                Parties.Add(p);
            }

            // Load recent sales for dropdown lookup
            ExistingSales.Clear();
            var salesList = await _salesService.GetAllSalesForLookupAsync();
            foreach (var s in salesList)
            {
                ExistingSales.Add(s);
            }
        }
        catch (Exception ex)
        {
            Logger.Error("Failed to load data entry lookups", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ClearMessages()
    {
        SuccessMessage = null;
        StatusErrorMessage = null;
    }

    // ==========================================
    // Save Handlers
    // ==========================================
    private async Task SaveSaleAsync()
    {
        ClearMessages();
        if (string.IsNullOrWhiteSpace(SaleBillRefNo))
        {
            StatusErrorMessage = "Bill Reference Number is required.";
            return;
        }

        if (SaleSelectedSalesperson == null)
        {
            StatusErrorMessage = "Please select a salesperson from the dropdown.";
            return;
        }

        if (SaleSelectedParty == null)
        {
            StatusErrorMessage = "Please select a party from the dropdown.";
            return;
        }

        if (!decimal.TryParse(SaleNetSalesText, out var netSales) || netSales <= 0)
        {
            StatusErrorMessage = "Please enter a valid positive Net Sales amount.";
            return;
        }

        decimal? paymentAmount = null;
        DateTime? paymentDate = null;
        if (SaleIsPaid)
        {
            if (decimal.TryParse(SalePaymentAmountText, out var pa) && pa > 0)
                paymentAmount = pa;
            else
                paymentAmount = netSales;

            paymentDate = SalePaymentDate;
        }

        IsBusy = true;
        try
        {
            var sale = new Sale
            {
                BillRefNo = SaleBillRefNo.Trim(),
                BillDate = SaleBillDate,
                SalespersonId = SaleSelectedSalesperson.Id,
                SalespersonRaw = SaleSelectedSalesperson.DisplayName,
                PartyId = SaleSelectedParty.Id,
                PartyName = SaleSelectedParty.Name,
                NetSales = netSales,
                DeliveryStatus = SaleDeliveryStatus,
                GrnRequired = SaleGrnRequired,
                GrnNumber = SaleGrnNumber?.Trim() ?? string.Empty,
                PoNumber = SalePoNumber?.Trim() ?? string.Empty,
                PaymentDate = paymentDate,
                PaymentAmount = paymentAmount,
                Remarks = SaleRemarks?.Trim() ?? string.Empty
            };

            var result = await _salesService.AddSaleAsync(sale);
            if (result.Success)
            {
                SuccessMessage = $"✓ Sale '{sale.BillRefNo}' recorded successfully! ({netSales.ToString("C", IndiaCulture)})";
                // Reset form
                SaleBillRefNo = string.Empty;
                SaleNetSalesText = string.Empty;
                SaleGrnNumber = string.Empty;
                SalePoNumber = string.Empty;
                SaleIsPaid = false;
                SalePaymentAmountText = string.Empty;
                SaleRemarks = string.Empty;
                await LoadLookupsAsync();
            }
            else
            {
                StatusErrorMessage = result.ErrorMessage;
            }
        }
        catch (Exception ex)
        {
            StatusErrorMessage = $"Failed to save sale: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SavePaymentStatusAsync()
    {
        ClearMessages();
        if (PaymentSelectedSale == null)
        {
            StatusErrorMessage = "Please select a sale/bill from the dropdown.";
            return;
        }

        decimal paymentAmount = 0;
        if (PaymentSelectedStatus == PaymentStatus.Paid)
        {
            if (!decimal.TryParse(PaymentAmountText, out paymentAmount) || paymentAmount <= 0)
            {
                StatusErrorMessage = "Please enter a valid positive payment amount.";
                return;
            }
        }

        IsBusy = true;
        try
        {
            var result = await _salesService.UpdateSalePaymentStatusAsync(
                PaymentSelectedSale.BillRefNo,
                PaymentSelectedStatus,
                paymentAmount,
                PaymentDate);

            if (result.Success)
            {
                SuccessMessage = $"✓ Payment status for bill '{PaymentSelectedSale.BillRefNo}' updated to {PaymentSelectedStatus}!";
                await LoadLookupsAsync();
            }
            else
            {
                StatusErrorMessage = result.ErrorMessage;
            }
        }
        catch (Exception ex)
        {
            StatusErrorMessage = $"Failed to update payment status: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SaveReturnAsync()
    {
        ClearMessages();
        if (string.IsNullOrWhiteSpace(ReturnBillRefNo))
        {
            StatusErrorMessage = "Bill Reference Number is required for return.";
            return;
        }

        if (ReturnSelectedSalesperson == null)
        {
            StatusErrorMessage = "Please select a salesperson from the dropdown.";
            return;
        }

        if (ReturnSelectedParty == null)
        {
            StatusErrorMessage = "Please select a party from the dropdown.";
            return;
        }

        if (!decimal.TryParse(ReturnNetSalesText, out var netSales) || netSales <= 0)
        {
            StatusErrorMessage = "Please enter a valid positive return amount.";
            return;
        }

        IsBusy = true;
        try
        {
            var ret = new Return
            {
                BillRefNo = ReturnBillRefNo.Trim(),
                BillDate = ReturnBillDate,
                SalespersonId = ReturnSelectedSalesperson.Id,
                SalespersonRaw = ReturnSelectedSalesperson.DisplayName,
                PartyId = ReturnSelectedParty.Id,
                PartyName = ReturnSelectedParty.Name,
                NetSales = netSales,
                Reason = ReturnSelectedReason
            };

            var result = await _salesService.AddReturnAsync(ret);
            if (result.Success)
            {
                SuccessMessage = $"✓ Return for bill '{ret.BillRefNo}' recorded successfully! ({netSales.ToString("C", IndiaCulture)})";
                ReturnBillRefNo = string.Empty;
                ReturnNetSalesText = string.Empty;
                await LoadLookupsAsync();
            }
            else
            {
                StatusErrorMessage = result.ErrorMessage;
            }
        }
        catch (Exception ex)
        {
            StatusErrorMessage = $"Failed to save return: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SaveAmendmentAsync()
    {
        ClearMessages();
        if (string.IsNullOrWhiteSpace(AmendmentBillRefNo))
        {
            StatusErrorMessage = "Bill Reference Number is required.";
            return;
        }

        if (AmendmentSelectedParty == null)
        {
            StatusErrorMessage = "Please select a party from the dropdown.";
            return;
        }

        if (!decimal.TryParse(AmendmentNetSalesText, out var netSales) || netSales <= 0)
        {
            StatusErrorMessage = "Please enter a valid amendment amount.";
            return;
        }

        if (string.IsNullOrWhiteSpace(AmendmentText))
        {
            StatusErrorMessage = "Please enter amendment details / reason.";
            return;
        }

        IsBusy = true;
        try
        {
            var amendment = new Amendment
            {
                BillRefNo = AmendmentBillRefNo.Trim(),
                BillDate = AmendmentBillDate,
                PartyId = AmendmentSelectedParty.Id,
                PartyName = AmendmentSelectedParty.Name,
                NetSales = netSales,
                AmendmentText = AmendmentText.Trim()
            };

            var result = await _salesService.AddAmendmentAsync(amendment);
            if (result.Success)
            {
                SuccessMessage = $"✓ Amendment for bill '{amendment.BillRefNo}' recorded successfully!";
                AmendmentBillRefNo = string.Empty;
                AmendmentNetSalesText = string.Empty;
                AmendmentText = string.Empty;
                await LoadLookupsAsync();
            }
            else
            {
                StatusErrorMessage = result.ErrorMessage;
            }
        }
        catch (Exception ex)
        {
            StatusErrorMessage = $"Failed to save amendment: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SaveSalesmanAsync()
    {
        ClearMessages();
        if (string.IsNullOrWhiteSpace(SalesmanId))
        {
            StatusErrorMessage = "Salesman ID code (e.g. SMN00008) is required.";
            return;
        }

        if (string.IsNullOrWhiteSpace(SalesmanDisplayName))
        {
            StatusErrorMessage = "Salesman Display Name is required.";
            return;
        }

        var id = SalesmanId.Trim().ToUpperInvariant();
        var existing = _aliasService.GetSalespersonById(id);
        if (existing != null)
        {
            StatusErrorMessage = $"Salesman ID '{id}' is already registered as '{existing.DisplayName}'.";
            return;
        }

        var aliases = string.IsNullOrWhiteSpace(SalesmanAliasesText)
            ? (IReadOnlyList<string>)new[] { SalesmanDisplayName.Trim() }
            : SalesmanAliasesText.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(a => a.Trim())
                .ToList();

        var sp = new Salesperson
        {
            Id = id,
            DisplayName = SalesmanDisplayName.Trim(),
            Aliases = aliases,
            IsAdminOnly = SalesmanIsAdminOnly
        };

        _aliasService.AddSalesperson(sp);
        SuccessMessage = $"✓ Salesman '{sp.DisplayWithId}' registered successfully!";

        SalesmanId = string.Empty;
        SalesmanDisplayName = string.Empty;
        SalesmanAliasesText = string.Empty;
        SalesmanIsAdminOnly = false;

        await LoadLookupsAsync();
    }

    private async Task SavePartyAsync()
    {
        ClearMessages();
        if (string.IsNullOrWhiteSpace(PartyName))
        {
            StatusErrorMessage = "Party Name is required.";
            return;
        }

        var id = string.IsNullOrWhiteSpace(PartyCustomId)
            ? IdGenerator.GeneratePartyId(PartyName)
            : PartyCustomId.Trim().ToUpperInvariant();

        var party = new Party
        {
            Id = id,
            Name = PartyName.Trim()
        };

        var result = await _salesService.AddPartyAsync(party);
        if (result.Success)
        {
            SuccessMessage = $"✓ Party '{party.Name}' with ID '{party.Id}' registered successfully!";
            PartyName = string.Empty;
            PartyCustomId = string.Empty;
            await LoadLookupsAsync();
        }
        else
        {
            StatusErrorMessage = result.ErrorMessage;
        }
    }
}
