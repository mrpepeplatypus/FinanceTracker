using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
using FinanceTracker.Currency;
using FinanceTracker.Localization;
using FinanceTracker.Model;
using FinanceTracker.Services;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace FinanceTracker.ViewModel;

public abstract partial class CashFlowViewModel : ObservableObject
{
    private static readonly string[] ColorPalette =
    {
        "#2ECC71",
        "#3498DB",
        "#E74C3C",
        "#F1C40F",
        "#9B59B6",
        "#E67E22",
        "#1ABC9C",
        "#E84393",
        "#34495E",
        "#00CEC9"
    };

    private readonly ICashFlowRepository _repository;
    private readonly IDialogService _dialogService;
    private readonly ILocalizationService _localization;
    private readonly ICurrencyService _currency;
    private readonly ICategorySuggestionCatalog? _categoryCatalog;
    private readonly CashFlowKind _kind;
    private readonly string _headerTitleKey;
    private readonly string _totalLabelKey;
    private readonly string _valueToolTipKey;
    private readonly string _defaultCategoryNameKey;
    private readonly string[] _seedCategoryNameKeys;

    private readonly SemaphoreSlim _operationLock = new(1, 1);
    private readonly List<CashFlowEntryModel> _trackedItems = new();
    private DateTime _selectedMonth;
    private bool _hasLoadedOnce;
    private bool _hasPreviousMonthItems;
    private string _activeSuggestionQuery = string.Empty;
    private List<(string Name, decimal Value, DateTime? LastEdited, string ColorHex)> _lastPersistedSnapshot = new();

    public ObservableCollection<CashFlowEntryModel> Items { get; } = new();
    public ObservableCollection<CategorySuggestion> FilteredSuggestions { get; } = new();
    public bool HasCategorySuggestions => _categoryCatalog is not null;

    [ObservableProperty]
    private CashFlowEntryModel? _activeSuggestionEntry;

    [ObservableProperty]
    private CategorySuggestion? _selectedSuggestion;

    [ObservableProperty]
    private bool _isSuggestionsOpen;

    public string HeaderTitle => _localization.GetString(_headerTitleKey);
    public string TotalLabel => _localization.GetString(_totalLabelKey);
    public string ValueToolTip => _localization.GetString(_valueToolTipKey);
    public string DefaultCategoryName => _localization.GetString(_defaultCategoryNameKey);
    public string AccentColorHex { get; }
    public string ValueColorHex { get; }

    [ObservableProperty]
    private ISeries[] _chartSeries = Array.Empty<ISeries>();

    [ObservableProperty]
    private decimal _totalAmount;

    [ObservableProperty]
    private bool _hasChartData;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportPreviousMonthCommand))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportPreviousMonthCommand))]
    private bool _canImportPreviousMonth;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public string SelectedMonthDisplay =>
        _localization.GetMonthName(_selectedMonth.Month).ToUpper(_localization.CurrentCulture);

    public string SelectedYearDisplay =>
        _selectedMonth.Year.ToString(CultureInfo.InvariantCulture);

    protected CashFlowViewModel(
        ICashFlowRepository repository,
        IDialogService dialogService,
        CashFlowKind kind,
        string headerTitleKey,
        string totalLabelKey,
        string valueToolTipKey,
        string accentColorHex,
        string valueColorHex,
        string defaultCategoryNameKey,
        string[] seedCategoryNameKeys,
        ILocalizationService? localization = null,
        ICurrencyService? currency = null,
        ICategorySuggestionCatalog? categoryCatalog = null)
    {
        _repository = repository;
        _dialogService = dialogService;
        _localization = localization ?? LocalizationService.Current;
        _currency = currency ?? CurrencyService.Current;
        _categoryCatalog = categoryCatalog;
        _kind = kind;
        _headerTitleKey = headerTitleKey;
        _totalLabelKey = totalLabelKey;
        _valueToolTipKey = valueToolTipKey;
        AccentColorHex = accentColorHex;
        ValueColorHex = valueColorHex;
        _defaultCategoryNameKey = defaultCategoryNameKey;
        _seedCategoryNameKeys = seedCategoryNameKeys;

        var today = DateTime.Today;
        _selectedMonth = new DateTime(today.Year, today.Month, 1);

        Items.CollectionChanged += OnItemsCollectionChanged;
        _localization.LanguageChanged += OnLanguageChanged;
        _currency.CurrencyChanged += OnCurrencyChanged;
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(HeaderTitle));
        OnPropertyChanged(nameof(TotalLabel));
        OnPropertyChanged(nameof(ValueToolTip));
        OnPropertyChanged(nameof(DefaultCategoryName));
        OnPropertyChanged(nameof(SelectedMonthDisplay));
        RefreshActiveSuggestions();
        RebuildSummaryAndChart();
    }

    private void OnCurrencyChanged(object? sender, EventArgs e)
    {
        RebuildSummaryAndChart();
    }

    public void ClearInMemoryData()
    {
        CloseSuggestions();
        Items.Clear();
        _lastPersistedSnapshot.Clear();
        _hasLoadedOnce = true;
        _hasPreviousMonthItems = false;
        StatusMessage = string.Empty;
        RebuildSummaryAndChart();
        UpdateCanImportPreviousMonth();
    }

    [RelayCommand]
    public async Task EnsureLoadedAsync()
    {
        if (_hasLoadedOnce || IsBusy)
        {
            return;
        }

        await LoadSelectedMonthAsync();
    }

    [RelayCommand]
    public async Task LoadSelectedMonthAsync()
    {
        if (IsBusy)
        {
            return;
        }

        await _operationLock.WaitAsync();
        IsBusy = true;
        try
        {
            int targetYear = _selectedMonth.Year;
            int targetMonth = _selectedMonth.Month;
            await _repository.InitializeAsync();
            var stored = await _repository.GetByMonthAsync(_kind, targetYear, targetMonth);

            bool shouldPersistDefaults = false;
            var loadedItems = new List<CashFlowEntryModel>();

            if (stored.Count == 0 && !_hasLoadedOnce && !await _repository.HasAnyItemsAsync())
            {
                for (int i = 0; i < _seedCategoryNameKeys.Length; i++)
                {
                    loadedItems.Add(new CashFlowEntryModel(
                        _localization.GetString(_seedCategoryNameKeys[i]),
                        0m,
                        null,
                        ColorPalette[i % ColorPalette.Length]));
                }
                shouldPersistDefaults = true;
            }
            else
            {
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entity in stored)
                {
                    string colorHex = !string.IsNullOrWhiteSpace(entity.ColorHex)
                        ? entity.ColorHex
                        : PickNextColor(used, loadedItems.Count);
                    used.Add(colorHex);

                    if (string.IsNullOrWhiteSpace(entity.ColorHex))
                    {
                        shouldPersistDefaults = true;
                    }

                    loadedItems.Add(new CashFlowEntryModel(
                        entity.Name,
                        entity.Value,
                        entity.LastEditedUtc?.ToLocalTime(),
                        colorHex));
                }
            }

            Items.Clear();
            CloseSuggestions();
            foreach (var item in loadedItems)
            {
                Items.Add(item);
            }

            if (shouldPersistDefaults && Items.Count > 0)
            {
                await _repository.SaveMonthAsync(_kind, targetYear, targetMonth, CreateMonthEntities(targetYear, targetMonth, Items));
            }

            _lastPersistedSnapshot = CaptureSnapshot(Items);
            _hasPreviousMonthItems = await HasPreviousMonthItemsAsync(new DateTime(targetYear, targetMonth, 1));
            _hasLoadedOnce = true;
            RebuildSummaryAndChart();
            UpdateCanImportPreviousMonth();
            StatusMessage = string.Empty;
        }
        catch (Exception ex)
        {
            _hasPreviousMonthItems = false;
            UpdateCanImportPreviousMonth();
            StatusMessage = _localization.Format(LocalizationKeys.CashFlowLoadError, ex.Message);
        }
        finally
        {
            IsBusy = false;
            _operationLock.Release();
        }
    }

    [RelayCommand]
    private async Task PreviousMonthAsync() => await ChangeMonthAsync(-1);

    [RelayCommand]
    private async Task NextMonthAsync() => await ChangeMonthAsync(1);

    [RelayCommand]
    private async Task PreviousYearAsync() => await ChangeYearAsync(-1);

    [RelayCommand]
    private async Task NextYearAsync() => await ChangeYearAsync(1);

    [RelayCommand]
    private async Task AddCategoryAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var used = Items.Select(i => i.ColorHex).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var entry = new CashFlowEntryModel(
            _localization.GetString(_defaultCategoryNameKey),
            0m,
            null,
            PickNextColor(used, Items.Count));

        Items.Add(entry);
        RebuildSummaryAndChart();
        UpdateCanImportPreviousMonth();
        await SafePersistAsync();
    }

    [RelayCommand(CanExecute = nameof(CanExecuteImportPreviousMonth))]
    private async Task ImportPreviousMonthAsync()
    {
        if (IsBusy || Items.Count > 0 || !TryGetPreviousMonth(_selectedMonth, out var previousMonth))
        {
            return;
        }

        await _operationLock.WaitAsync();
        IsBusy = true;
        try
        {
            if (Items.Count > 0)
            {
                return;
            }

            int targetYear = _selectedMonth.Year;
            int targetMonth = _selectedMonth.Month;
            await _repository.InitializeAsync();
            var previousItems = await _repository.GetByMonthAsync(_kind, previousMonth.Year, previousMonth.Month);
            if (previousItems.Count == 0)
            {
                _hasPreviousMonthItems = false;
                UpdateCanImportPreviousMonth();
                return;
            }

            var usedColors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var importedItems = new List<CashFlowEntryModel>(previousItems.Count);
            foreach (var entity in previousItems)
            {
                string colorHex = !string.IsNullOrWhiteSpace(entity.ColorHex)
                    ? entity.ColorHex
                    : PickNextColor(usedColors, importedItems.Count);
                usedColors.Add(colorHex);

                importedItems.Add(new CashFlowEntryModel(
                    entity.Name,
                    0m,
                    null,
                    colorHex));
            }

            await _repository.SaveMonthAsync(_kind, targetYear, targetMonth, CreateMonthEntities(targetYear, targetMonth, importedItems));

            Items.Clear();
            foreach (var item in importedItems)
            {
                Items.Add(item);
            }

            _lastPersistedSnapshot = CaptureSnapshot(Items);
            RebuildSummaryAndChart();
            UpdateCanImportPreviousMonth();
            StatusMessage = string.Empty;
        }
        catch (Exception ex)
        {
            StatusMessage = _localization.Format(LocalizationKeys.CashFlowImportError, ex.Message);
        }
        finally
        {
            IsBusy = false;
            _operationLock.Release();
        }
    }

    [RelayCommand]
    private async Task AddValueAsync(CashFlowEntryModel? item)
    {
        if (IsBusy || item is null || !TryParsePositiveDecimal(item.AmountToAdd, out decimal amount))
        {
            return;
        }

        item.AddValue(amount);
        RebuildSummaryAndChart();
        await SafePersistAsync();
    }

    [RelayCommand]
    private async Task UndoAsync(CashFlowEntryModel? item)
    {
        if (IsBusy || item is null || !item.Undo())
        {
            return;
        }

        RebuildSummaryAndChart();
        await SafePersistAsync();
    }

    [RelayCommand]
    private async Task RemoveAsync(CashFlowEntryModel? item)
    {
        if (IsBusy || item is null || !Items.Contains(item))
        {
            return;
        }

        string defaultCategoryName = _localization.GetString(_defaultCategoryNameKey);
        string displayName = string.IsNullOrWhiteSpace(item.Name) ? defaultCategoryName : item.Name.Trim();
        string confirmTitle = _localization.GetString(LocalizationKeys.CashFlowRemoveConfirmTitle);
        string confirmMessage = _localization.Format(
            LocalizationKeys.CashFlowRemoveConfirmMessage,
            displayName,
            _currency.FormatAmount(item.Value, _localization.CurrentCulture),
            SelectedMonthDisplay,
            SelectedYearDisplay);

        if (!_dialogService.Confirm(confirmTitle, confirmMessage))
        {
            return;
        }

        if (IsBusy || !Items.Remove(item))
        {
            return;
        }

        if (ReferenceEquals(ActiveSuggestionEntry, item))
        {
            CloseSuggestions();
        }

        RebuildSummaryAndChart();
        UpdateCanImportPreviousMonth();
        await SafePersistAsync();
    }

    [RelayCommand]
    private async Task CommitChangesAsync()
    {
        if (IsBusy || !HasUnsavedChanges())
        {
            return;
        }

        RebuildSummaryAndChart();
        await SafePersistAsync();
    }

    [RelayCommand]
    private void UpdateCategorySuggestions(CategorySuggestionQuery? query)
    {
        if (_categoryCatalog is null || query?.Entry is null)
        {
            CloseSuggestions();
            return;
        }

        _activeSuggestionQuery = query.Text ?? string.Empty;
        query.Entry.IconKey = _categoryCatalog.ResolveIconKey(_activeSuggestionQuery);

        var matches = _categoryCatalog.Search(_activeSuggestionQuery, _localization);
        ReplaceFilteredSuggestions(matches);

        if (FilteredSuggestions.Count == 0)
        {
            IsSuggestionsOpen = false;
            ActiveSuggestionEntry = null;
            SelectedSuggestion = null;
            return;
        }

        ActiveSuggestionEntry = query.Entry;
        SelectedSuggestion = null;
        IsSuggestionsOpen = true;
    }

    [RelayCommand]
    private void MoveSuggestionSelection(CategorySuggestionNavigation? navigation)
    {
        if (_categoryCatalog is null || navigation?.Entry is null || navigation.Delta == 0)
        {
            return;
        }

        if (!IsSuggestionsOpen || !ReferenceEquals(ActiveSuggestionEntry, navigation.Entry))
        {
            if (navigation.Delta < 0)
            {
                return;
            }

            _activeSuggestionQuery = navigation.Text ?? string.Empty;
            var matches = string.IsNullOrWhiteSpace(_activeSuggestionQuery)
                ? _categoryCatalog.GetAll(_localization)
                : _categoryCatalog.Search(_activeSuggestionQuery, _localization);

            ReplaceFilteredSuggestions(matches);
            if (FilteredSuggestions.Count == 0)
            {
                return;
            }

            ActiveSuggestionEntry = navigation.Entry;
            SelectedSuggestion = FilteredSuggestions[0];
            IsSuggestionsOpen = true;
            return;
        }

        if (FilteredSuggestions.Count == 0)
        {
            return;
        }

        int currentIndex = SelectedSuggestion is null ? -1 : FilteredSuggestions.IndexOf(SelectedSuggestion);
        int nextIndex = currentIndex < 0
            ? (navigation.Delta > 0 ? 0 : FilteredSuggestions.Count - 1)
            : (currentIndex + navigation.Delta + FilteredSuggestions.Count) % FilteredSuggestions.Count;

        SelectedSuggestion = FilteredSuggestions[nextIndex];
    }

    [RelayCommand]
    private async Task SelectCategorySuggestionAsync(CategorySuggestionSelection? selection)
    {
        if (selection?.Suggestion is null)
        {
            CloseSuggestions();
            return;
        }

        var targetEntry = selection.Entry ?? ActiveSuggestionEntry;
        if (targetEntry is null)
        {
            CloseSuggestions();
            return;
        }

        targetEntry.Name = selection.Suggestion.Name;
        targetEntry.IconKey = selection.Suggestion.IconKey;
        CloseSuggestions();
        await CommitChangesAsync();
    }

    [RelayCommand]
    private void CloseSuggestions()
    {
        _activeSuggestionQuery = string.Empty;
        IsSuggestionsOpen = false;
        ActiveSuggestionEntry = null;
        SelectedSuggestion = null;
        if (FilteredSuggestions.Count > 0)
        {
            FilteredSuggestions.Clear();
        }
    }

    private void RefreshActiveSuggestions()
    {
        if (_categoryCatalog is null || !IsSuggestionsOpen || ActiveSuggestionEntry is null)
        {
            return;
        }

        var matches = string.IsNullOrWhiteSpace(_activeSuggestionQuery)
            ? _categoryCatalog.GetAll(_localization)
            : _categoryCatalog.Search(_activeSuggestionQuery, _localization);

        ReplaceFilteredSuggestions(matches);
        SelectedSuggestion = null;
        if (FilteredSuggestions.Count == 0)
        {
            IsSuggestionsOpen = false;
            ActiveSuggestionEntry = null;
        }
    }

    private void ReplaceFilteredSuggestions(IReadOnlyList<CategorySuggestion> matches)
    {
        FilteredSuggestions.Clear();
        foreach (var match in matches)
        {
            FilteredSuggestions.Add(match);
        }
    }

    private void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var tracked in _trackedItems)
            {
                tracked.PropertyChanged -= OnEntryPropertyChanged;
            }

            _trackedItems.Clear();
            foreach (var item in Items)
            {
                TrackEntry(item);
            }

            return;
        }

        if (e.OldItems is not null)
        {
            foreach (CashFlowEntryModel oldItem in e.OldItems)
            {
                oldItem.PropertyChanged -= OnEntryPropertyChanged;
                _trackedItems.Remove(oldItem);
            }
        }

        if (e.NewItems is not null)
        {
            foreach (CashFlowEntryModel newItem in e.NewItems)
            {
                TrackEntry(newItem);
            }
        }
    }

    private void TrackEntry(CashFlowEntryModel entry)
    {
        entry.PropertyChanged += OnEntryPropertyChanged;
        _trackedItems.Add(entry);
        entry.IconKey = _categoryCatalog?.ResolveIconKey(entry.Name);
    }

    private void OnEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CashFlowEntryModel.Name) && sender is CashFlowEntryModel entry)
        {
            entry.IconKey = _categoryCatalog?.ResolveIconKey(entry.Name);
        }
    }

    private async Task ChangeMonthAsync(int monthOffset)
    {
        if (IsBusy)
        {
            return;
        }

        int totalMonths = (_selectedMonth.Year * 12) + (_selectedMonth.Month - 1) + monthOffset;
        const int minTotalMonths = 12;
        const int maxTotalMonths = (9999 * 12) + 11;
        if (totalMonths < minTotalMonths || totalMonths > maxTotalMonths)
        {
            return;
        }

        _selectedMonth = _selectedMonth.AddMonths(monthOffset);
        OnPropertyChanged(nameof(SelectedMonthDisplay));
        OnPropertyChanged(nameof(SelectedYearDisplay));
        await LoadSelectedMonthAsync();
    }

    private async Task ChangeYearAsync(int yearOffset)
    {
        if (IsBusy)
        {
            return;
        }

        int targetYear = _selectedMonth.Year + yearOffset;
        if (targetYear < 1 || targetYear > 9999)
        {
            return;
        }

        _selectedMonth = _selectedMonth.AddYears(yearOffset);
        OnPropertyChanged(nameof(SelectedYearDisplay));
        await LoadSelectedMonthAsync();
    }

    private async Task SafePersistAsync()
    {
        int targetYear = _selectedMonth.Year;
        int targetMonth = _selectedMonth.Month;
        var entities = CreateMonthEntities(targetYear, targetMonth, Items);
        var snapshot = CaptureSnapshot(Items);

        await _operationLock.WaitAsync();
        try
        {
            await _repository.SaveMonthAsync(_kind, targetYear, targetMonth, entities);
            _lastPersistedSnapshot = snapshot;
            StatusMessage = string.Empty;
        }
        catch (Exception ex)
        {
            StatusMessage = _localization.Format(LocalizationKeys.CashFlowSaveError, ex.Message);
        }
        finally
        {
            _operationLock.Release();
        }
    }

    private List<CashFlowItem> CreateMonthEntities(int year, int month, IEnumerable<CashFlowEntryModel> source) =>
        source.Select((item, idx) => new CashFlowItem
        {
            Year = year,
            Month = month,
            Kind = _kind,
            Name = item.Name,
            Value = item.Value,
            LastEditedUtc = item.LastEdited?.ToUniversalTime(),
            ColorHex = item.ColorHex,
            SortOrder = idx
        }).ToList();

    private static List<(string Name, decimal Value, DateTime? LastEdited, string ColorHex)> CaptureSnapshot(
        IEnumerable<CashFlowEntryModel> source) =>
        source.Select(i => (i.Name ?? string.Empty, i.Value, i.LastEdited, i.ColorHex ?? string.Empty)).ToList();

    private bool HasUnsavedChanges()
    {
        if (Items.Count != _lastPersistedSnapshot.Count)
        {
            return true;
        }

        for (int i = 0; i < Items.Count; i++)
        {
            var current = Items[i];
            var saved = _lastPersistedSnapshot[i];
            if (!string.Equals(current.Name ?? string.Empty, saved.Name, StringComparison.Ordinal) ||
                current.Value != saved.Value ||
                current.LastEdited != saved.LastEdited ||
                !string.Equals(current.ColorHex ?? string.Empty, saved.ColorHex, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private bool CanExecuteImportPreviousMonth() => CanImportPreviousMonth && !IsBusy;

    private void UpdateCanImportPreviousMonth()
    {
        CanImportPreviousMonth = _hasPreviousMonthItems && Items.Count == 0;
    }

    private async Task<bool> HasPreviousMonthItemsAsync(DateTime currentMonth)
    {
        if (!TryGetPreviousMonth(currentMonth, out var previousMonth))
        {
            return false;
        }

        var previousItems = await _repository.GetByMonthAsync(_kind, previousMonth.Year, previousMonth.Month);
        return previousItems.Count > 0;
    }

    private static bool TryGetPreviousMonth(DateTime month, out DateTime previousMonth)
    {
        if (month.Year == 1 && month.Month == 1)
        {
            previousMonth = default;
            return false;
        }

        previousMonth = month.AddMonths(-1);
        return true;
    }

    private void RebuildSummaryAndChart()
    {
        decimal total = Items.Sum(i => i.Value);
        TotalAmount = total;

        foreach (var item in Items)
        {
            item.SharePercent = total > 0m && item.Value > 0m ? item.Value / total : 0m;
        }

        var positiveItems = Items.Where(i => i.Value > 0m).ToList();
        HasChartData = positiveItems.Count > 0;

        string defaultCategoryName = _localization.GetString(_defaultCategoryNameKey);
        var series = new List<ISeries>(positiveItems.Count);
        foreach (var item in positiveItems)
        {
            series.Add(new PieSeries<double>
            {
                Name = string.IsNullOrWhiteSpace(item.Name) ? defaultCategoryName : item.Name,
                Values = new[] { (double)item.Value },
                InnerRadius = 56,
                HoverPushout = 6,
                Fill = new SolidColorPaint(ChartColorHelper.ParseOrDefault(item.ColorHex, ColorPalette[0])),
                Stroke = new SolidColorPaint(SKColor.Parse("#1A1A1A"), 2),
                ToolTipLabelFormatter = point => _currency.FormatAmount(ChartColorHelper.SafeToDecimal(point.Coordinate.PrimaryValue), _localization.CurrentCulture)
            });
        }

        ChartSeries = series.ToArray();
    }

    private static string PickNextColor(HashSet<string> usedColors, int fallbackIndex)
    {
        foreach (string color in ColorPalette)
        {
            if (!usedColors.Contains(color))
            {
                return color;
            }
        }

        return ColorPalette[fallbackIndex % ColorPalette.Length];
    }

    public static bool TryParsePositiveDecimal(string? input, out decimal result) =>
        DecimalInputParser.TryParse(input, out result) && result > 0m;
}
