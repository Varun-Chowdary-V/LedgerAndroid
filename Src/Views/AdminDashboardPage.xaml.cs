using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class AdminDashboardPage : ContentPage
{
    private const string SkeletonPulseKey = "AdminSkeletonPulse";
    private bool _hasAnimatedEntrance;
    private bool _isWideToolbar;
    private bool _isWideSummary;
    private bool _isSplitPending;

    public AdminDashboardPage(AdminDashboardViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        viewModel.ScrollToPendingRequested += OnScrollToPendingRequested;
        viewModel.ScrollToOldPendingRequested += OnScrollToOldPendingRequested;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not AdminDashboardViewModel vm)
            return;

        if (e.PropertyName == nameof(AdminDashboardViewModel.IsInitialLoading))
        {
            Dispatcher.Dispatch(() =>
            {
                if (vm.IsInitialLoading)
                    StartSkeletonPulse();
                else
                    StopSkeletonPulse();
            });
        }
        else if (e.PropertyName == nameof(AdminDashboardViewModel.ShowSummaryContent) && vm.ShowSummaryContent && !_hasAnimatedEntrance)
        {
            _hasAnimatedEntrance = true;
            Dispatcher.Dispatch(async () =>
            {
                DashboardContentSection.Opacity = 0;
                DashboardContentSection.TranslationY = 12;
                await Task.WhenAll(
                    DashboardContentSection.FadeToAsync(1.0, 260, Easing.CubicOut),
                    DashboardContentSection.TranslateToAsync(0, 0, 260, Easing.CubicOut));
            });
        }
    }

    private void OnPageSizeChanged(object? sender, EventArgs e)
    {
        var width = PageScrollView.Width;
        if (width <= 0)
            return;

        ApplyToolbarLayout(width >= 860);
        ApplySummaryLayout(width >= 960);
        ApplyPendingSplitLayout(width >= 1060);
    }

    private void ApplyToolbarLayout(bool wide)
    {
        if (_isWideToolbar == wide)
            return;

        _isWideToolbar = wide;
        if (wide)
        {
            ActionToolbarGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star));
            ActionToolbarGrid.RowDefinitions = new RowDefinitionCollection(new RowDefinition(GridLength.Auto));

            ResponsiveGridHelper.SetCell(NavAnalyticsButton, 0, 0);
            ResponsiveGridHelper.SetCell(NavPartyRulesButton, 0, 1);
            ResponsiveGridHelper.SetCell(NavUploadExcelButton, 0, 2);
            ResponsiveGridHelper.SetCell(NavExportPendingButton, 0, 3);
        }
        else
        {
            ActionToolbarGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star));
            ActionToolbarGrid.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto));

            ResponsiveGridHelper.SetCell(NavAnalyticsButton, 0, 0);
            ResponsiveGridHelper.SetCell(NavPartyRulesButton, 0, 1);
            ResponsiveGridHelper.SetCell(NavUploadExcelButton, 1, 0);
            ResponsiveGridHelper.SetCell(NavExportPendingButton, 1, 1);
        }
    }

    private void ApplySummaryLayout(bool wide)
    {
        if (_isWideSummary == wide)
            return;

        _isWideSummary = wide;
        if (wide)
        {
            SummaryCardsGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star));
            SummaryCardsGrid.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto));

            ResponsiveGridHelper.SetCell(HeroOverallCard, 0, 0, columnSpan: 2);
            ResponsiveGridHelper.SetCell(OldPendingAlertCard, 0, 2, columnSpan: 2);
            ResponsiveGridHelper.SetCell(GrnReceivedCard, 1, 0, columnSpan: 1);
            ResponsiveGridHelper.SetCell(PoReceivedCard, 1, 1, columnSpan: 1);
            ResponsiveGridHelper.SetCell(PendingAwaitingCard, 1, 2, columnSpan: 2);
        }
        else
        {
            SummaryCardsGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star));
            SummaryCardsGrid.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto));

            ResponsiveGridHelper.SetCell(HeroOverallCard, 0, 0, columnSpan: 2);
            ResponsiveGridHelper.SetCell(GrnReceivedCard, 1, 0, columnSpan: 1);
            ResponsiveGridHelper.SetCell(PoReceivedCard, 1, 1, columnSpan: 1);
            ResponsiveGridHelper.SetCell(PendingAwaitingCard, 2, 0, columnSpan: 2);
            ResponsiveGridHelper.SetCell(OldPendingAlertCard, 3, 0, columnSpan: 2);
        }
    }

    private void ApplyPendingSplitLayout(bool wide)
    {
        if (_isSplitPending == wide)
            return;

        _isSplitPending = wide;
        ResponsiveGridHelper.ConfigureSplitPanels(PendingSplitGrid, PendingSection, OldPendingSection, wide);
    }

    private async void OnScrollToPendingRequested()
    {
        await Dispatcher.DispatchAsync(async () =>
        {
            await PageScrollView.ScrollToAsync(PendingSection, ScrollToPosition.Start, true);
        });
    }

    private async void OnScrollToOldPendingRequested()
    {
        await Dispatcher.DispatchAsync(async () =>
        {
            await PageScrollView.ScrollToAsync(OldPendingSection, ScrollToPosition.Start, true);
        });
    }

    private void StartSkeletonPulse()
    {
        if (!SkeletonSection.IsVisible)
            return;

        SkeletonSection.AbortAnimation(SkeletonPulseKey);
        var pulse = new Animation
        {
            { 0.0, 0.5, new Animation(v => SkeletonSection.Opacity = v, 0.45, 0.95, Easing.SinInOut) },
            { 0.5, 1.0, new Animation(v => SkeletonSection.Opacity = v, 0.95, 0.45, Easing.SinInOut) }
        };
        pulse.Commit(
            SkeletonSection,
            SkeletonPulseKey,
            length: 1100,
            repeat: () => BindingContext is AdminDashboardViewModel vm && vm.IsInitialLoading);
    }

    private void StopSkeletonPulse()
    {
        SkeletonSection.AbortAnimation(SkeletonPulseKey);
        SkeletonSection.Opacity = 1.0;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is AdminDashboardViewModel vm)
        {
            if (vm.IsInitialLoading)
                StartSkeletonPulse();

            await vm.LoadDataAsync();
        }
    }

    protected override void OnDisappearing()
    {
        StopSkeletonPulse();
        base.OnDisappearing();
    }
}
