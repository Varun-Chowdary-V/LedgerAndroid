using System.Collections.ObjectModel;
using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.Views;

public sealed record PickerOptionRow(object Value, string DisplayText, string SearchText, bool IsSelected);

public partial class SearchablePickerModalPage : ContentPage, ISystemBackHandler
{
    private readonly List<PickerOptionRow> _allOptions;
    private readonly Action<object> _onSelected;
    private bool _isClosing;

    public ObservableCollection<PickerOptionRow> FilteredOptions { get; } = new();

    public SearchablePickerModalPage(
        string title,
        string searchPlaceholder,
        IEnumerable<PickerOptionRow> options,
        Action<object> onSelected)
    {
        InitializeComponent();
        _allOptions = options.ToList();
        _onSelected = onSelected;

        Title = title;
        TitleLabel.Text = title;
        SearchEntry.Placeholder = string.IsNullOrWhiteSpace(searchPlaceholder)
            ? "Type to search..."
            : searchPlaceholder;

        BindingContext = this;
        ApplyFilter(string.Empty);
    }

    public bool TryHandleSystemBack()
    {
        _ = CloseModalAsync();
        return true;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(120), () => SearchEntry.Focus());
    }

    private void OnSearchTextChanged(object? sender, TextChangedEventArgs e)
    {
        var query = e.NewTextValue ?? string.Empty;
        ClearButton.IsVisible = !string.IsNullOrWhiteSpace(query);
        ApplyFilter(query);
    }

    private void OnClearClicked(object? sender, EventArgs e)
    {
        SearchEntry.Text = string.Empty;
    }

    private void ApplyFilter(string rawQuery)
    {
        var terms = rawQuery
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var matches = terms.Length == 0
            ? _allOptions
            : _allOptions.Where(opt =>
                terms.All(term => opt.SearchText.Contains(term, StringComparison.OrdinalIgnoreCase))).ToList();

        FilteredOptions.Clear();
        foreach (var item in matches)
            FilteredOptions.Add(item);

        EmptyLabel.IsVisible = FilteredOptions.Count == 0;
        CountLabel.Text = terms.Length == 0
            ? $"{_allOptions.Count} option{(_allOptions.Count == 1 ? "" : "s")}"
            : $"{FilteredOptions.Count} of {_allOptions.Count} matching";
    }

    private async void OnOptionTapped(object? sender, TappedEventArgs e)
    {
        if (_isClosing)
            return;

        if (e.Parameter is PickerOptionRow row)
        {
            _isClosing = true;
            _onSelected(row.Value);
            await CloseModalInternalAsync();
        }
    }

    private async void OnCloseClicked(object? sender, EventArgs e)
    {
        await CloseModalAsync();
    }

    private async Task CloseModalAsync()
    {
        if (_isClosing)
            return;

        _isClosing = true;
        await CloseModalInternalAsync();
    }

    private async Task CloseModalInternalAsync()
    {
        try
        {
            if (Navigation?.ModalStack?.Count > 0)
                await Navigation.PopModalAsync();
        }
        catch (Exception ex)
        {
            Logger.Warning($"Search modal close warning: {ex.Message}");
        }
    }
}
