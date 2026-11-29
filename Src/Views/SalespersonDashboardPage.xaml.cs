using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class SalespersonDashboardPage : ContentPage
{
    private const string SkeletonPulseKey = "SalespersonSkeletonPulse";
    private bool _hasAnimatedEntrance;
    private int _toolbarLayoutMode = -1;
    private bool? _isSplitPending;
    private bool? _splitOldPending;

    public SalespersonDashboardPage(SalespersonDashboardViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        viewModel.ScrollToDocumentsRequested += OnScrollToDocumentsRequested;
        viewModel.ScrollToOldPendingRequested += OnScrollToOldPendingRequested;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not SalespersonDashboardViewModel vm)
            return;

        if (e.PropertyName == nameof(SalespersonDashboardViewModel.IsInitialLoading))
        {
            Dispatcher.Dispatch(() =>
            {
                if (vm.IsInitialLoading)
                    StartSkeletonPulse();
                else
                    StopSkeletonPulse();
            });
        }
        else if (e.PropertyName == nameof(SalespersonDashboardViewModel.ShowOldPending))
        {
            void UpdatePendingLayout() =>
                ApplyPendingSplitLayout(GetViewportWidth() >= 1060, force: true);

            if (MainThread.IsMainThread)
                UpdatePendingLayout();
            else
                Dispatcher.Dispatch(UpdatePendingLayout);
        }
        else if (e.PropertyName == nameof(SalespersonDashboardViewModel.ShowSummaryContent) && vm.ShowSummaryContent && !_hasAnimatedEntrance)
        {
            _hasAnimatedEntrance = true;
            Dispatcher.Dispatch(async () =>
            {
                SummarySection.Opacity = 0;
                SummarySection.TranslationY = 12;
                await Task.WhenAll(
                    SummarySection.FadeToAsync(1.0, 260, Easing.CubicOut),
                    SummarySection.TranslateToAsync(0, 0, 260, Easing.CubicOut));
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
        ApplyPendingSplitLayout(width >= 1060);
    }

    private void ApplyToolbarLayout(double width)
    {
        int mode = width >= 1140 ? 2 : width >= 740 ? 1 : 0;
        if (_toolbarLayoutMode == mode)
            return;

        _toolbarLayoutMode = mode;
        if (mode == 2)
        {
            HeaderCommandGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto));
            HeaderCommandGrid.RowDefinitions = new RowDefinitionCollection(new RowDefinition(GridLength.Auto));
            ResponsiveGridHelper.SetCell(ActionToolbarGrid, 0, 1);

            ConfigureToolbarStrip(LayoutOptions.End);
        }
        else if (mode == 1)
        {
            HeaderCommandGrid.ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star));
            HeaderCommandGrid.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto));
            ResponsiveGridHelper.SetCell(ActionToolbarGrid, 1, 0);

            ConfigureToolbarStrip(LayoutOptions.Start);
        }
        else
        {
            HeaderCommandGrid.ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star));
            HeaderCommandGrid.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto));
            ResponsiveGridHelper.SetCell(ActionToolbarGrid, 1, 0);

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
            ResponsiveGridHelper.SetCell(RefreshBtn, 0, 0, columnSpan: 2);
            ResponsiveGridHelper.SetCell(EnterPoGrnBtn, 0, 2, columnSpan: 2);
            ResponsiveGridHelper.SetCell(AllEntryBtn, 1, 0, columnSpan: 1);
            ResponsiveGridHelper.SetCell(AnalyticsBtn, 1, 1, columnSpan: 2);
            ResponsiveGridHelper.SetCell(OldPendingToggleBtn, 1, 3, columnSpan: 1);
        }
    }

    private void ConfigureToolbarStrip(LayoutOptions horizontalOptions)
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
        ActionToolbarGrid.HorizontalOptions = horizontalOptions;

        ResponsiveGridHelper.SetCell(RefreshBtn, 0, 0, columnSpan: 1);
        ResponsiveGridHelper.SetCell(EnterPoGrnBtn, 0, 1, columnSpan: 1);
        ResponsiveGridHelper.SetCell(AllEntryBtn, 0, 2, columnSpan: 1);
        ResponsiveGridHelper.SetCell(AnalyticsBtn, 0, 3, columnSpan: 1);
        ResponsiveGridHelper.SetCell(OldPendingToggleBtn, 0, 4, columnSpan: 1);
    }

    private void ApplyPendingSplitLayout(bool wide, bool force = false)
    {
        bool showOld = BindingContext is SalespersonDashboardViewModel vm && vm.ShowOldPending;
        if (!force && _isSplitPending == wide && _splitOldPending == showOld)
            return;

        _isSplitPending = wide;
        _splitOldPending = showOld;
        PendingSplitGrid.RowSpacing = showOld ? 14 : 0;
        ResponsiveGridHelper.ConfigureSplitPanels(
            PendingSplitGrid,
            DocumentsSection,
            OldPendingSection,
            isWide: wide && showOld,
            showSecond: showOld);
        (PendingSplitGrid as IView)?.InvalidateMeasure();
    }

    private async void OnScrollToDocumentsRequested()
    {
        await Dispatcher.DispatchAsync(async () =>
        {
            await PageScrollView.ScrollToAsync(DocumentsSection, ScrollToPosition.Start, true);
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
            repeat: () => BindingContext is SalespersonDashboardViewModel vm && vm.IsInitialLoading);
    }

    private void StopSkeletonPulse()
    {
        SkeletonSection.AbortAnimation(SkeletonPulseKey);
        SkeletonSection.Opacity = 1.0;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is SalespersonDashboardViewModel vm)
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
