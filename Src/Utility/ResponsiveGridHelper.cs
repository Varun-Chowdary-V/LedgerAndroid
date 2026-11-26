namespace LedgerAndroid.Src.Utility;

public static class ResponsiveGridHelper
{
    public static void SetCell(BindableObject view, int row, int column, int columnSpan = 1, int rowSpan = 1)
    {
        Grid.SetRow(view, row);
        Grid.SetColumn(view, column);
        Grid.SetColumnSpan(view, columnSpan);
        Grid.SetRowSpan(view, rowSpan);
    }

    /// <summary>
    /// Configures a two-panel Grid side-by-side on wide windows or stacked vertically on narrow screens.
    /// </summary>
    public static void ConfigureSplitPanels(
        Grid grid,
        BindableObject first,
        BindableObject second,
        bool isWide,
        GridLength? wideFirstWidth = null,
        GridLength? wideSecondWidth = null)
    {
        if (isWide)
        {
            grid.ColumnDefinitions = new ColumnDefinitionCollection(
                new ColumnDefinition(wideFirstWidth ?? GridLength.Star),
                new ColumnDefinition(wideSecondWidth ?? GridLength.Star));
            grid.RowDefinitions = new RowDefinitionCollection(new RowDefinition(GridLength.Auto));
            SetCell(first, 0, 0);
            SetCell(second, 0, 1);
        }
        else
        {
            grid.ColumnDefinitions = new ColumnDefinitionCollection(new ColumnDefinition(GridLength.Star));
            grid.RowDefinitions = new RowDefinitionCollection(
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto));
            SetCell(first, 0, 0);
            SetCell(second, 1, 0);
        }
    }
}
