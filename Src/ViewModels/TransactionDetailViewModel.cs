using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.Views;

namespace LedgerAndroid.Src.ViewModels;

public sealed record DetailFieldRow(string Label, string Value);

public sealed class BillImageItemViewModel : INotifyPropertyChanged
{
    private bool _isExpanded;
    private bool _isLoading;
    private ImageSource? _previewSource;
    private string? _errorMessage;

    public BillImageAttachment Attachment { get; }
    public bool CanDelete { get; }
    public byte[]? DecompressedBytes { get; set; }

    public string FileName => string.IsNullOrWhiteSpace(Attachment.FileName) ? "Bill Image" : Attachment.FileName;
    public string Category => string.IsNullOrWhiteSpace(Attachment.Category) ? BillImageCategory.Sale : Attachment.Category;

    public string MetaLine
    {
        get
        {
            var who = string.IsNullOrWhiteSpace(Attachment.UploadedBy)
                ? "User"
                : string.IsNullOrWhiteSpace(Attachment.UploadedByRole)
                    ? Attachment.UploadedBy
                    : $"{Attachment.UploadedBy} ({Attachment.UploadedByRole})";
            return $"{who} · {Attachment.CreatedAtUtc.ToLocalTime():dd MMM yyyy, hh:mm tt} · {StagedBillImage.FormatBytes(Attachment.CompressedBytes)} compressed";
        }
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            _isExpanded = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ToggleButtonText));
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            if (_isLoading == value) return;
            _isLoading = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsNotLoading));
            OnPropertyChanged(nameof(ToggleButtonText));
        }
    }

    public bool IsNotLoading => !_isLoading;
    public string ToggleButtonText => IsLoading ? "Opening..." : (IsExpanded ? "Hide Image" : "Open Image");

    public ImageSource? PreviewSource
    {
        get => _previewSource;
        set
        {
            if (Equals(_previewSource, value)) return;
            _previewSource = value;
            OnPropertyChanged();
        }
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set
        {
            if (_errorMessage == value) return;
            _errorMessage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(_errorMessage);

    public event PropertyChangedEventHandler? PropertyChanged;

    public BillImageItemViewModel(BillImageAttachment attachment, bool canDelete)
    {
        Attachment = attachment;
        CanDelete = canDelete;
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class TransactionDetailViewModel : BaseViewModel, IQueryAttributable
{
    public const string Route = "TransactionDetail";
    public const string RowQueryKey = "TransactionRow";

    private readonly IAliasService _aliasService;
    private readonly ISalesService? _salesService;
    private readonly ISessionService? _sessionService;

    private string _transactionTypeLabel = "Transaction";
    private string _statusBadgeText = string.Empty;
    private string _primaryTitle = string.Empty;
    private string _subtitle = string.Empty;
    private string _amountDisplay = string.Empty;
    private bool _isPaidStatus;
    private bool _isPendingStatus;
    private bool _isReturnOrAmendment;
    private bool _isNegativeAmount;
    private bool _isSaleRecord;
    private TransactionRow? _currentRow;
    private SaleDocumentTrackingItem? _currentDocItem;

    private string? _recordBillRefNo;
    private DateTime _recordBillDate;
    private string _recordKind = BillRecordKind.Sale;
    private string? _recordPartyId;
    private string? _recordPartyName;
    private string? _recordSalespersonId;

    private bool _isLoadingImages;
    private bool _showInlineUpload;
    private string? _imageUploadStatus;
    private string _inlineUploadCategory = BillImageCategory.Sale;

    public ObservableCollection<DetailFieldRow> Fields { get; } = new();
    public ObservableCollection<BillImageItemViewModel> AttachedImages { get; } = new();
    public ObservableCollection<StagedBillImage> InlineStagedImages { get; } = new();

    public ICommand GoBackCommand { get; }
    public ICommand OpenCollectDocCommand { get; }
    public ICommand ToggleImageCommand { get; }
    public ICommand ViewFullScreenCommand { get; }
    public ICommand ShareImageCommand { get; }
    public ICommand DeleteImageCommand { get; }
    public ICommand ToggleInlineUploadCommand { get; }
    public ICommand SaveInlineImagesCommand { get; }

    public string TransactionTypeLabel
    {
        get => _transactionTypeLabel;
        private set => SetProperty(ref _transactionTypeLabel, value);
    }

    public string StatusBadgeText
    {
        get => _statusBadgeText;
        private set => SetProperty(ref _statusBadgeText, value);
    }

    public string PrimaryTitle
    {
        get => _primaryTitle;
        private set => SetProperty(ref _primaryTitle, value);
    }

    public string Subtitle
    {
        get => _subtitle;
        private set => SetProperty(ref _subtitle, value);
    }

    public string AmountDisplay
    {
        get => _amountDisplay;
        private set => SetProperty(ref _amountDisplay, value);
    }

    public bool IsPaidStatus
    {
        get => _isPaidStatus;
        private set => SetProperty(ref _isPaidStatus, value);
    }

    public bool IsPendingStatus
    {
        get => _isPendingStatus;
        private set => SetProperty(ref _isPendingStatus, value);
    }

    public bool IsReturnOrAmendment
    {
        get => _isReturnOrAmendment;
        private set => SetProperty(ref _isReturnOrAmendment, value);
    }

    public bool IsNegativeAmount
    {
        get => _isNegativeAmount;
        private set => SetProperty(ref _isNegativeAmount, value);
    }

    public bool IsSaleRecord
    {
        get => _isSaleRecord;
        private set => SetProperty(ref _isSaleRecord, value);
    }

    public bool IsLoadingImages
    {
        get => _isLoadingImages;
        private set
        {
            if (SetProperty(ref _isLoadingImages, value))
                OnPropertyChanged(nameof(HasNoAttachedImages));
        }
    }

    public bool HasAttachedImages => AttachedImages.Count > 0;
    public bool HasNoAttachedImages => !IsLoadingImages && AttachedImages.Count == 0;
    public string ImagesSectionTitle => AttachedImages.Count > 0
        ? $"Bill & Receipt Images ({AttachedImages.Count})"
        : "Bill & Receipt Images";

    public bool ShowInlineUpload
    {
        get => _showInlineUpload;
        private set
        {
            if (SetProperty(ref _showInlineUpload, value))
                OnPropertyChanged(nameof(UploadToggleButtonText));
        }
    }

    public string UploadToggleButtonText => ShowInlineUpload ? "Cancel" : "+ Upload Image";
    public bool CanSaveInlineImages => InlineStagedImages.Count > 0;

    public string InlineUploadCategory
    {
        get => _inlineUploadCategory;
        private set => SetProperty(ref _inlineUploadCategory, value);
    }

    public string? ImageUploadStatus
    {
        get => _imageUploadStatus;
        private set
        {
            if (SetProperty(ref _imageUploadStatus, value))
                OnPropertyChanged(nameof(HasImageUploadStatus));
        }
    }

    public bool HasImageUploadStatus => !string.IsNullOrWhiteSpace(_imageUploadStatus);
    public bool HasValidRecordRef => !string.IsNullOrWhiteSpace(_recordBillRefNo);

    public TransactionDetailViewModel(
        IAliasService aliasService,
        ISalesService? salesService = null,
        ISessionService? sessionService = null)
    {
        _aliasService = aliasService;
        _salesService = salesService;
        _sessionService = sessionService;
        GoBackCommand = new Command(async () => await Shell.Current.GoToAsync(".."));
        OpenCollectDocCommand = new Command(async () => await OpenCollectDocAsync());
        ToggleImageCommand = new Command<BillImageItemViewModel>(async item => await ToggleImageAsync(item));
        ViewFullScreenCommand = new Command<BillImageItemViewModel>(async item => await ViewFullScreenAsync(item));
        ShareImageCommand = new Command<BillImageItemViewModel>(async item => await ShareImageAsync(item));
        DeleteImageCommand = new Command<BillImageItemViewModel>(async item => await DeleteImageAsync(item));
        ToggleInlineUploadCommand = new Command(() =>
        {
            ImageUploadStatus = null;
            ShowInlineUpload = !ShowInlineUpload;
        });
        SaveInlineImagesCommand = new Command(async () => await SaveInlineImagesAsync());

        InlineStagedImages.CollectionChanged += (_, _) => OnPropertyChanged(nameof(CanSaveInlineImages));
    }

    public async void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue(RowQueryKey, out var value) && value is TransactionRow row)
        {
            _currentRow = row;
            var rules = _salesService != null
                ? await _salesService.GetPartyRuleBookAsync()
                : PartyRuleBook.CreateDefault();
            PopulateFromRow(row, rules);
            await LoadAttachedImagesAsync(allowRemoteRefresh: true);
        }
    }

    private async Task OpenCollectDocAsync()
    {
        if (_salesService == null || _currentDocItem == null || _currentRow == null || Shell.Current == null)
            return;

        var modal = new CollectDocumentModalPage(_salesService, _currentDocItem);
        await Shell.Current.Navigation.PushModalAsync(modal);
        var res = await modal.ResultTask;
        if (res is { Success: true })
        {
            var rules = await _salesService.GetPartyRuleBookAsync();
            PopulateFromRow(_currentRow, rules);
            await LoadAttachedImagesAsync(allowRemoteRefresh: false);
        }
    }

    private void PopulateFromRow(TransactionRow row, PartyRuleBook rules)
    {
        Fields.Clear();
        IsPaidStatus = false;
        IsPendingStatus = false;
        IsReturnOrAmendment = false;
        IsNegativeAmount = false;
        IsSaleRecord = false;
        _currentDocItem = null;
        _recordBillRefNo = null;
        _recordBillDate = DateTime.Today;
        _recordKind = BillRecordKind.Sale;
        _recordPartyId = null;
        _recordPartyName = null;
        _recordSalespersonId = null;
        InlineUploadCategory = BillImageCategory.Sale;

        if (row.SaleItem is { } sale)
        {
            _recordBillRefNo = sale.BillRefNo;
            _recordBillDate = sale.BillDate;
            _recordKind = BillRecordKind.Sale;
            _recordPartyId = sale.PartyId;
            _recordPartyName = sale.PartyName;
            _recordSalespersonId = sale.SalespersonId;
            InlineUploadCategory = sale.HasGrnRecorded || sale.GrnRequired == GrnRequired.Yes
                ? BillImageCategory.PoGrn
                : BillImageCategory.Receipt;

            IsSaleRecord = true;
            TransactionTypeLabel = "Sale Invoice";
            PrimaryTitle = string.IsNullOrWhiteSpace(sale.PartyName) ? "(No party name)" : sale.PartyName;
            Subtitle = $"Bill {sale.BillRefNo} · {sale.BillDate:dd MMM yyyy}";
            AmountDisplay = CurrencyFormatter.Format(sale.NetSales);
            IsNegativeAmount = sale.NetSales < 0;

            if (sale.PaymentStatus == PaymentStatus.Paid)
            {
                StatusBadgeText = sale.PaymentStatusSummary;
                IsPaidStatus = true;
            }
            else
            {
                StatusBadgeText = "Payment / GRN Pending";
                IsPendingStatus = true;
            }

            var spDisplay = ResolveSalespersonDisplay(sale.SalespersonId, sale.SalespersonRaw);

            AddField("Bill Reference No", sale.BillRefNo);
            AddField("Bill Date", sale.BillDate.ToString("dd MMM yyyy"));
            AddField("Month", sale.Month);
            AddField("Party ID", sale.PartyId);
            AddField("Party Name", sale.PartyName);
            AddField("Salesperson", spDisplay);
            AddField("Net Sales Amount", CurrencyFormatter.Format(sale.NetSales));
            if (sale.CrAdj != 0)
                AddField("Credit Adjustment", CurrencyFormatter.Format(sale.CrAdj));

            AddField("Delivery Status", sale.DeliveryStatus.ToDisplayString());
            AddField("Payment / GRN Status", sale.PaymentStatusSummary);
            if (sale.PaymentDate.HasValue)
                AddField("Direct Payment Date", sale.PaymentDate.Value.ToString("dd MMM yyyy"));
            if (sale.PaymentAmount.HasValue && sale.PaymentAmount.Value > 0)
                AddField("Direct Payment Amount", CurrencyFormatter.Format(sale.PaymentAmount.Value));

            var resolvedRule = rules.ResolveRequirement(sale);
            var hasPo = !string.IsNullOrWhiteSpace(sale.PoNumber);
            var hasGrn = sale.HasGrnRecorded;
            var poOk = !resolvedRule.Mode.RequiresPo() || hasPo;
            var grnOk = !resolvedRule.Mode.RequiresGrn() || hasGrn;
            var isCollected = resolvedRule.Mode != DocumentRequirementMode.NotRequired && poOk && grnOk;
            _currentDocItem = new SaleDocumentTrackingItem(
                sale,
                resolvedRule.Mode,
                resolvedRule.AppliedScope,
                resolvedRule.PartyParts.GroupKey,
                resolvedRule.PartyParts.GroupDisplayName,
                resolvedRule.PartyParts.LocationKey,
                resolvedRule.PartyParts.LocationDisplay,
                sale.DeliveryStatus == DeliveryStatus.Delivered,
                hasPo,
                hasGrn,
                isCollected,
                spDisplay,
                isCollected ? "Complete" : "Pending");

            AddField("Party Group", resolvedRule.PartyParts.GroupDisplayName);
            if (!string.IsNullOrWhiteSpace(resolvedRule.PartyParts.LocationDisplay))
                AddField("Branch / Location", resolvedRule.PartyParts.LocationDisplay);
            AddField("PO / GRN Policy", $"{resolvedRule.Mode.ToDisplayLabel()} ({resolvedRule.AppliedScope})");

            AddField("Excel GRN Flag", sale.GrnRequired.ToDisplayString());
            if (!string.IsNullOrWhiteSpace(sale.GrnNumber))
                AddField("GRN Number", sale.GrnNumber);
            if (sale.GrnDate.HasValue)
                AddField("GRN Date", sale.GrnDate.Value.ToString("dd MMM yyyy"));
            if (sale.GrnAmount.HasValue && sale.GrnAmount.Value != 0)
                AddField("GRN Amount", CurrencyFormatter.Format(sale.GrnAmount.Value));

            if (!string.IsNullOrWhiteSpace(sale.PoNumber))
                AddField("PO Number", sale.PoNumber);
            if (sale.Damage.HasValue && sale.Damage.Value != 0)
                AddField("Damage", CurrencyFormatter.Format(sale.Damage.Value));
            if (!string.IsNullOrWhiteSpace(sale.Remarks))
                AddField("Remarks", sale.Remarks);
            if (sale.IsDuplicateBillRef)
                AddField("Duplicate Flag", "Duplicate bill reference detected");
        }
        else if (row.ReturnItem is { } ret)
        {
            _recordBillRefNo = ret.BillRefNo;
            _recordBillDate = ret.BillDate;
            _recordKind = BillRecordKind.Return;
            _recordPartyId = ret.PartyId;
            _recordPartyName = ret.PartyName;
            _recordSalespersonId = ret.SalespersonId;
            InlineUploadCategory = BillImageCategory.Return;

            var negativeAmount = -Math.Abs(ret.NetSales);
            TransactionTypeLabel = "Sales Return";
            StatusBadgeText = "Return";
            IsReturnOrAmendment = true;
            IsNegativeAmount = true;
            PrimaryTitle = string.IsNullOrWhiteSpace(ret.PartyName) ? "(No party name)" : ret.PartyName;
            Subtitle = $"Bill {ret.BillRefNo} · {ret.BillDate:dd MMM yyyy}";
            AmountDisplay = CurrencyFormatter.Format(negativeAmount);

            var spDisplay = ResolveSalespersonDisplay(ret.SalespersonId, ret.SalespersonRaw);

            AddField("Bill Reference No", ret.BillRefNo);
            AddField("Return Date", ret.BillDate.ToString("dd MMM yyyy"));
            AddField("Month", ret.Month);
            AddField("Party ID", ret.PartyId);
            AddField("Party Name", ret.PartyName);
            AddField("Salesperson", spDisplay);
            AddField("Return Amount", CurrencyFormatter.Format(negativeAmount));
            AddField("Reason", string.IsNullOrWhiteSpace(ret.Reason) ? "Not specified" : ret.Reason);
        }
        else if (row.AmendmentItem is { } amd)
        {
            _recordBillRefNo = amd.BillRefNo;
            _recordBillDate = amd.BillDate;
            _recordKind = BillRecordKind.Amendment;
            _recordPartyId = amd.PartyId;
            _recordPartyName = amd.PartyName;
            _recordSalespersonId = null;
            InlineUploadCategory = BillImageCategory.Amendment;

            TransactionTypeLabel = "Bill Amendment";
            StatusBadgeText = "Amendment";
            IsReturnOrAmendment = true;
            IsNegativeAmount = amd.NetSales < 0;
            PrimaryTitle = string.IsNullOrWhiteSpace(amd.PartyName) ? "(No party name)" : amd.PartyName;
            Subtitle = $"Bill {amd.BillRefNo} · {amd.BillDate:dd MMM yyyy}";
            AmountDisplay = CurrencyFormatter.Format(amd.NetSales);

            AddField("Bill Reference No", amd.BillRefNo);
            AddField("Amendment Date", amd.BillDate.ToString("dd MMM yyyy"));
            AddField("Party ID", amd.PartyId);
            AddField("Party Name", amd.PartyName);
            AddField("Net Amount", CurrencyFormatter.Format(amd.NetSales));
            AddField("Amendment Details", string.IsNullOrWhiteSpace(amd.AmendmentText) ? "None recorded" : amd.AmendmentText);
        }
        else
        {
            TransactionTypeLabel = "Transaction";
            StatusBadgeText = "Record";
            PrimaryTitle = row.Title;
            Subtitle = row.Subtitle;
            AmountDisplay = row.AmountDisplay;
            IsNegativeAmount = row.IsNegative;
            AddField("Details", row.Detail);
        }
    }

    private string ResolveSalespersonDisplay(string spId, string raw)
    {
        if (!string.IsNullOrWhiteSpace(spId))
        {
            var sp = _aliasService.GetSalespersonById(spId);
            if (sp is not null)
                return sp.DisplayWithId;
            return string.IsNullOrWhiteSpace(raw) ? spId : $"{spId} - {raw}";
        }

        return string.IsNullOrWhiteSpace(raw) ? "Unassigned" : raw;
    }

    private void AddField(string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            Fields.Add(new DetailFieldRow(label, value));
    }

    private async Task LoadAttachedImagesAsync(bool allowRemoteRefresh)
    {
        OnPropertyChanged(nameof(HasValidRecordRef));
        AttachedImages.Clear();
        NotifyImageCollectionChanged();

        if (_salesService == null || string.IsNullOrWhiteSpace(_recordBillRefNo))
            return;

        IsLoadingImages = true;
        try
        {
            var session = _sessionService != null ? await _sessionService.RestoreSessionAsync() : null;
            var isAdmin = session?.Role == Role.Admin;
            var currentUser = !string.IsNullOrWhiteSpace(session?.FullName) ? session.FullName : session?.Username;

            var list = await _salesService.GetBillImagesForRecordAsync(
                _recordBillRefNo,
                _recordBillDate,
                _recordKind,
                allowRemoteRefresh);

            // Every item starts strictly collapsed (IsExpanded = false) until user taps Open Image.
            foreach (var img in list)
            {
                var canDelete = isAdmin ||
                    (!string.IsNullOrWhiteSpace(currentUser) &&
                     string.Equals(img.UploadedBy, currentUser, StringComparison.OrdinalIgnoreCase));
                AttachedImages.Add(new BillImageItemViewModel(img, canDelete));
            }
        }
        catch (Exception ex)
        {
            Logger.Warning($"Failed loading attached bill images: {ex.Message}");
        }
        finally
        {
            IsLoadingImages = false;
            NotifyImageCollectionChanged();
        }
    }

    private async Task ToggleImageAsync(BillImageItemViewModel? item)
    {
        if (item == null || _salesService == null)
            return;

        if (item.IsExpanded)
        {
            item.IsExpanded = false;
            item.PreviewSource = null;
            item.DecompressedBytes = null;
            return;
        }

        if (!await EnsureDecompressedAsync(item))
            return;

        var bytesCopy = item.DecompressedBytes!;
        item.PreviewSource = ImageSource.FromStream(() => new MemoryStream(bytesCopy, writable: false));
        item.IsExpanded = true;
    }

    private async Task ViewFullScreenAsync(BillImageItemViewModel? item)
    {
        if (item == null || Shell.Current == null)
            return;

        if (!await EnsureDecompressedAsync(item))
            return;

        var modal = new BillImageViewerModalPage(
            $"{item.Category} · {item.FileName}",
            item.MetaLine,
            item.FileName,
            item.DecompressedBytes!);

        await Shell.Current.Navigation.PushModalAsync(modal);
    }

    private async Task ShareImageAsync(BillImageItemViewModel? item)
    {
        if (item == null || !await EnsureDecompressedAsync(item))
            return;

        try
        {
            var tempPath = Path.Combine(FileSystem.CacheDirectory, item.FileName);
            await File.WriteAllBytesAsync(tempPath, item.DecompressedBytes!);
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = item.FileName,
                File = new ShareFile(tempPath)
            });
        }
        catch (Exception ex)
        {
            item.ErrorMessage = $"Share failed: {ex.Message}";
        }
    }

    private async Task DeleteImageAsync(BillImageItemViewModel? item)
    {
        if (item == null || _salesService == null || Shell.Current == null)
            return;

        var confirm = await Shell.Current.DisplayAlertAsync(
            "Remove Image",
            $"Remove '{item.FileName}' from this bill?",
            "Remove",
            "Cancel");
        if (!confirm)
            return;

        item.IsLoading = true;
        item.ErrorMessage = null;
        try
        {
            var res = await _salesService.DeleteBillImageAsync(item.Attachment);
            if (!res.Success)
            {
                item.ErrorMessage = res.ErrorMessage;
                return;
            }

            AttachedImages.Remove(item);
            NotifyImageCollectionChanged();
        }
        finally
        {
            item.IsLoading = false;
        }
    }

    private async Task SaveInlineImagesAsync()
    {
        if (_salesService == null || string.IsNullOrWhiteSpace(_recordBillRefNo) || InlineStagedImages.Count == 0)
            return;

        ImageUploadStatus = null;
        IsBusy = true;
        try
        {
            var res = await _salesService.SaveBillImagesAsync(
                _recordBillRefNo,
                _recordBillDate,
                _recordKind,
                InlineStagedImages.ToList(),
                _recordPartyId,
                _recordPartyName,
                _recordSalespersonId);

            if (!res.Success)
            {
                ImageUploadStatus = res.ErrorMessage ?? "Image upload failed.";
                return;
            }

            InlineStagedImages.Clear();
            ShowInlineUpload = false;
            ImageUploadStatus = res.Message;
            await LoadAttachedImagesAsync(allowRemoteRefresh: false);
        }
        catch (Exception ex)
        {
            ImageUploadStatus = $"Image upload failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<bool> EnsureDecompressedAsync(BillImageItemViewModel item)
    {
        if (item.DecompressedBytes is { Length: > 0 })
            return true;

        if (_salesService == null)
            return false;

        item.ErrorMessage = null;
        item.IsLoading = true;
        try
        {
            var opened = await _salesService.OpenAndDecompressBillImageAsync(item.Attachment);
            if (!opened.Success || opened.ImageBytes == null || opened.ImageBytes.Length == 0)
            {
                item.ErrorMessage = opened.ErrorMessage ?? "Could not decompress image.";
                return false;
            }

            item.DecompressedBytes = opened.ImageBytes;
            return true;
        }
        finally
        {
            item.IsLoading = false;
        }
    }

    private void NotifyImageCollectionChanged()
    {
        OnPropertyChanged(nameof(HasAttachedImages));
        OnPropertyChanged(nameof(HasNoAttachedImages));
        OnPropertyChanged(nameof(ImagesSectionTitle));
    }
}
