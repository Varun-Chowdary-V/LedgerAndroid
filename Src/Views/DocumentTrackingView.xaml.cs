using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.Views;

public partial class DocumentTrackingView : ContentView
{
    private bool? _isWideDesktop;

    public DocumentTrackingView()
    {
        InitializeComponent();
    }

    private void OnViewSizeChanged(object? sender, EventArgs e)
    {
        if (sender is not VisualElement ve || ve.Width <= 0)
            return;

        bool wide = ve.Width >= 720;
        if (_isWideDesktop == wide)
            return;

        _isWideDesktop = wide;
        if (wide)
        {
            StatusPillsGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto));
            StatusPillsGrid.RowDefinitions = new RowDefinitionCollection(new RowDefinition(GridLength.Auto));
            ResponsiveGridHelper.SetCell(PendingFilterBtn, 0, 0);
            ResponsiveGridHelper.SetCell(AwaitingFilterBtn, 0, 1);
            ResponsiveGridHelper.SetCell(ReceivedFilterBtn, 0, 2);
            ResponsiveGridHelper.SetCell(AllReqFilterBtn, 0, 3);
        }
        else
        {
            StatusPillsGrid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star));
            StatusPillsGrid.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto));
            ResponsiveGridHelper.SetCell(PendingFilterBtn, 0, 0);
            ResponsiveGridHelper.SetCell(AwaitingFilterBtn, 0, 1);
            ResponsiveGridHelper.SetCell(ReceivedFilterBtn, 1, 0);
            ResponsiveGridHelper.SetCell(AllReqFilterBtn, 1, 1);
        }
    }
}
