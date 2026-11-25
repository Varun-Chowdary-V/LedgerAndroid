using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class SalespersonDashboardPage : ContentPage
{
    private const string SkeletonPulseKey = "SalespersonSkeletonPulse";
    private bool _hasAnimatedEntrance;

    public SalespersonDashboardPage(SalespersonDashboardViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        viewModel.ScrollToTransactionsRequested += OnScrollToTransactionsRequested;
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
        else if (e.PropertyName == nameof(SalespersonDashboardViewModel.ShowSummaryContent) && vm.ShowSummaryContent && !_hasAnimatedEntrance)
        {
            _hasAnimatedEntrance = true;
            Dispatcher.Dispatch(async () =>
            {
                SummaryCardsGrid.Opacity = 0;
                SummaryCardsGrid.TranslationY = 12;
                await Task.WhenAll(
                    SummaryCardsGrid.FadeToAsync(1.0, 260, Easing.CubicOut),
                    SummaryCardsGrid.TranslateToAsync(0, 0, 260, Easing.CubicOut));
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