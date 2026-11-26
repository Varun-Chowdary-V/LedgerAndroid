using System.Collections;
using System.Collections.Specialized;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.Views;

/// <summary>
/// Searchable dropdown control replacing native Pickers with a searchable modal selector sheet.
/// </summary>
public partial class SearchablePickerView : ContentView
{
    private INotifyCollectionChanged? _subscribedCollection;

    public static readonly BindableProperty ItemsSourceProperty = BindableProperty.Create(
        nameof(ItemsSource),
        typeof(IEnumerable),
        typeof(SearchablePickerView),
        defaultValue: null,
        propertyChanged: OnItemsSourceChanged);

    public static readonly BindableProperty SelectedItemProperty = BindableProperty.Create(
        nameof(SelectedItem),
        typeof(object),
        typeof(SearchablePickerView),
        defaultValue: null,
        defaultBindingMode: BindingMode.TwoWay,
        propertyChanged: OnSelectedItemChanged);

    public static readonly BindableProperty ItemDisplayPropertyProperty = BindableProperty.Create(
        nameof(ItemDisplayProperty),
        typeof(string),
        typeof(SearchablePickerView),
        defaultValue: null,
        propertyChanged: (b, _, _) => (b as SearchablePickerView)?.UpdateDisplay());

    public static readonly BindableProperty TitleProperty = BindableProperty.Create(
        nameof(Title),
        typeof(string),
        typeof(SearchablePickerView),
        defaultValue: "Select an option...",
        propertyChanged: OnTitleChanged);

    public static readonly BindableProperty SearchPlaceholderProperty = BindableProperty.Create(
        nameof(SearchPlaceholder),
        typeof(string),
        typeof(SearchablePickerView),
        defaultValue: "Type to search...");

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public string? ItemDisplayProperty
    {
        get => (string?)GetValue(ItemDisplayPropertyProperty);
        set => SetValue(ItemDisplayPropertyProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string SearchPlaceholder
    {
        get => (string)GetValue(SearchPlaceholderProperty);
        set => SetValue(SearchPlaceholderProperty, value);
    }

    public SearchablePickerView()
    {
        InitializeComponent();
        UpdateDisplay();
        Unloaded += (_, _) => UnsubscribeCollection();
    }

    private static void OnItemsSourceChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is SearchablePickerView picker)
        {
            picker.UnsubscribeCollection();
            if (newValue is INotifyCollectionChanged notify)
            {
                picker._subscribedCollection = notify;
                notify.CollectionChanged += picker.OnCollectionChanged;
            }
            picker.UpdateDisplay();
        }
    }

    private static void OnSelectedItemChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is SearchablePickerView picker)
            picker.UpdateDisplay();
    }

    private static void OnTitleChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is SearchablePickerView picker)
            picker.UpdateDisplay();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(UpdateDisplay);
    }

    private void UnsubscribeCollection()
    {
        if (_subscribedCollection != null)
        {
            _subscribedCollection.CollectionChanged -= OnCollectionChanged;
            _subscribedCollection = null;
        }
    }

    private void UpdateDisplay()
    {
        var hasSelection = SelectedItem != null;
        DisplayLabel.Text = hasSelection
            ? FormatDisplayText(SelectedItem)
            : (string.IsNullOrWhiteSpace(Title) ? "Select..." : Title);

        var lightColor = ResolveColor(hasSelection ? "Gray900" : "Gray500");
        var darkColor = ResolveColor(hasSelection ? "White" : "Gray300");
        DisplayLabel.SetAppThemeColor(Label.TextColorProperty, lightColor, darkColor);
    }

    private async void OnPickerTapped(object? sender, TappedEventArgs e)
    {
        if (!IsEnabled || ItemsSource == null)
            return;

        var rows = new List<PickerOptionRow>();
        foreach (var item in ItemsSource)
        {
            if (item == null)
                continue;

            var display = FormatDisplayText(item);
            var search = BuildSearchText(item, display);
            var isSelected = Equals(item, SelectedItem);
            rows.Add(new PickerOptionRow(item, display, search, isSelected));
        }

        if (rows.Count == 0)
            return;

        var modalTitle = string.IsNullOrWhiteSpace(Title) ? "Select Option" : Title.TrimEnd('.');
        var page = new SearchablePickerModalPage(
            modalTitle,
            SearchPlaceholder,
            rows,
            selected => SelectedItem = selected);

        var nav = Shell.Current?.Navigation ?? Navigation;
        if (nav != null)
            await nav.PushModalAsync(page);
    }

    private string FormatDisplayText(object? item)
    {
        if (item == null)
            return string.Empty;

        return item switch
        {
            Salesperson sp => string.IsNullOrWhiteSpace(ItemDisplayProperty) ? sp.DisplayWithId : ResolveProperty(sp, ItemDisplayProperty) ?? sp.DisplayWithId,
            Party p => string.IsNullOrWhiteSpace(ItemDisplayProperty) ? p.DisplayWithId : ResolveProperty(p, ItemDisplayProperty) ?? p.DisplayWithId,
            Sale s => string.IsNullOrWhiteSpace(ItemDisplayProperty) ? s.LookupDisplay : ResolveProperty(s, ItemDisplayProperty) ?? s.LookupDisplay,
            MonthOption m => m.Label,
            FinancialYearOption fy => fy.Label,
            Role r => r.ToDisplayString(),
            DeliveryStatus d => d.ToDisplayString(),
            GrnRequired g => g.ToDisplayString(),
            PaymentStatus ps => ps.ToDisplayString(),
            _ => ResolveProperty(item, ItemDisplayProperty) ?? item.ToString() ?? string.Empty
        };
    }

    private static string BuildSearchText(object item, string display)
    {
        return item switch
        {
            Salesperson sp when sp.Aliases.Count > 0 => $"{display} {string.Join(" ", sp.Aliases)}",
            Sale s => $"{display} {s.SalespersonId} {s.PartyId} {s.GrnNumber} {s.PoNumber}",
            Party p => $"{display} {p.Id} {p.Name}",
            _ => display
        };
    }

    private static string? ResolveProperty(object item, string? propertyName)
    {
        if (string.IsNullOrWhiteSpace(propertyName))
            return null;

        var prop = item.GetType().GetProperty(propertyName.Trim());
        return prop?.GetValue(item)?.ToString();
    }

    private static Color ResolveColor(string key)
    {
        if (Application.Current?.Resources.TryGetValue(key, out var val) == true && val is Color c)
            return c;
        return new Color();
    }
}
