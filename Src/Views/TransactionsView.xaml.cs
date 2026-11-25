using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class TransactionsView : ContentView
{
    private TransactionsList? _subscribedVm;

    public TransactionsView()
    {
        InitializeComponent();
        BindingContextChanged += OnBindingContextChanged;
    }

    private void OnBindingContextChanged(object? sender, EventArgs e)
    {
        if (_subscribedVm is not null)
            _subscribedVm.PropertyChanged -= OnVmPropertyChanged;

        _subscribedVm = BindingContext as TransactionsList;
        if (_subscribedVm is not null)
            _subscribedVm.PropertyChanged += OnVmPropertyChanged;
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not TransactionsList vm)
            return;

        if (e.PropertyName == nameof(TransactionsList.IsLoading))
        {
            Dispatcher.Dispatch(async () =>
            {
                if (vm.IsLoading)
                {
                    await RowsStack.FadeToAsync(0.45, 120, Easing.CubicOut);
                }
                else
                {
                    RowsStack.TranslationY = 6;
                    await Task.WhenAll(
                        RowsStack.FadeToAsync(1.0, 220, Easing.CubicOut),
                        RowsStack.TranslateToAsync(0, 0, 220, Easing.CubicOut));
                }
            });
        }
    }
}