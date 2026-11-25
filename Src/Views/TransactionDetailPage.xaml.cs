using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class TransactionDetailPage : ContentPage
{
    public TransactionDetailPage(TransactionDetailViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (Content is { } root)
        {
            root.Opacity = 0;
            root.TranslationY = 12;
            await Task.WhenAll(
                root.FadeToAsync(1.0, 220, Easing.CubicOut),
                root.TranslateToAsync(0, 0, 220, Easing.CubicOut));
        }
    }
}