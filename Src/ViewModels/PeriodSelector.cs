using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using LedgerAndroid.Src.Utility;
using FilterMode = LedgerAndroid.Src.Utility.FilterMode;

namespace LedgerAndroid.Src.ViewModels;

/// <summary>
/// Shared period-filter state (All time / Monthly / Financial year / Custom) used by the
/// Admin and Salesperson dashboards. Bind it to <c>PeriodFilterView</c>.
/// Raises <see cref="Changed"/> whenever the effective date range changes.
/// </summary>
public sealed class PeriodSelector : INotifyPropertyChanged
{
    private FilterMode _mode = FilterMode.AllTime;
    private MonthOption? _selectedMonth;
    private FinancialYearOption? _selectedFinancialYear;
    private DateTime _customFrom = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DateTime _customTo = DateTime.Today;
    private (DateTime? From, DateTime? To) _appliedCustomRange = (null, null);
    private string? _validationMessage;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? Changed;

    public ObservableCollection<MonthOption> MonthOptions { get; } = new();
    public ObservableCollection<FinancialYearOption> FinancialYearOptions { get; } = new();

    public ICommand SelectAllTimeCommand { get; }
    public ICommand SelectMonthlyCommand { get; }
    public ICommand SelectFinancialYearCommand { get; }
    public ICommand SelectCustomCommand { get; }
    public ICommand ApplyCustomRangeCommand { get; }

    public PeriodSelector()
    {
        // MonthOptions are populated dynamically via SetAvailableMonths so empty months are hidden.
        foreach (var fy in PeriodOptions.BuildFinancialYears(6))
            FinancialYearOptions.Add(fy);

        _selectedFinancialYear = FinancialYearOptions.FirstOrDefault();

        SelectAllTimeCommand = new Command(() => SwitchMode(FilterMode.AllTime));
        SelectMonthlyCommand = new Command(() => SwitchMode(FilterMode.Monthly));
        SelectFinancialYearCommand = new Command(() => SwitchMode(FilterMode.FinancialYear));
        SelectCustomCommand = new Command(() => SwitchMode(FilterMode.Custom));
        ApplyCustomRangeCommand = new Command(ApplyCustomRange);
    }

    public FilterMode Mode => _mode;
    public bool IsAllTimeMode => _mode == FilterMode.AllTime;
    public bool IsMonthlyMode => _mode == FilterMode.Monthly;
    public bool IsFinancialYearMode => _mode == FilterMode.FinancialYear;
    public bool IsCustomMode => _mode == FilterMode.Custom;
    public bool HasCustomApplied => _mode == FilterMode.Custom && _appliedCustomRange.From.HasValue && _appliedCustomRange.To.HasValue;
    public bool HasAvailableMonths => MonthOptions.Count > 0;
    public bool ShowMonthlyPicker => IsMonthlyMode && HasAvailableMonths;
    public bool ShowNoMonthsMessage => IsMonthlyMode && !HasAvailableMonths;

    /// <summary>Populates available months containing at least 1 record, preserving valid selection.</summary>
    public void SetAvailableMonths(IReadOnlyList<MonthOption> months)
    {
        var sameOrder = MonthOptions.Count == months.Count &&
                        MonthOptions.Select(m => (m.Year, m.Month))
                            .SequenceEqual(months.Select(m => (m.Year, m.Month)));

        if (sameOrder)
            return;

        var previous = _selectedMonth;
        MonthOptions.Clear();
        foreach (var m in months)
            MonthOptions.Add(m);

        var matching = previous is not null
            ? MonthOptions.FirstOrDefault(m => m.Year == previous.Year && m.Month == previous.Month)
            : null;

        _selectedMonth = matching ?? MonthOptions.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedMonth));
        OnPropertyChanged(nameof(HasAvailableMonths));
        OnPropertyChanged(nameof(ShowMonthlyPicker));
        OnPropertyChanged(nameof(ShowNoMonthsMessage));
        OnPropertyChanged(nameof(Description));

        if (_mode == FilterMode.Monthly &&
            (previous is null || _selectedMonth is null || previous != _selectedMonth))
        {
            Changed?.Invoke();
        }
    }

    public MonthOption? SelectedMonth
    {
        get => _selectedMonth;
        set
        {
            if (value is null || value == _selectedMonth) return;
            _selectedMonth = value;
            OnPropertyChanged();
            if (_mode == FilterMode.Monthly) RaiseChanged();
        }
    }

    public FinancialYearOption? SelectedFinancialYear
    {
        get => _selectedFinancialYear;
        set
        {
            if (value is null || value == _selectedFinancialYear) return;
            _selectedFinancialYear = value;
            OnPropertyChanged();
            if (_mode == FilterMode.FinancialYear) RaiseChanged();
        }
    }

    public DateTime CustomFrom
    {
        get => _customFrom;
        set { _customFrom = value.Date; OnPropertyChanged(); }
    }

    public DateTime CustomTo
    {
        get => _customTo;
        set { _customTo = value.Date; OnPropertyChanged(); }
    }

    public string? ValidationMessage
    {
        get => _validationMessage;
        private set { _validationMessage = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasValidationMessage)); }
    }

    public bool HasValidationMessage => !string.IsNullOrEmpty(_validationMessage);

    /// <summary>Inclusive (From, To) for the current mode. Null/null = no restriction.</summary>
    public (DateTime? From, DateTime? To) Range => _mode switch
    {
        FilterMode.Monthly when _selectedMonth is not null
            => (_selectedMonth.Range.From, _selectedMonth.Range.To),
        FilterMode.FinancialYear when _selectedFinancialYear is not null
            => (_selectedFinancialYear.Range.From, _selectedFinancialYear.Range.To),
        FilterMode.Custom => _appliedCustomRange,
        _ => (null, null)
    };

    public string Description
    {
        get
        {
            if (_mode == FilterMode.Monthly && MonthOptions.Count == 0)
                return "No months with records available";

            var (from, to) = Range;
            if (from is null || to is null)
                return _mode == FilterMode.Custom
                    ? "Pick From and To dates, then tap Apply"
                    : "Showing all records";
            return $"{from:dd MMM yyyy} - {to:dd MMM yyyy}";
        }
    }

    private void SwitchMode(FilterMode mode)
    {
        if (_mode == mode) return;

        _mode = mode;
        ValidationMessage = null;
        if (mode == FilterMode.Custom)
            _appliedCustomRange = (null, null);

        OnPropertyChanged(nameof(Mode));
        OnPropertyChanged(nameof(IsAllTimeMode));
        OnPropertyChanged(nameof(IsMonthlyMode));
        OnPropertyChanged(nameof(IsFinancialYearMode));
        OnPropertyChanged(nameof(IsCustomMode));
        OnPropertyChanged(nameof(HasCustomApplied));
        OnPropertyChanged(nameof(ShowMonthlyPicker));
        OnPropertyChanged(nameof(ShowNoMonthsMessage));

        RaiseChanged();
    }

    private void ApplyCustomRange()
    {
        if (_customFrom > _customTo)
        {
            ValidationMessage = "'From' date must not be after 'To' date";
            return;
        }

        ValidationMessage = null;
        _appliedCustomRange = (_customFrom.Date, _customTo.Date.AddDays(1).AddTicks(-1));
        OnPropertyChanged(nameof(HasCustomApplied));
        RaiseChanged();
    }

    private void RaiseChanged()
    {
        OnPropertyChanged(nameof(Description));
        Changed?.Invoke();
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
