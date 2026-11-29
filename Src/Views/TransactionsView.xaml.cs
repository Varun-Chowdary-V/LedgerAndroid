using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;

namespace LedgerAndroid.Src.Views;

public partial class TransactionsView : ContentView
{
    private TransactionsList? _subscribedVm;
    private bool? _isWideDesktop;

    public TransactionsView()
    {
        InitializeComponent();
        BindingContextChanged += OnBindingContextChanged;
    }

    private void OnViewSizeChanged(object? sender, EventArgs e)
    {
        if (sender is not VisualElement ve || ve.Width <= 0)
            return;

        bool wide = ve.Width >= 960;
        if (_isWideDesktop == wide)
            return;

        _isWideDesktop = wide;
        DesktopTableHeader.IsVisible = wide;

        if (wide)
        {
            FilterTabsHost.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto));
            FilterTabsHost.RowDefinitions = new RowDefinitionCollection(new RowDefinition(GridLength.Auto));
            ResponsiveGridHelper.SetCell(SalesStatusGroupGrid, 0, 0);
            ResponsiveGridHelper.SetCell(ReturnAmendGroupGrid, 0, 1);

            SalesStatusGroupGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto));
            ReturnAmendGroupGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto));

            FiltersAndSearchGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star));
            FiltersAndSearchGrid.RowDefinitions = new RowDefinitionCollection(new RowDefinition(GridLength.Auto));
            ResponsiveGridHelper.SetCell(FilterTabsHost, 0, 0);
            ResponsiveGridHelper.SetCell(SearchHostGrid, 0, 1);
        }
        else
        {
            FilterTabsHost.ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star));
            FilterTabsHost.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto));
            ResponsiveGridHelper.SetCell(SalesStatusGroupGrid, 0, 0);
            ResponsiveGridHelper.SetCell(ReturnAmendGroupGrid, 1, 0);

            SalesStatusGroupGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star));
            ReturnAmendGroupGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star));

            FiltersAndSearchGrid.ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star));
            FiltersAndSearchGrid.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto));
            ResponsiveGridHelper.SetCell(FilterTabsHost, 0, 0);
            ResponsiveGridHelper.SetCell(SearchHostGrid, 1, 0);
        }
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

        if (e.PropertyName == nameof(TransactionsList.IsLoadingInitialPage) || e.PropertyName == nameof(TransactionsList.IsLoading))
        {
            Dispatcher.Dispatch(async () =>
            {
                if (vm.IsLoadingInitialPage)
                {
                    await RowsStack.FadeToAsync(0.45, 120, Easing.CubicOut);
                }
                else if (!vm.IsLoading)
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