using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.Views;

public partial class CollectDocumentModalPage : ContentPage
{
    private readonly ISalesService _salesService;
    private readonly SaleDocumentTrackingItem _item;
    private readonly TaskCompletionSource<OperationResult?> _tcs = new();
    private bool _isSaving;

    public Task<OperationResult?> ResultTask => _tcs.Task;

    public CollectDocumentModalPage(ISalesService salesService, SaleDocumentTrackingItem item)
    {
        InitializeComponent();
        _salesService = salesService;
        _item = item;

        PartyLabel.Text = item.SaleItem.PartyName;
        BillInfoLabel.Text =
            $"Bill #{item.SaleItem.BillRefNo} · {item.SaleItem.BillDate:dd MMM yyyy} · {CurrencyFormatter.Format(item.SaleItem.NetSales)} · {item.LocationDisplay}";
        RequirementLabel.Text = $"Requirement: {item.RequirementLabel}";

        DeliveredSwitch.IsToggled = item.IsDelivered;
        PoEntry.Text = item.SaleItem.PoNumber ?? string.Empty;
        GrnEntry.Text = item.SaleItem.GrnNumber ?? string.Empty;
        GrnDatePicker.Date = item.SaleItem.GrnDate ?? DateTime.Today;
        GrnAmountEntry.Text = item.SaleItem.GrnAmount.HasValue && item.SaleItem.GrnAmount.Value > 0
            ? item.SaleItem.GrnAmount.Value.ToString("F2")
            : string.Empty;

        PoTitleLabel.Text = item.RequirementMode.RequiresPo() ? "PO Number *" : "PO Number (Optional)";
        GrnTitleLabel.Text = item.RequirementMode.RequiresGrn() ? "GRN Number *" : "GRN Number";
    }

    private async void OnSaveClicked(object? sender, EventArgs e)
    {
        if (_isSaving)
            return;

        ErrorBanner.IsVisible = false;
        var po = PoEntry.Text?.Trim() ?? string.Empty;
        var grn = GrnEntry.Text?.Trim() ?? string.Empty;
        var isDelivered = DeliveredSwitch.IsToggled;

        if (!isDelivered && (!string.IsNullOrEmpty(po) || !string.IsNullOrEmpty(grn)))
        {
            ShowError("PO and GRN can only be collected after stock is delivered. Turn ON 'Stock Delivered to Party' if stock has been delivered.");
            return;
        }

        if (isDelivered && _item.RequirementMode.RequiresPo() && string.IsNullOrWhiteSpace(po) && string.IsNullOrWhiteSpace(grn))
        {
            ShowError("Enter the PO Number and/or GRN Number collected from this party.");
            return;
        }

        if (isDelivered && _item.RequirementMode.RequiresGrn() && !_item.RequirementMode.RequiresPo() && string.IsNullOrWhiteSpace(grn))
        {
            ShowError("GRN Number is required for this party after delivery.");
            return;
        }

        decimal? grnAmount = null;
        if (!string.IsNullOrWhiteSpace(GrnAmountEntry.Text))
        {
            if (!decimal.TryParse(GrnAmountEntry.Text.Trim(), out var parsed) || parsed < 0)
            {
                ShowError("Enter a valid non-negative GRN Amount.");
                return;
            }
            grnAmount = parsed;
        }

        _isSaving = true;
        SavingBar.IsLoading = true;
        try
        {
            var delivery = isDelivered ? DeliveryStatus.Delivered : _item.SaleItem.DeliveryStatus;
            if (!isDelivered && delivery == DeliveryStatus.Delivered)
                delivery = DeliveryStatus.NotDelivered;

            var result = await _salesService.UpdateSaleDocumentsAsync(
                _item.SaleItem.BillRefNo,
                _item.SaleItem.BillDate,
                delivery,
                po,
                grn,
                !string.IsNullOrWhiteSpace(grn) ? GrnDatePicker.Date : _item.SaleItem.GrnDate,
                grnAmount);

            if (!result.Success)
            {
                ShowError(result.ErrorMessage ?? "Failed to save PO/GRN details.");
                return;
            }

            if (ImageUploadView.StagedImages.Count > 0)
            {
                var imgRes = await _salesService.SaveBillImagesAsync(
                    _item.SaleItem.BillRefNo,
                    _item.SaleItem.BillDate,
                    BillRecordKind.Sale,
                    ImageUploadView.StagedImages.ToList(),
                    _item.SaleItem.PartyId,
                    _item.SaleItem.PartyName,
                    _item.SaleItem.SalespersonId);

                if (!imgRes.Success)
                {
                    ShowError(imgRes.ErrorMessage ?? "PO/GRN saved, but image upload failed.");
                    return;
                }

                result = OperationResult.Ok($"{result.Message} {imgRes.Message}");
            }

            _tcs.TrySetResult(result);
            await Navigation.PopModalAsync();
        }
        catch (Exception ex)
        {
            ShowError($"Save failed: {ex.Message}");
        }
        finally
        {
            SavingBar.IsLoading = false;
            _isSaving = false;
        }
    }

    private async void OnCancelClicked(object? sender, EventArgs e)
    {
        _tcs.TrySetResult(null);
        await Navigation.PopModalAsync();
    }

    protected override bool OnBackButtonPressed()
    {
        _tcs.TrySetResult(null);
        return base.OnBackButtonPressed();
    }

    private void ShowError(string message)
    {
        ErrorLabel.Text = message;
        ErrorBanner.IsVisible = true;
    }
}
