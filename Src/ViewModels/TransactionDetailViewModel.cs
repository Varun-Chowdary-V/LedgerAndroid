using System.Collections.ObjectModel;
using System.Windows.Input;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.ViewModels;

public sealed record DetailFieldRow(string Label, string Value);

public sealed class TransactionDetailViewModel : BaseViewModel, IQueryAttributable
{
    public const string Route = "TransactionDetail";
    public const string RowQueryKey = "TransactionRow";

    private readonly IAliasService _aliasService;

    private string _transactionTypeLabel = "Transaction";
    private string _statusBadgeText = string.Empty;
    private string _primaryTitle = string.Empty;
    private string _subtitle = string.Empty;
    private string _amountDisplay = string.Empty;
    private bool _isPaidStatus;
    private bool _isPendingStatus;
    private bool _isReturnOrAmendment;
    private bool _isNegativeAmount;

    public ObservableCollection<DetailFieldRow> Fields { get; } = new();

    public ICommand GoBackCommand { get; }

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

    public TransactionDetailViewModel(IAliasService aliasService)
    {
        _aliasService = aliasService;
        GoBackCommand = new Command(async () => await Shell.Current.GoToAsync(".."));
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue(RowQueryKey, out var value) && value is TransactionRow row)
        {
            PopulateFromRow(row);
        }
    }

    private void PopulateFromRow(TransactionRow row)
    {
        Fields.Clear();
        IsPaidStatus = false;
        IsPendingStatus = false;
        IsReturnOrAmendment = false;
        IsNegativeAmount = false;

        if (row.SaleItem is { } sale)
        {
            TransactionTypeLabel = "Sale Invoice";
            PrimaryTitle = string.IsNullOrWhiteSpace(sale.PartyName) ? "(No party name)" : sale.PartyName;
            Subtitle = $"Bill {sale.BillRefNo} · {sale.BillDate:dd MMM yyyy}";
            AmountDisplay = CurrencyFormatter.Format(sale.NetSales);
            IsNegativeAmount = sale.NetSales < 0;

            if (sale.PaymentStatus == PaymentStatus.Paid)
            {
                StatusBadgeText = "Paid";
                IsPaidStatus = true;
            }
            else
            {
                StatusBadgeText = "Not Recorded";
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
            AddField("Payment Status", sale.PaymentStatus.ToDisplayString());
            if (sale.PaymentDate.HasValue)
                AddField("Payment Date", sale.PaymentDate.Value.ToString("dd MMM yyyy"));
            if (sale.PaymentAmount.HasValue && sale.PaymentAmount.Value > 0)
                AddField("Payment Amount", CurrencyFormatter.Format(sale.PaymentAmount.Value));

            AddField("GRN Required", sale.GrnRequired.ToDisplayString());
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
