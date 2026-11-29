using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.Views;

public partial class PeriodFilterView : ContentView
{
    private bool? _isWide;

    public PeriodFilterView()
    {
        InitializeComponent();
    }

    private void OnViewSizeChanged(object? sender, EventArgs e)
    {
        if (sender is not VisualElement ve || ve.Width <= 0)
            return;

        bool wide = ve.Width >= 760;
        if (_isWide == wide)
            return;

        _isWide = wide;
        if (wide)
        {
            PeriodLayoutGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto));
            PeriodLayoutGrid.RowDefinitions = new RowDefinitionCollection(new RowDefinition(GridLength.Auto));
            ResponsiveGridHelper.SetCell(PeriodButtonsScroll, 0, 0);
            ResponsiveGridHelper.SetCell(SecondaryControlsHost, 0, 1);
            SecondaryControlsHost.Margin = new Thickness(0);

            CustomDatesGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto));
            CustomDatesGrid.RowDefinitions = new RowDefinitionCollection(new RowDefinition(GridLength.Auto));
            ResponsiveGridHelper.SetCell(CustomApplyButton, 0, 2, columnSpan: 1);
        }
        else
        {
            PeriodLayoutGrid.ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star));
            PeriodLayoutGrid.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto));
            ResponsiveGridHelper.SetCell(PeriodButtonsScroll, 0, 0);
            ResponsiveGridHelper.SetCell(SecondaryControlsHost, 1, 0);
            SecondaryControlsHost.Margin = new Thickness(0, 6, 0, 0);

            CustomDatesGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star));
            CustomDatesGrid.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto));
            ResponsiveGridHelper.SetCell(CustomApplyButton, 1, 0, columnSpan: 2);
        }
    }
}
