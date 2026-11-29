using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;

namespace LedgerAndroid.Src.Views;

public partial class ExportReportModalPage : ContentPage
{
    public static async Task<ExportReportOptions?> PromptAsync(
        DateTime? activeFrom,
        DateTime? activeTo,
        LedgerDateBounds bounds,
        string? activeSalespersonDisplay = null)
    {
        var nav = Shell.Current?.Navigation;
        if (nav == null)
        {
            var fallbackFrom = (activeFrom ?? bounds.MinDate ?? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1)).Date;
            var fallbackTo = (activeTo ?? bounds.MaxDate ?? DateTime.Today).Date;
            if (fallbackTo < fallbackFrom) fallbackTo = fallbackFrom;
            return new ExportReportOptions(fallbackFrom, fallbackTo, FullLedgerData: true, IncludeAllSalespeople: false);
        }

        var modal = new ExportReportModalPage(activeFrom, activeTo, bounds, activeSalespersonDisplay);
        await nav.PushModalAsync(modal);
        return await modal.ResultTask;
    }

    public static async Task<ReportExportResult> ExecuteExportAsync(
        ISalesService salesService,
        IReportExportService reportExport,
        ExportReportOptions options,
        string? activeSalespersonId,
        string? activeSalespersonDisplay,
        CancellationToken ct = default)
    {
        var targetSpId = options.IncludeAllSalespeople ? null : activeSalespersonId;
        var targetSpLabel = options.IncludeAllSalespeople ? null : activeSalespersonDisplay;

        var exportFilter = new SalesFilter
        {
            DateFrom = options.FromDate.Date,
            DateTo = options.ToDate.Date,
            SalespersonId = targetSpId,
            Page = 1,
            PageSize = int.MaxValue
        };

        if (options.FullLedgerData)
        {
            var snapshot = await salesService.GetLedgerExportSnapshotAsync(exportFilter, ct);
            var allSpCards = await salesService.GetSalespersonSummariesAsync(exportFilter, ct);
            var spCards = string.IsNullOrWhiteSpace(targetSpId)
                ? allSpCards
                : allSpCards.Where(c => string.Equals(c.Id?.Trim(), targetSpId.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

            return await reportExport.ExportSalesLedgerReportAsync(
                options.FromDate.Date,
                options.ToDate.Date,
                targetSpLabel,
                snapshot,
                spCards,
                ct);
        }

        var overview = await salesService.GetDocumentOverviewAsync(exportFilter, ct);
        var oldPage = await salesService.GetDocumentTrackingItemsAsync(
            exportFilter,
            partyGroupKey: null,
            collectionFilter: DocumentCollectionFilter.AllUncollected,
            olderThanOneMonth: true,
            ct: ct);
        var allPendingPage = await salesService.GetDocumentTrackingItemsAsync(
            exportFilter,
            partyGroupKey: null,
            collectionFilter: DocumentCollectionFilter.AllUncollected,
            olderThanOneMonth: null,
            ct: ct);

        var periodDescription = $"{options.FromDate:dd MMM yyyy} to {options.ToDate:dd MMM yyyy}";
        return await reportExport.ExportPendingDocumentsReportAsync(
            periodDescription,
            targetSpLabel,
            overview,
            oldPage.Items,
            allPendingPage.Items,
            ct);
    }

    private readonly LedgerDateBounds _bounds;
    private readonly TaskCompletionSource<ExportReportOptions?> _tcs = new();
    private bool _fullLedgerData = true;
    private bool _hasCompleted;

    public Task<ExportReportOptions?> ResultTask => _tcs.Task;

    public ExportReportModalPage(
        DateTime? activeFrom,
        DateTime? activeTo,
        LedgerDateBounds bounds,
        string? activeSalespersonDisplay = null)
    {
        InitializeComponent();
        _bounds = bounds;

        var fallbackMin = bounds.MinDate ?? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var fallbackMax = bounds.MaxDate ?? DateTime.Today;
        if (fallbackMax < fallbackMin)
            fallbackMax = fallbackMin;

        var initialFrom = (activeFrom ?? fallbackMin).Date;
        var initialTo = (activeTo ?? fallbackMax).Date;
        if (initialTo < initialFrom)
            initialTo = initialFrom;

        FromDatePicker.Date = initialFrom;
        ToDatePicker.Date = initialTo;

        AvailableRangeLabel.Text = bounds.HasRecords
            ? $"Ledger records span {bounds.MinDate:dd MMM yyyy} to {bounds.MaxDate:dd MMM yyyy}."
            : "Select the date range to include in your Excel export.";

        if (!string.IsNullOrWhiteSpace(activeSalespersonDisplay))
        {
            SalespersonScopeCard.IsVisible = true;
            SalespersonScopeTitle.Text = $"Filtered to {activeSalespersonDisplay}";
        }

        UpdateModeButtonsVisuals();
    }

    private void OnAllDataPresetClicked(object? sender, EventArgs e)
    {
        var min = _bounds.MinDate ?? new DateTime(DateTime.Today.Year, 4, 1);
        var max = _bounds.MaxDate ?? DateTime.Today;
        if (max < min) max = min;
        FromDatePicker.Date = min.Date;
        ToDatePicker.Date = max.Date;
        ErrorBanner.IsVisible = false;
    }

    private void OnThisMonthPresetClicked(object? sender, EventArgs e)
    {
        var today = DateTime.Today;
        FromDatePicker.Date = new DateTime(today.Year, today.Month, 1);
        ToDatePicker.Date = today;
        ErrorBanner.IsVisible = false;
    }

    private void OnLastMonthPresetClicked(object? sender, EventArgs e)
    {
        var firstOfThisMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var from = firstOfThisMonth.AddMonths(-1);
        var to = firstOfThisMonth.AddDays(-1);
        FromDatePicker.Date = from;
        ToDatePicker.Date = to;
        ErrorBanner.IsVisible = false;
    }

    private void OnLast3MonthsPresetClicked(object? sender, EventArgs e)
    {
        var today = DateTime.Today;
        FromDatePicker.Date = today.AddMonths(-3);
        ToDatePicker.Date = today;
        ErrorBanner.IsVisible = false;
    }

    private void OnFinancialYearPresetClicked(object? sender, EventArgs e)
    {
        var today = DateTime.Today;
        var fyStartYear = today.Month >= 4 ? today.Year : today.Year - 1;
        FromDatePicker.Date = new DateTime(fyStartYear, 4, 1);
        ToDatePicker.Date = today;
        ErrorBanner.IsVisible = false;
    }

    private void OnSelectFullLedgerClicked(object? sender, EventArgs e)
    {
        _fullLedgerData = true;
        UpdateModeButtonsVisuals();
    }

    private void OnSelectPendingOnlyClicked(object? sender, EventArgs e)
    {
        _fullLedgerData = false;
        UpdateModeButtonsVisuals();
    }

    private void UpdateModeButtonsVisuals()
    {
        var activeBtn = _fullLedgerData ? FullLedgerButton : PendingOnlyButton;
        var inactiveBtn = _fullLedgerData ? PendingOnlyButton : FullLedgerButton;

        if (Application.Current?.Resources.TryGetValue("Primary", out var primary) == true && primary is Color primaryColor)
            activeBtn.BackgroundColor = primaryColor;
        if (Application.Current?.Resources.TryGetValue("TextOnPrimary", out var onPrimary) == true && onPrimary is Color onPrimaryColor)
            activeBtn.TextColor = onPrimaryColor;

        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        var subtleKey = isDark ? "SubtleSurfaceDark" : "SubtleSurface";
        var textKey = isDark ? "Gray100" : "Gray900";
        if (Application.Current?.Resources.TryGetValue(subtleKey, out var subtle) == true && subtle is Color subtleColor)
            inactiveBtn.BackgroundColor = subtleColor;
        if (Application.Current?.Resources.TryGetValue(textKey, out var text) == true && text is Color textColor)
            inactiveBtn.TextColor = textColor;

        ModeDescriptionLabel.Text = _fullLedgerData
            ? "Includes Summary, all Sales (collected, paid, pending & no-GRN), Returns, Amendments, Pending PO/GRN, and Salesperson Summary sheets for the chosen dates."
            : "Exports only pending / uncollected PO & GRN bills (with > 1 Month ageing breakdown) within the chosen dates.";
    }

    private async void OnExportClicked(object? sender, EventArgs e)
    {
        var from = FromDatePicker.Date?.Date ?? DateTime.Today;
        var to = ToDatePicker.Date?.Date ?? DateTime.Today;
        if (to < from)
        {
            ErrorLabel.Text = "To Date must be on or after From Date.";
            ErrorBanner.IsVisible = true;
            return;
        }

        _hasCompleted = true;
        _tcs.TrySetResult(new ExportReportOptions(
            from,
            to,
            _fullLedgerData,
            AllSalespeopleSwitch.IsToggled));
        await CloseAsync();
    }

    private async void OnCancelClicked(object? sender, EventArgs e)
    {
        _hasCompleted = true;
        _tcs.TrySetResult(null);
        await CloseAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (!_hasCompleted)
            _tcs.TrySetResult(null);
    }

    private Task CloseAsync()
    {
        var nav = Shell.Current?.Navigation ?? Navigation;
        return nav.ModalStack.Count > 0 ? nav.PopModalAsync() : Task.CompletedTask;
    }
}
