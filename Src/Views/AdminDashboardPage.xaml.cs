using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class AdminDashboardPage : ContentPage
{
    private const string SkeletonPulseKey = "AdminSkeletonPulse";
    private bool _hasAnimatedEntrance;
    private int _toolbarLayoutMode = -1;
    private bool? _isWideSummary;
    private bool? _summaryOldPending;
    private bool? _isSplitPending;
    private bool? _splitOldPending;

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
        else if (e.PropertyName == nameof(AdminDashboardViewModel.ShowOldPending))
        {
            void UpdateOldLayout()
            {
                var width = GetViewportWidth();
                if (width > 0)
                {
                    ApplySummaryLayout(width >= 960, force: true);
                    ApplyPendingSplitLayout(width >= 1060, force: true);
                }
            }

            if (MainThread.IsMainThread)
                UpdateOldLayout();
            else
                Dispatcher.Dispatch(UpdateOldLayout);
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

    private double GetViewportWidth() => RootGrid.Width > 0 ? RootGrid.Width : PageScrollView.Width;

    private void OnPageSizeChanged(object? sender, EventArgs e)
    {
        var width = GetViewportWidth();
        if (width <= 0)
            return;

        ApplyToolbarLayout(width);
        ApplySummaryLayout(width >= 960);
        ApplyPendingSplitLayout(width >= 1060);
    }

    private void ApplyToolbarLayout(double width)
    {
        int mode = width >= 1200 ? 2 : width >= 760 ? 1 : 0;
        if (_toolbarLayoutMode == mode)
            return;

        _toolbarLayoutMode = mode;
        if (mode == 2)
        {
            HeaderCommandGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto));
            HeaderCommandGrid.RowDefinitions = new RowDefinitionCollection(new RowDefinition(GridLength.Auto));
            ResponsiveGridHelper.SetCell(ActionToolbarGrid, 0, 1, columnSpan: 1);
            ResponsiveGridHelper.SetCell(RefreshBtn, 0, 2);

            ConfigureToolbarStrip(HorizontalOptionsEnd: true);
        }
        else if (mode == 1)
        {
            HeaderCommandGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto));
            HeaderCommandGrid.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto));
            ResponsiveGridHelper.SetCell(RefreshBtn, 0, 1);
            ResponsiveGridHelper.SetCell(ActionToolbarGrid, 1, 0, columnSpan: 2);

            ConfigureToolbarStrip(HorizontalOptionsEnd: false);
        }
        else
        {
            HeaderCommandGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto));
            HeaderCommandGrid.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto));
            ResponsiveGridHelper.SetCell(RefreshBtn, 0, 1);
            ResponsiveGridHelper.SetCell(ActionToolbarGrid, 1, 0, columnSpan: 2);

            ActionToolbarGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(new GridLength(1.15, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(0.65, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(0.50, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1.40, GridUnitType.Star)));
            ActionToolbarGrid.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto));
            ActionToolbarGrid.ColumnSpacing = 6;
            ActionToolbarGrid.RowSpacing = 6;
            ActionToolbarGrid.HorizontalOptions = LayoutOptions.Fill;

            ResponsiveGridHelper.SetCell(NavAnalyticsButton, 0, 0, columnSpan: 2);
            ResponsiveGridHelper.SetCell(NavPartyRulesButton, 0, 2, columnSpan: 2);
            ResponsiveGridHelper.SetCell(NavUploadExcelButton, 1, 0, columnSpan: 1);
            ResponsiveGridHelper.SetCell(NavExportExcelButton, 1, 1, columnSpan: 2);
            ResponsiveGridHelper.SetCell(NavOldPendingToggleButton, 1, 3, columnSpan: 1);
        }
    }

    private void ConfigureToolbarStrip(bool HorizontalOptionsEnd)
    {
        ActionToolbarGrid.ColumnDefinitions = new ColumnDefinitionCollection(
            new ColumnDefinition(GridLength.Auto),
            new ColumnDefinition(GridLength.Auto),
            new ColumnDefinition(GridLength.Auto),
            new ColumnDefinition(GridLength.Auto),
            new ColumnDefinition(GridLength.Auto));
        ActionToolbarGrid.RowDefinitions = new RowDefinitionCollection(new RowDefinition(GridLength.Auto));
        ActionToolbarGrid.ColumnSpacing = 8;
        ActionToolbarGrid.RowSpacing = 8;
        ActionToolbarGrid.HorizontalOptions = HorizontalOptionsEnd ? LayoutOptions.End : LayoutOptions.Start;

        ResponsiveGridHelper.SetCell(NavAnalyticsButton, 0, 0, columnSpan: 1);
        ResponsiveGridHelper.SetCell(NavPartyRulesButton, 0, 1, columnSpan: 1);
        ResponsiveGridHelper.SetCell(NavUploadExcelButton, 0, 2, columnSpan: 1);
        ResponsiveGridHelper.SetCell(NavExportExcelButton, 0, 3, columnSpan: 1);
        ResponsiveGridHelper.SetCell(NavOldPendingToggleButton, 0, 4, columnSpan: 1);
    }

    private void ApplySummaryLayout(bool wide, bool force = false)
    {
        bool showOld = BindingContext is AdminDashboardViewModel vm && vm.ShowOldPending;
        if (!force && _isWideSummary == wide && _summaryOldPending == showOld)
            return;

        _isWideSummary = wide;
        _summaryOldPending = showOld;
        if (wide && showOld)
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
        else if (wide)
        {
            SummaryCardsGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star));
            SummaryCardsGrid.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto));

            ResponsiveGridHelper.SetCell(OldPendingAlertCard, 0, 0, columnSpan: 1);
            ResponsiveGridHelper.SetCell(HeroOverallCard, 0, 0, columnSpan: 2);
            ResponsiveGridHelper.SetCell(PendingAwaitingCard, 0, 2, columnSpan: 2);
            ResponsiveGridHelper.SetCell(GrnReceivedCard, 1, 0, columnSpan: 2);
            ResponsiveGridHelper.SetCell(PoReceivedCard, 1, 2, columnSpan: 2);
        }
        else if (showOld)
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
        else
        {
            SummaryCardsGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star));
            SummaryCardsGrid.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto));

            ResponsiveGridHelper.SetCell(OldPendingAlertCard, 0, 0, columnSpan: 1);
            ResponsiveGridHelper.SetCell(HeroOverallCard, 0, 0, columnSpan: 2);
            ResponsiveGridHelper.SetCell(GrnReceivedCard, 1, 0, columnSpan: 1);
            ResponsiveGridHelper.SetCell(PoReceivedCard, 1, 1, columnSpan: 1);
            ResponsiveGridHelper.SetCell(PendingAwaitingCard, 2, 0, columnSpan: 2);
        }
        (SummaryCardsGrid as IView)?.InvalidateMeasure();
    }

    private void ApplyPendingSplitLayout(bool wide, bool force = false)
    {
        bool showOld = BindingContext is AdminDashboardViewModel vm && vm.ShowOldPending;
        if (!force && _isSplitPending == wide && _splitOldPending == showOld)
            return;

        _isSplitPending = wide;
        _splitOldPending = showOld;
        PendingSplitGrid.RowSpacing = showOld ? 14 : 0;
        ResponsiveGridHelper.ConfigureSplitPanels(
            PendingSplitGrid,
            PendingSection,
            OldPendingSection,
            isWide: wide && showOld,
            showSecond: showOld);
        (PendingSplitGrid as IView)?.InvalidateMeasure();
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
