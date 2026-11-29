using System.Collections.ObjectModel;
using System.Windows.Input;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.ViewModels;

public sealed record DocPartyBillRow(
    SaleDocumentTrackingItem TrackingItem,
    string Title,
    string Subtitle,
    string StatusText,
    bool IsSelected,
    bool IsCollected)
{
    public string LookupDisplay => $"{TrackingItem.SaleItem.BillRefNo} · {TrackingItem.SaleItem.BillDate:dd MMM yyyy} · {CurrencyFormatter.Format(TrackingItem.SaleItem.NetSales)} [{StatusText}]";
}

public sealed class DataEntryViewModel : BaseViewModel, IQueryAttributable
{
    public const string InitialTabQueryKey = "InitialTab";
    public const string InitialPartyNameQueryKey = "PartyName";
    public const int PoGrnTabIndex = 6;

    private readonly ISalesService _salesService;
    private readonly IAliasService _aliasService;
    private readonly IAuthService _authService;
    private readonly ISessionService _sessionService;

    private int _selectedTab = 0;
    private bool _hasExplicitTabRequest;
    private string? _pendingPartyQueryName;
    private string? _currentSalespersonId;
    private bool _isAdmin;
    private bool _hasLoadedLookups;
    private long _loadedSalesVersion = -1;
    private string _loadedUserKey = string.Empty;
    private Task? _inflightLoadLookupsTask;
    private string? _successMessage;
    private string? _errorMessage;

    public bool IsAdmin
    {
        get => _isAdmin;
        private set
        {
            if (SetProperty(ref _isAdmin, value))
            {
                OnPropertyChanged(nameof(ShowSalesmanTab));
                if (!value && SelectedTab == 4)
                    SelectedTab = PoGrnTabIndex;
            }
        }
    }

    // Staged compressed images per entry tab (never expanded during entry)
    public ObservableCollection<StagedBillImage> DocStagedImages { get; } = new();
    public ObservableCollection<StagedBillImage> SaleStagedImages { get; } = new();
    public ObservableCollection<StagedBillImage> PaymentStagedImages { get; } = new();
    public ObservableCollection<StagedBillImage> ReturnStagedImages { get; } = new();
    public ObservableCollection<StagedBillImage> AmendmentStagedImages { get; } = new();

    public bool CanUploadDocImageOnly => HasSelectedDocBill && DocStagedImages.Count > 0;
    public bool CanUploadPaymentReceiptOnly => HasPaymentSelectedSale && PaymentStagedImages.Count > 0;

    // Dropdown collections
    public ObservableRangeCollection<Salesperson> Salespeople { get; } = new();
    public ObservableRangeCollection<Party> Parties { get; } = new();
    public ObservableRangeCollection<Sale> ExistingSales { get; } = new();
    public ObservableRangeCollection<Party> QuickPendingParties { get; } = new();
    public ObservableRangeCollection<DocPartyBillRow> DocPartyBills { get; } = new();
    public ObservableRangeCollection<DocPartyBillRow> RecentDocPartyBills { get; } = new();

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
            if (value == 4 && !IsAdmin)
            {
                value = 0;
            }

            if (SetProperty(ref _selectedTab, value))
            {
                OnPropertyChanged(nameof(IsSaleTab));
                OnPropertyChanged(nameof(IsPaymentTab));
                OnPropertyChanged(nameof(IsReturnTab));
                OnPropertyChanged(nameof(IsAmendmentTab));
                OnPropertyChanged(nameof(IsSalesmanTab));
                OnPropertyChanged(nameof(ShowSalesmanTab));
                OnPropertyChanged(nameof(IsPartyTab));
                OnPropertyChanged(nameof(IsPoGrnTab));
                ClearMessages();
            }
        }
    }

    public bool IsSaleTab => SelectedTab == 0;
    public bool IsPaymentTab => SelectedTab == 1;
    public bool IsReturnTab => SelectedTab == 2;
    public bool IsAmendmentTab => SelectedTab == 3;
    public bool IsSalesmanTab => SelectedTab == 4;
    public bool ShowSalesmanTab => IsAdmin && IsSalesmanTab;
    public bool IsPartyTab => SelectedTab == 5;
    public bool IsPoGrnTab => SelectedTab == PoGrnTabIndex;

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
    public Party? SaleSelectedParty
    {
        get => _saleSelectedParty;
        set
        {
            if (SetProperty(ref _saleSelectedParty, value) && value != null)
                _ = ApplyPartyRuleToNewSaleAsync(value);
        }
    }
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
            if (SetProperty(ref _paymentSelectedSale, value))
            {
                OnPropertyChanged(nameof(HasPaymentSelectedSale));
                OnPropertyChanged(nameof(CanUploadPaymentReceiptOnly));
                OnPropertyChanged(nameof(PaymentSelectedSaleStatusCaption));
                if (value != null)
                {
                    PaymentAmountText = value.PaymentAmount is > 0
                        ? value.PaymentAmount.Value.ToString("F2")
                        : value.NetSales.ToString("F2");
                    PaymentSelectedStatus = value.PaymentStatus == PaymentStatus.Paid
                        ? PaymentStatus.Paid
                        : PaymentStatus.Paid;
                    PaymentDate = value.PaymentDate ?? DateTime.Today;
                }
            }
        }
    }

    public bool HasPaymentSelectedSale => _paymentSelectedSale != null;

    public string PaymentSelectedSaleStatusCaption
    {
        get
        {
            if (_paymentSelectedSale == null)
                return string.Empty;

            if (_paymentSelectedSale.HasGrnRecorded)
            {
                var grnLabel = string.IsNullOrWhiteSpace(_paymentSelectedSale.GrnNumber)
                    ? "recorded"
                    : $"#{_paymentSelectedSale.GrnNumber}";
                return $"✓ Paid via GRN ({grnLabel}). Edit GRN details in the PO / GRN tab if needed.";
            }

            if (_paymentSelectedSale.HasDirectPaymentRecorded)
                return $"✓ Paid via Direct Payment ({_paymentSelectedSale.PaymentDate:dd MMM yyyy}).";

            return "Pending — Record GRN in PO / GRN tab, or update Direct Payment below for non-GRN bills.";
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
    // Form 7: Party PO & GRN Entry (Salesman / Admin)
    // ==========================================
    private Party? _docSelectedParty;
    private DocPartyBillRow? _selectedDocBill;
    private string _docPartyRuleCaption = string.Empty;
    private string _docSelectedBillSummary = string.Empty;
    private bool _docIsDelivered;
    private bool _docRequiresPo;
    private bool _docRequiresGrn;
    private string _docPoNumber = string.Empty;
    private string _docGrnNumber = string.Empty;
    private DateTime _docGrnDate = DateTime.Today;
    private string _docGrnAmountText = string.Empty;

    public Party? DocSelectedParty
    {
        get => _docSelectedParty;
        set
        {
            if (SetProperty(ref _docSelectedParty, value))
            {
                OnPropertyChanged(nameof(HasDocSelectedParty));
                if (value != null)
                    _ = LoadBillsForClickedPartyAsync(value);
                else
                    ResetDocPartyBills();
            }
        }
    }

    public bool HasDocSelectedParty => DocSelectedParty != null;
    public bool HasQuickPendingParties => QuickPendingParties.Count > 0;
    public bool HasDocPartyBills => DocPartyBills.Count > 0;
    public bool HasNoDocPartyBills => HasDocSelectedParty && DocPartyBills.Count == 0;
    public bool HasSelectedDocBill => SelectedDocBill != null;

    public DocPartyBillRow? SelectedDocBill
    {
        get => _selectedDocBill;
        set
        {
            if (SetProperty(ref _selectedDocBill, value))
            {
                OnPropertyChanged(nameof(HasSelectedDocBill));
                OnPropertyChanged(nameof(CanUploadDocImageOnly));
                PopulateDocBillForm(value);
            }
        }
    }

    public string DocPartyRuleCaption { get => _docPartyRuleCaption; private set => SetProperty(ref _docPartyRuleCaption, value); }
    public string DocSelectedBillSummary { get => _docSelectedBillSummary; private set => SetProperty(ref _docSelectedBillSummary, value); }
    public bool DocIsDelivered { get => _docIsDelivered; set => SetProperty(ref _docIsDelivered, value); }
    public string DocPoLabel => _docRequiresPo ? "PO Number *" : "PO Number (Optional)";
    public string DocGrnLabel => _docRequiresGrn ? "GRN Number *" : "GRN Number";
    public string DocPoNumber { get => _docPoNumber; set => SetProperty(ref _docPoNumber, value); }
    public string DocGrnNumber { get => _docGrnNumber; set => SetProperty(ref _docGrnNumber, value); }
    public DateTime DocGrnDate { get => _docGrnDate; set => SetProperty(ref _docGrnDate, value); }
    public string DocGrnAmountText { get => _docGrnAmountText; set => SetProperty(ref _docGrnAmountText, value); }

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
    public ICommand SelectQuickPartyCommand { get; }
    public ICommand SelectDocBillRowCommand { get; }
    public ICommand SaveDocEntryCommand { get; }
    public ICommand UploadDocImageOnlyCommand { get; }
    public ICommand UploadPaymentReceiptOnlyCommand { get; }
    public ICommand RefreshLookupsCommand { get; }

    public DataEntryViewModel(
        ISalesService salesService,
        IAliasService aliasService,
        IAuthService authService,
        ISessionService sessionService)
    {
        _salesService = salesService;
        _aliasService = aliasService;
        _authService = authService;
        _sessionService = sessionService;

        SwitchTabCommand = new Command<object>(param =>
        {
            if (int.TryParse(param?.ToString(), out var idx))
            {
                _hasExplicitTabRequest = true;
                SelectedTab = idx;
            }
        });

        SaveSaleCommand = new Command(async () => await SaveSaleAsync());
        SavePaymentStatusCommand = new Command(async () => await SavePaymentStatusAsync());
        SaveReturnCommand = new Command(async () => await SaveReturnAsync());
        SaveAmendmentCommand = new Command(async () => await SaveAmendmentAsync());
        SaveSalesmanCommand = new Command(async () => await SaveSalesmanAsync());
        SavePartyCommand = new Command(async () => await SavePartyAsync());
        SelectQuickPartyCommand = new Command<Party>(party =>
        {
            if (party != null)
            {
                SelectedTab = PoGrnTabIndex;
                DocSelectedParty = party;
            }
        });
        SelectDocBillRowCommand = new Command<DocPartyBillRow>(row =>
        {
            if (row != null)
                SelectedDocBill = row;
        });
        SaveDocEntryCommand = new Command(async () => await SaveDocEntryAsync());
        UploadDocImageOnlyCommand = new Command(async () => await UploadDocImageOnlyAsync());
        UploadPaymentReceiptOnlyCommand = new Command(async () => await UploadPaymentReceiptOnlyAsync());
        RefreshLookupsCommand = new Command(async () => await LoadLookupsAsync(forceReload: true));

        DocStagedImages.CollectionChanged += (_, _) => OnPropertyChanged(nameof(CanUploadDocImageOnly));
        PaymentStagedImages.CollectionChanged += (_, _) => OnPropertyChanged(nameof(CanUploadPaymentReceiptOnly));
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue(InitialTabQueryKey, out var tabVal) &&
            int.TryParse(tabVal?.ToString(), out var tabIdx))
        {
            _hasExplicitTabRequest = true;
            SelectedTab = tabIdx;
        }

        if (query.TryGetValue(InitialPartyNameQueryKey, out var partyVal) &&
            partyVal is string partyStr &&
            !string.IsNullOrWhiteSpace(partyStr))
        {
            _pendingPartyQueryName = partyStr.Trim();
            TrySelectPendingPartyByName();
        }
    }

    public Task LoadLookupsAsync(bool forceReload = false)
    {
        if (!forceReload && _inflightLoadLookupsTask != null && !_inflightLoadLookupsTask.IsCompleted)
            return _inflightLoadLookupsTask;

        var task = LoadLookupsInternalAsync(forceReload);
        _inflightLoadLookupsTask = task;
        return task;
    }

    private async Task LoadLookupsInternalAsync(bool forceReload)
    {
        try
        {
            var sessionUser = await _sessionService.RestoreSessionAsync();
            var liveUser = sessionUser != null ? await _authService.GetUserAsync(sessionUser.Username) ?? sessionUser : null;
            IsAdmin = liveUser?.Role == Role.Admin;
            _currentSalespersonId = IsAdmin ? null : liveUser?.LinkedSalespersonId?.Trim().ToUpperInvariant();

            if (!IsAdmin && !_hasExplicitTabRequest)
                SelectedTab = PoGrnTabIndex;

            var userKey = $"{liveUser?.Username?.Trim()}|{(IsAdmin ? "Admin" : _currentSalespersonId)}";
            var salesVersion = _salesService.DataVersion;
            if (!forceReload &&
                _hasLoadedLookups &&
                _loadedSalesVersion == salesVersion &&
                string.Equals(_loadedUserKey, userKey, StringComparison.OrdinalIgnoreCase))
            {
                TrySelectPendingPartyByName();
                return;
            }

            IsBusy = true;

            var allSalespeopleTask = Task.Run(() => _aliasService.GetAllSalespeople());
            var partyListTask = _salesService.GetDistinctPartyListAsync();
            var pendingPageTask = _salesService.GetDocumentTrackingItemsAsync(
                new SalesFilter { SalespersonId = _currentSalespersonId, Page = 1, PageSize = 50 },
                partyGroupKey: null,
                collectionFilter: DocumentCollectionFilter.AllUncollected);
            var salesListTask = _salesService.GetAllSalesForLookupAsync();

            await Task.WhenAll(allSalespeopleTask, partyListTask, pendingPageTask, salesListTask);

            var allSalespeople = await allSalespeopleTask;
            var partyList = await partyListTask;
            var pendingPage = await pendingPageTask;
            var salesList = await salesListTask;

            var quickPending = await Task.Run(() =>
            {
                var quick = new List<Party>(12);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in pendingPage.Items)
                {
                    if (!seen.Add(item.SaleItem.PartyId))
                        continue;
                    quick.Add(new Party
                    {
                        Id = item.SaleItem.PartyId,
                        Name = item.SaleItem.PartyName
                    });
                    if (quick.Count >= 12)
                        break;
                }
                return quick;
            });

            Salespeople.ReplaceRange(allSalespeople);
            Parties.ReplaceRange(partyList);
            QuickPendingParties.ReplaceRange(quickPending);
            OnPropertyChanged(nameof(HasQuickPendingParties));
            ExistingSales.ReplaceRange(salesList);

            _loadedSalesVersion = _salesService.DataVersion;
            _loadedUserKey = userKey;
            _hasLoadedLookups = true;

            TrySelectPendingPartyByName();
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

    private void TrySelectPendingPartyByName()
    {
        if (string.IsNullOrWhiteSpace(_pendingPartyQueryName) || Parties.Count == 0)
            return;

        var needle = _pendingPartyQueryName.Trim();
        var exact = Parties.FirstOrDefault(p =>
                        p.Name.Equals(needle, StringComparison.OrdinalIgnoreCase) ||
                        p.Id.Equals(needle, StringComparison.OrdinalIgnoreCase))
                    ?? Parties.FirstOrDefault(p =>
                        p.Name.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                        PartyNameParser.Parse(p.Name).GroupDisplayName.Equals(needle, StringComparison.OrdinalIgnoreCase));

        if (exact != null)
        {
            _pendingPartyQueryName = null;
            DocSelectedParty = exact;
        }
    }

    private void ResetDocPartyBills()
    {
        DocPartyBills.Clear();
        RecentDocPartyBills.Clear();
        SelectedDocBill = null;
        DocPartyRuleCaption = string.Empty;
        OnPropertyChanged(nameof(HasDocPartyBills));
        OnPropertyChanged(nameof(HasNoDocPartyBills));
    }

    private async Task LoadBillsForClickedPartyAsync(Party party)
    {
        ClearMessages();
        var items = await _salesService.GetDocumentItemsForPartyAsync(party.Id, party.Name, _currentSalespersonId);
        var rules = await _salesService.GetPartyRuleBookAsync();
        var req = rules.ResolveRequirement(new Sale { PartyId = party.Id, PartyName = party.Name, BillDate = DateTime.Today });

        var pendingCount = items.Count(i => !i.IsCollected && i.RequirementMode != DocumentRequirementMode.NotRequired);
        DocPartyRuleCaption =
            $"{req.PartyParts.GroupDisplayName} · {req.Mode.ToDisplayLabel()} · {items.Count} bills ({pendingCount} pending PO/GRN)";

        var allRows = new List<DocPartyBillRow>(items.Count);
        var recentRows = new List<DocPartyBillRow>(8);
        foreach (var item in items)
        {
            var s = item.SaleItem;
            var row = new DocPartyBillRow(
                item,
                $"Bill #{s.BillRefNo} · {s.BillDate:dd MMM yyyy}",
                $"{item.LocationDisplay} · {CurrencyFormatter.Format(s.NetSales)} · {(item.IsDelivered ? "Delivered" : "Not Delivered")}",
                item.CollectionStateLabel,
                IsSelected: false,
                IsCollected: item.IsCollected);

            allRows.Add(row);
            if (recentRows.Count < 8)
                recentRows.Add(row);
        }

        DocPartyBills.ReplaceRange(allRows);
        RecentDocPartyBills.ReplaceRange(recentRows);

        OnPropertyChanged(nameof(HasDocPartyBills));
        OnPropertyChanged(nameof(HasNoDocPartyBills));

        SelectedDocBill = DocPartyBills.FirstOrDefault(b => !b.IsCollected) ?? DocPartyBills.FirstOrDefault();
    }

    private void PopulateDocBillForm(DocPartyBillRow? row)
    {
        if (row == null)
        {
            DocSelectedBillSummary = string.Empty;
            DocIsDelivered = false;
            _docRequiresPo = false;
            _docRequiresGrn = false;
            DocPoNumber = string.Empty;
            DocGrnNumber = string.Empty;
            DocGrnAmountText = string.Empty;
            OnPropertyChanged(nameof(DocPoLabel));
            OnPropertyChanged(nameof(DocGrnLabel));
            return;
        }

        var item = row.TrackingItem;
        var s = item.SaleItem;
        _docRequiresPo = item.RequirementMode.RequiresPo();
        _docRequiresGrn = item.RequirementMode.RequiresGrn();
        DocSelectedBillSummary =
            $"Bill #{s.BillRefNo} · {item.LocationDisplay} · {CurrencyFormatter.Format(s.NetSales)} · {item.RequirementLabel}";
        DocIsDelivered = item.IsDelivered;
        DocPoNumber = s.PoNumber ?? string.Empty;
        DocGrnNumber = s.GrnNumber ?? string.Empty;
        DocGrnDate = s.GrnDate ?? DateTime.Today;
        DocGrnAmountText = s.GrnAmount.HasValue && s.GrnAmount.Value > 0 ? s.GrnAmount.Value.ToString("F2") : string.Empty;

        OnPropertyChanged(nameof(DocPoLabel));
        OnPropertyChanged(nameof(DocGrnLabel));
    }

    private async Task SaveDocEntryAsync()
    {
        ClearMessages();
        if (DocSelectedParty == null || SelectedDocBill == null)
        {
            StatusErrorMessage = "Click a Party and select a bill first.";
            return;
        }

        var item = SelectedDocBill.TrackingItem;
        var s = item.SaleItem;
        var po = DocPoNumber?.Trim() ?? string.Empty;
        var grn = DocGrnNumber?.Trim() ?? string.Empty;

        if (!DocIsDelivered && (!string.IsNullOrEmpty(po) || !string.IsNullOrEmpty(grn)))
        {
            StatusErrorMessage = "PO / GRN can only be collected after stock is delivered. Turn ON 'Stock Delivered to Party' first.";
            return;
        }

        if (DocIsDelivered && item.RequirementMode.RequiresPo() && string.IsNullOrWhiteSpace(po) && string.IsNullOrWhiteSpace(grn))
        {
            StatusErrorMessage = "Enter PO Number and/or GRN Number for this party.";
            return;
        }

        if (DocIsDelivered && item.RequirementMode.RequiresGrn() && !item.RequirementMode.RequiresPo() && string.IsNullOrWhiteSpace(grn))
        {
            StatusErrorMessage = "GRN Number is required for this party after delivery.";
            return;
        }

        decimal? grnAmount = null;
        if (!string.IsNullOrWhiteSpace(DocGrnAmountText))
        {
            if (!decimal.TryParse(DocGrnAmountText.Trim(), out var parsed) || parsed < 0)
            {
                StatusErrorMessage = "Enter a valid non-negative GRN Amount.";
                return;
            }
            grnAmount = parsed;
        }

        IsBusy = true;
        try
        {
            var delivery = DocIsDelivered ? DeliveryStatus.Delivered : s.DeliveryStatus;
            if (!DocIsDelivered && delivery == DeliveryStatus.Delivered)
                delivery = DeliveryStatus.NotDelivered;

            var result = await _salesService.UpdateSaleDocumentsAsync(
                s.BillRefNo,
                s.BillDate,
                delivery,
                po,
                grn,
                !string.IsNullOrWhiteSpace(grn) ? DocGrnDate : s.GrnDate,
                grnAmount);

            if (!result.Success)
            {
                StatusErrorMessage = result.ErrorMessage;
                return;
            }

            var imgNote = await PersistStagedImagesAsync(
                DocStagedImages,
                s.BillRefNo,
                s.BillDate,
                BillRecordKind.Sale,
                s.PartyId,
                s.PartyName,
                s.SalespersonId);

            var chosenParty = DocSelectedParty;
            await LoadLookupsAsync();
            if (chosenParty != null)
            {
                DocSelectedParty = Parties.FirstOrDefault(p => p.Id.Equals(chosenParty.Id, StringComparison.OrdinalIgnoreCase)) ?? chosenParty;
            }
            SuccessMessage = string.IsNullOrWhiteSpace(imgNote)
                ? $"✓ {result.Message}"
                : $"✓ {result.Message} · {imgNote}";
        }
        catch (Exception ex)
        {
            StatusErrorMessage = $"Failed to save PO / GRN: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task UploadDocImageOnlyAsync()
    {
        ClearMessages();
        if (SelectedDocBill == null)
        {
            StatusErrorMessage = "Select a bill first.";
            return;
        }
        if (DocStagedImages.Count == 0)
        {
            StatusErrorMessage = "Attach at least one compressed image first.";
            return;
        }

        var s = SelectedDocBill.TrackingItem.SaleItem;
        await UploadImageOnlyForSaleAsync(s, DocStagedImages);
    }

    private async Task UploadPaymentReceiptOnlyAsync()
    {
        ClearMessages();
        if (PaymentSelectedSale == null)
        {
            StatusErrorMessage = "Select a bill first.";
            return;
        }
        if (PaymentStagedImages.Count == 0)
        {
            StatusErrorMessage = "Attach at least one compressed receipt image first.";
            return;
        }

        await UploadImageOnlyForSaleAsync(PaymentSelectedSale, PaymentStagedImages);
    }

    private async Task UploadImageOnlyForSaleAsync(Sale sale, ObservableCollection<StagedBillImage> staged)
    {
        IsBusy = true;
        try
        {
            var note = await PersistStagedImagesAsync(
                staged,
                sale.BillRefNo,
                sale.BillDate,
                BillRecordKind.Sale,
                sale.PartyId,
                sale.PartyName,
                sale.SalespersonId);

            SuccessMessage = $"✓ Bill '{sale.BillRefNo}': {note}";
        }
        catch (Exception ex)
        {
            StatusErrorMessage = $"Image upload failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<string?> PersistStagedImagesAsync(
        ObservableCollection<StagedBillImage> staged,
        string billRefNo,
        DateTime billDate,
        string recordKind,
        string? partyId,
        string? partyName,
        string? salespersonId)
    {
        if (staged.Count == 0)
            return null;

        var res = await _salesService.SaveBillImagesAsync(
            billRefNo,
            billDate,
            recordKind,
            staged.ToList(),
            partyId,
            partyName,
            salespersonId);

        if (!res.Success)
            throw new InvalidOperationException(res.ErrorMessage ?? "Failed saving compressed image.");

        staged.Clear();
        return res.Message;
    }

    private void ClearMessages()
    {
        SuccessMessage = null;
        StatusErrorMessage = null;
    }

    private async Task ApplyPartyRuleToNewSaleAsync(Party party)
    {
        try
        {
            var rules = await _salesService.GetPartyRuleBookAsync();
            var resolved = rules.ResolveRequirement(new Sale
            {
                PartyId = party.Id,
                PartyName = party.Name,
                BillDate = SaleBillDate
            });
            SaleGrnRequired = resolved.Mode == DocumentRequirementMode.NotRequired
                ? GrnRequired.No
                : GrnRequired.Yes;
        }
        catch
        {
            // Ignore transient lookup errors during form fill.
        }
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
                var imgNote = await PersistStagedImagesAsync(
                    SaleStagedImages,
                    sale.BillRefNo,
                    sale.BillDate,
                    BillRecordKind.Sale,
                    sale.PartyId,
                    sale.PartyName,
                    sale.SalespersonId);

                var paidNote = sale.PaymentStatus == PaymentStatus.Paid ? $" · {sale.PaymentStatusSummary}" : string.Empty;
                var imgSuffix = string.IsNullOrWhiteSpace(imgNote) ? string.Empty : $" · {imgNote}";
                SuccessMessage = $"✓ Sale '{sale.BillRefNo}' recorded successfully! ({CurrencyFormatter.Format(netSales)}{paidNote}){imgSuffix}";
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
            var selectedSale = PaymentSelectedSale;
            var result = await _salesService.UpdateSalePaymentStatusAsync(
                selectedSale.BillRefNo,
                PaymentSelectedStatus,
                paymentAmount,
                PaymentDate);

            if (result.Success)
            {
                var imgNote = await PersistStagedImagesAsync(
                    PaymentStagedImages,
                    selectedSale.BillRefNo,
                    selectedSale.BillDate,
                    BillRecordKind.Sale,
                    selectedSale.PartyId,
                    selectedSale.PartyName,
                    selectedSale.SalespersonId);

                SuccessMessage = string.IsNullOrWhiteSpace(imgNote)
                    ? $"✓ Payment status for bill '{selectedSale.BillRefNo}' updated to {PaymentSelectedStatus}!"
                    : $"✓ Payment status for bill '{selectedSale.BillRefNo}' updated to {PaymentSelectedStatus} · {imgNote}";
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
                NetSales = -Math.Abs(netSales),
                Reason = ReturnSelectedReason
            };

            var result = await _salesService.AddReturnAsync(ret);
            if (result.Success)
            {
                var imgNote = await PersistStagedImagesAsync(
                    ReturnStagedImages,
                    ret.BillRefNo,
                    ret.BillDate,
                    BillRecordKind.Return,
                    ret.PartyId,
                    ret.PartyName,
                    ret.SalespersonId);

                SuccessMessage = string.IsNullOrWhiteSpace(imgNote)
                    ? $"✓ Return for bill '{ret.BillRefNo}' recorded successfully! ({CurrencyFormatter.Format(ret.NetSales)})"
                    : $"✓ Return for bill '{ret.BillRefNo}' recorded successfully! ({CurrencyFormatter.Format(ret.NetSales)}) · {imgNote}";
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
                var imgNote = await PersistStagedImagesAsync(
                    AmendmentStagedImages,
                    amendment.BillRefNo,
                    amendment.BillDate,
                    BillRecordKind.Amendment,
                    amendment.PartyId,
                    amendment.PartyName,
                    salespersonId: null);

                SuccessMessage = string.IsNullOrWhiteSpace(imgNote)
                    ? $"✓ Amendment for bill '{amendment.BillRefNo}' recorded successfully!"
                    : $"✓ Amendment for bill '{amendment.BillRefNo}' recorded successfully! · {imgNote}";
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

        var sessionUser = await _sessionService.RestoreSessionAsync();
        var liveUser = sessionUser != null ? await _authService.GetUserAsync(sessionUser.Username) ?? sessionUser : null;
        if (liveUser?.Role != Role.Admin)
        {
            IsAdmin = false;
            StatusErrorMessage = "Only an Admin can register or add another salesman.";
            return;
        }

        if (string.IsNullOrWhiteSpace(SalesmanId))
        {
            StatusErrorMessage = "Salesman ID code (e.g. SMN00000) is required.";
            return;
        }

        if (string.IsNullOrWhiteSpace(SalesmanDisplayName))
        {
            StatusErrorMessage = "Salesman Display Name is required.";
            return;
        }

        var id = SalesmanId.Trim().ToUpperInvariant();
        if (!IdGenerator.IsValidSalespersonId(id))
        {
            StatusErrorMessage = "Salesman ID must start with 'SMN' followed by numbers (e.g. SMN00008).";
            return;
        }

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
            IsAdminOnly = IsAdmin && SalesmanIsAdminOnly
        };

        IsBusy = true;
        try
        {
            var saveResult = await _salesService.AddSalespersonAsync(sp);
            if (!saveResult.Success)
            {
                StatusErrorMessage = saveResult.ErrorMessage;
                return;
            }

            if (!sp.IsAdminOnly)
                await _authService.EnsureSalespersonAccountsAsync(new[] { sp });

            SuccessMessage = $"✓ Salesman '{sp.DisplayWithId}' registered successfully! Default login: {sp.Id} / {sp.Id}";

            SalesmanId = string.Empty;
            SalesmanDisplayName = string.Empty;
            SalesmanAliasesText = string.Empty;
            SalesmanIsAdminOnly = false;

            await LoadLookupsAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SavePartyAsync()
    {
        ClearMessages();
        if (string.IsNullOrWhiteSpace(PartyName))
        {
            StatusErrorMessage = "Party Name is required.";
            return;
        }

        IsBusy = true;
        try
        {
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
        finally
        {
            IsBusy = false;
        }
    }
}
