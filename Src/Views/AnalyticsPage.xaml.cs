using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;
using Microsoft.Maui.Controls.Shapes;

namespace LedgerAndroid.Src.Views;

public partial class AnalyticsPage : ContentPage
{
    private const string SkeletonPulseKey = "AnalyticsSkeletonPulse";
    private const int MaxVisibleIndicators = 8;

#if WINDOWS
    private static readonly TimeSpan AutoSwipeInterval = TimeSpan.FromSeconds(5.5);
    private static readonly TimeSpan UserScrollCooldown = TimeSpan.FromSeconds(7);
    private static readonly TimeSpan AnimationLockDuration = TimeSpan.FromMilliseconds(950);
    private const uint CarouselWrapFadeOutMs = 260;
    private const uint CarouselWrapFadeInMs = 340;
    private const uint CounterPulseDurationMs = 520;
#else
    private static readonly TimeSpan AutoSwipeInterval = TimeSpan.FromSeconds(4.0);
    private static readonly TimeSpan UserScrollCooldown = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan AnimationLockDuration = TimeSpan.FromMilliseconds(750);
    private const uint CarouselWrapFadeOutMs = 160;
    private const uint CarouselWrapFadeInMs = 220;
    private const uint CounterPulseDurationMs = 420;
#endif

    private IDispatcherTimer? _carouselTimer;
    private int _carouselIndex;
    private int _lastRenderedIndicatorIndex = -1;
    private int _lastIndicatorCount = -1;
    private DateTime _lastUserInteractionUtc = DateTime.MinValue;
    private bool _isProgrammaticScroll;
    private bool _hasAnimatedEntrance;
    private bool _isWideSummary;

    public AnalyticsPage(AnalyticsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        viewModel.ScrollToTransactionsRequested += OnScrollToTransactionsRequested;
        viewModel.SalespersonCardsReloaded += OnSalespersonCardsReloaded;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not AnalyticsViewModel vm)
            return;

        if (e.PropertyName == nameof(AnalyticsViewModel.IsInitialLoading))
        {
            Dispatcher.Dispatch(() =>
            {
                if (vm.IsInitialLoading)
                    StartSkeletonPulse();
                else
                    StopSkeletonPulse();
            });
        }
        else if (e.PropertyName == nameof(AnalyticsViewModel.ShowSummaryContent) && vm.ShowSummaryContent && !_hasAnimatedEntrance)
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

    private async void OnScrollToTransactionsRequested()
    {
        await Dispatcher.DispatchAsync(async () =>
        {
            await PageScrollView.ScrollToAsync(TransactionsSection, ScrollToPosition.Start, true);
        });
    }

    private void OnSalespersonCardsReloaded()
    {
        Dispatcher.Dispatch(() =>
        {
            _carouselIndex = 0;
            _lastRenderedIndicatorIndex = -1;
            _lastIndicatorCount = -1;
            UpdateCounterAndIndicators(forceRebuild: true);

            if (BindingContext is AnalyticsViewModel vm && vm.SalespersonCards.Count > 0)
            {
                _isProgrammaticScroll = true;
                SmoothScrollHelper.ResetCarouselToStart(SalespersonCarousel);
                Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(200), () => _isProgrammaticScroll = false);
            }
        });
    }

    private void OnPageSizeChanged(object? sender, EventArgs e)
    {
        var width = RootGrid.Width > 0 ? RootGrid.Width : PageScrollView.Width;
        if (width <= 0)
            return;

        bool wide = width >= 960;
        if (_isWideSummary == wide)
            return;

        _isWideSummary = wide;
        if (wide)
        {
            AnalyticsSummaryGrid.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto));

            ResponsiveGridHelper.SetCell(NetSalesCard, 0, 0, columnSpan: 1);
            ResponsiveGridHelper.SetCell(PaymentStatusCard, 0, 1, columnSpan: 1);
            ResponsiveGridHelper.SetCell(ReturnsCard, 1, 0, columnSpan: 1);
            ResponsiveGridHelper.SetCell(AmendmentsCard, 1, 1, columnSpan: 1);
        }
        else
        {
            AnalyticsSummaryGrid.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto));

            ResponsiveGridHelper.SetCell(NetSalesCard, 0, 0, columnSpan: 2);
            ResponsiveGridHelper.SetCell(ReturnsCard, 1, 0, columnSpan: 1);
            ResponsiveGridHelper.SetCell(AmendmentsCard, 1, 1, columnSpan: 1);
            ResponsiveGridHelper.SetCell(PaymentStatusCard, 2, 0, columnSpan: 2);
        }
    }

    private void SalespersonCarousel_SizeChanged(object? sender, EventArgs e)
    {
        if (SalespersonCarousel.Width <= 0 || BindingContext is not AnalyticsViewModel vm)
            return;

        var width = SalespersonCarousel.Width;
        var computedWidth = width >= 960
            ? Math.Max(260, Math.Round((width - 36) / 3.0))
            : width >= 560
                ? Math.Max(240, Math.Round((width - 28) / 2.0))
                : Math.Max(220, Math.Round(width - 28));

        if (Math.Abs(vm.SalespersonCardWidth - computedWidth) >= 1)
            vm.SalespersonCardWidth = computedWidth;

        var fontScale = GetPlatformFontScale();
        var computedHeight = Math.Ceiling(194 * Math.Clamp(fontScale, 1.0, 1.45));
        if (Math.Abs(vm.SalespersonCarouselHeight - computedHeight) >= 1)
            vm.SalespersonCarouselHeight = computedHeight;
    }

    private void OnPrevCarouselClicked(object? sender, EventArgs e) => StepCarousel(-1);
    private void OnNextCarouselClicked(object? sender, EventArgs e) => StepCarousel(1);

    private void StepCarousel(int delta)
    {
        if (BindingContext is not AnalyticsViewModel vm || vm.SalespersonCards.Count <= 1)
            return;

        _lastUserInteractionUtc = DateTime.UtcNow;
        var count = vm.SalespersonCards.Count;
        var nextIndex = ((_carouselIndex + delta) % count + count) % count;
        _carouselIndex = nextIndex;
        _isProgrammaticScroll = true;

        SmoothScrollHelper.SmoothScrollCarouselTo(SalespersonCarousel, nextIndex);
        UpdateCounterAndIndicators();
        Dispatcher.DispatchDelayed(AnimationLockDuration, () => _isProgrammaticScroll = false);
    }

    private static double GetPlatformFontScale()
    {
#if ANDROID
        var scale = Android.App.Application.Context?.Resources?.Configuration?.FontScale ?? 1.0f;
        return scale > 0 ? scale : 1.0;
#else
        return 1.0;
#endif
    }

    private void SalespersonCarousel_Scrolled(object? sender, ItemsViewScrolledEventArgs e)
    {
        if (_isProgrammaticScroll || BindingContext is not AnalyticsViewModel vm || vm.SalespersonCards.Count == 0)
            return;

        _lastUserInteractionUtc = DateTime.UtcNow;

        var visibleIndex = Math.Clamp(e.FirstVisibleItemIndex, 0, vm.SalespersonCards.Count - 1);
        if (e.LastVisibleItemIndex == vm.SalespersonCards.Count - 1 && e.FirstVisibleItemIndex > 0)
        {
            visibleIndex = e.CenterItemIndex >= 0
                ? Math.Clamp(e.CenterItemIndex, 0, vm.SalespersonCards.Count - 1)
                : visibleIndex;
        }

        if (visibleIndex != _carouselIndex)
        {
            _carouselIndex = visibleIndex;
            UpdateCounterAndIndicators();
        }
    }

    private void StartCarouselTimer()
    {
        if (_carouselTimer is not null)
        {
            if (!_carouselTimer.IsRunning)
                _carouselTimer.Start();
            return;
        }

        _carouselTimer = Dispatcher.CreateTimer();
        _carouselTimer.Interval = AutoSwipeInterval;
        _carouselTimer.Tick += OnCarouselTimerTick;
        _carouselTimer.Start();
    }

    private void StopCarouselTimer() => _carouselTimer?.Stop();

    private async void OnCarouselTimerTick(object? sender, EventArgs e)
    {
        if (BindingContext is not AnalyticsViewModel vm ||
            vm.IsBusy ||
            !vm.ShowSummaryContent ||
            !vm.IsAdminCompanyView ||
            vm.SalespersonCards.Count <= 1)
        {
            return;
        }

        if (DateTime.UtcNow - _lastUserInteractionUtc < UserScrollCooldown)
            return;

        var nextIndex = (_carouselIndex + 1) % vm.SalespersonCards.Count;
        _carouselIndex = nextIndex;
        _isProgrammaticScroll = true;

        if (nextIndex == 0 && vm.SalespersonCards.Count > 2)
        {
            await SalespersonCarousel.FadeToAsync(0.35, CarouselWrapFadeOutMs, Easing.CubicInOut);
            SmoothScrollHelper.ResetCarouselToStart(SalespersonCarousel);
            UpdateCounterAndIndicators();
            await SalespersonCarousel.FadeToAsync(1.0, CarouselWrapFadeInMs, Easing.CubicInOut);
        }
        else
        {
            SmoothScrollHelper.SmoothScrollCarouselTo(SalespersonCarousel, nextIndex);
            UpdateCounterAndIndicators();
        }

        new Animation(v => CarouselCounterLabel.Opacity = v, 0.45, 1.0)
            .Commit(CarouselCounterLabel, "CounterPulse", length: CounterPulseDurationMs, easing: Easing.CubicOut);

        Dispatcher.DispatchDelayed(AnimationLockDuration, () => _isProgrammaticScroll = false);
    }

    private void UpdateCounterAndIndicators(bool forceRebuild = false)
    {
        if (BindingContext is not AnalyticsViewModel vm || vm.SalespersonCards.Count == 0)
        {
            CarouselCounterLabel.Text = string.Empty;
            PrevCarouselButton.IsVisible = false;
            NextCarouselButton.IsVisible = false;
            CarouselIndicatorStrip.Children.Clear();
            _lastIndicatorCount = 0;
            _lastRenderedIndicatorIndex = -1;
            return;
        }

        var count = vm.SalespersonCards.Count;
        bool showArrows = count > 1;
        PrevCarouselButton.IsVisible = showArrows;
        NextCarouselButton.IsVisible = showArrows;
        var activeIdx = Math.Clamp(_carouselIndex, 0, count - 1);
        CarouselCounterLabel.Text = $"{activeIdx + 1} / {count}";

        var dotCount = Math.Min(count, MaxVisibleIndicators);
        var activeDot = dotCount == count
            ? activeIdx
            : (int)Math.Round(activeIdx * (dotCount - 1) / (double)Math.Max(1, count - 1));

        if (!forceRebuild && _lastIndicatorCount == dotCount && _lastRenderedIndicatorIndex == activeDot)
            return;

        var lightActive = ResolveResourceColor("Primary");
        var darkActive = ResolveResourceColor("PrimaryDark");
        var lightInactive = ResolveResourceColor("Gray300");
        var darkInactive = ResolveResourceColor("Gray600");

        if (forceRebuild || _lastIndicatorCount != dotCount || CarouselIndicatorStrip.Children.Count != dotCount)
        {
            CarouselIndicatorStrip.Children.Clear();
            for (int i = 0; i < dotCount; i++)
            {
                var dot = new Border
                {
                    HeightRequest = 6,
                    StrokeThickness = 0,
                    StrokeShape = new RoundRectangle { CornerRadius = 3 },
                    VerticalOptions = LayoutOptions.Center
                };
                CarouselIndicatorStrip.Children.Add(dot);
            }
            _lastIndicatorCount = dotCount;
        }

        for (int i = 0; i < dotCount; i++)
        {
            if (CarouselIndicatorStrip.Children[i] is not Border dot)
                continue;

            bool isActive = i == activeDot;
            dot.WidthRequest = isActive ? 20 : 6;
            dot.Opacity = isActive ? 1.0 : 0.65;
            dot.SetAppThemeColor(
                VisualElement.BackgroundColorProperty,
                isActive ? lightActive : lightInactive,
                isActive ? darkActive : darkInactive);
        }

        _lastRenderedIndicatorIndex = activeDot;
    }

    private static Color ResolveResourceColor(string key)
    {
        if (Application.Current?.Resources.TryGetValue(key, out var val) == true && val is Color color)
            return color;
        return new Color();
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
            repeat: () => BindingContext is AnalyticsViewModel vm && vm.IsInitialLoading);
    }

    private void StopSkeletonPulse()
    {
        SkeletonSection.AbortAnimation(SkeletonPulseKey);
        SkeletonSection.Opacity = 1.0;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is AnalyticsViewModel vm)
        {
            if (vm.IsInitialLoading)
                StartSkeletonPulse();

            await vm.LoadDataAsync();
        }
        StartCarouselTimer();
    }

    protected override void OnDisappearing()
    {
        StopCarouselTimer();
        StopSkeletonPulse();
        base.OnDisappearing();
    }
}
