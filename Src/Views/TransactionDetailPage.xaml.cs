using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class TransactionDetailPage : ContentPage
{
    public TransactionDetailPage(TransactionDetailViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (Content is { } root)
        {
            root.Opacity = 1.0;
            root.TranslationY = 0;
        }
    }
}