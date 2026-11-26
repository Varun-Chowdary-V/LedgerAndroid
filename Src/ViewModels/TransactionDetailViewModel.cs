using System.Collections.ObjectModel;
using System.Windows.Input;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.Views;

namespace LedgerAndroid.Src.ViewModels;

public sealed record DetailFieldRow(string Label, string Value);

public sealed class TransactionDetailViewModel : BaseViewModel, IQueryAttributable
{
    public const string Route = "TransactionDetail";
    public const string RowQueryKey = "TransactionRow";

    private readonly IAliasService _aliasService;
    private readonly ISalesService? _salesService;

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

    public ObservableCollection<DetailFieldRow> Fields { get; } = new();

    public ICommand GoBackCommand { get; }
    public ICommand OpenCollectDocCommand { get; }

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

    public TransactionDetailViewModel(IAliasService aliasService, ISalesService? salesService = null)
    {
        _aliasService = aliasService;
        _salesService = salesService;
        GoBackCommand = new Command(async () => await Shell.Current.GoToAsync(".."));
        OpenCollectDocCommand = new Command(async () => await OpenCollectDocAsync());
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

        if (row.SaleItem is { } sale)
        {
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
}
