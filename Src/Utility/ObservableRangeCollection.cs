using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace LedgerAndroid.Src.Utility;

/// <summary>
/// ObservableCollection supporting single-notification bulk replacement so MAUI
/// BindableLayout and Picker controls do not trigger N layout passes per reload.
/// </summary>
public class ObservableRangeCollection<T> : ObservableCollection<T>
{
    private bool _suppressNotifications;

    public void ReplaceRange(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var snapshot = items as IReadOnlyList<T> ?? items.ToList();
        CheckReentrancy();

        _suppressNotifications = true;
        try
        {
            Items.Clear();
            for (int i = 0; i < snapshot.Count; i++)
                Items.Add(snapshot[i]);
        }
        finally
        {
            _suppressNotifications = false;
        }

        base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        base.OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        base.OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    public void AddRange(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var snapshot = items as IReadOnlyList<T> ?? items.ToList();
        if (snapshot.Count == 0)
            return;

        CheckReentrancy();

        _suppressNotifications = true;
        try
        {
            for (int i = 0; i < snapshot.Count; i++)
                Items.Add(snapshot[i]);
        }
        finally
        {
            _suppressNotifications = false;
        }

        base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        base.OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        base.OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
    {
        if (_suppressNotifications)
            return;
        base.OnCollectionChanged(e);
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        if (_suppressNotifications)
            return;
        base.OnPropertyChanged(e);
    }
}
