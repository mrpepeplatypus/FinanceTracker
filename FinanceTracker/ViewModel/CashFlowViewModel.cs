using System.Collections.ObjectModel;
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
    private readonly CashFlowKind _kind;
    private readonly string _headerTitleKey;
    private readonly string _totalLabelKey;
    private readonly string _valueToolTipKey;
    private readonly string _defaultCategoryNameKey;
    private readonly string[] _seedCategoryNameKeys;

    private DateTime _selectedMonth;
    private bool _hasLoadedOnce;

    public ObservableCollection<CashFlowEntryModel> Items { get; } = new();

    public string HeaderTitle => _localization.GetString(_headerTitleKey);
    public string TotalLabel => _localization.GetString(_totalLabelKey);
    public string ValueToolTip => _localization.GetString(_valueToolTipKey);
    public string AccentColorHex { get; }
    public string ValueColorHex { get; }

    [ObservableProperty]
    private ISeries[] _chartSeries = Array.Empty<ISeries>();

    [ObservableProperty]
    private decimal _totalAmount;

    [ObservableProperty]
    private bool _hasChartData;

    [ObservableProperty]
    private bool _isBusy;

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
        ICurrencyService? currency = null)
    {
        _repository = repository;
        _dialogService = dialogService;
        _localization = localization ?? LocalizationService.Current;
        _currency = currency ?? CurrencyService.Current;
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

        _localization.LanguageChanged += OnLanguageChanged;
        _currency.CurrencyChanged += OnCurrencyChanged;
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(HeaderTitle));
        OnPropertyChanged(nameof(TotalLabel));
        OnPropertyChanged(nameof(ValueToolTip));
        OnPropertyChanged(nameof(SelectedMonthDisplay));
        RebuildSummaryAndChart();
    }

    private void OnCurrencyChanged(object? sender, EventArgs e)
    {
        RebuildSummaryAndChart();
    }

    public void ClearInMemoryData()
    {
        Items.Clear();
        _hasLoadedOnce = true;
        StatusMessage = string.Empty;
        RebuildSummaryAndChart();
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

        IsBusy = true;
        try
        {
            await _repository.InitializeAsync();
            var stored = await _repository.GetByMonthAsync(_kind, _selectedMonth.Year, _selectedMonth.Month);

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
            foreach (var item in loadedItems)
            {
                Items.Add(item);
            }

            if (shouldPersistDefaults && Items.Count > 0)
            {
                await PersistCurrentMonthAsync();
            }

            _hasLoadedOnce = true;
            RebuildSummaryAndChart();
            StatusMessage = string.Empty;
        }
        catch (Exception ex)
        {
            StatusMessage = _localization.Format(LocalizationKeys.CashFlowLoadError, ex.Message);
        }
        finally
        {
            IsBusy = false;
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
        var used = Items.Select(i => i.ColorHex).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var entry = new CashFlowEntryModel(
            _localization.GetString(_defaultCategoryNameKey),
            0m,
            null,
            PickNextColor(used, Items.Count));

        Items.Add(entry);
        RebuildSummaryAndChart();
        await SafePersistAsync();
    }

    [RelayCommand]
    private async Task AddValueAsync(CashFlowEntryModel? item)
    {
        if (item is null || !TryParsePositiveDecimal(item.AmountToAdd, out decimal amount))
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
        if (item is null || !item.Undo())
        {
            return;
        }

        RebuildSummaryAndChart();
        await SafePersistAsync();
    }

    [RelayCommand]
    private async Task RemoveAsync(CashFlowEntryModel? item)
    {
        if (item is null || !Items.Contains(item))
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

        Items.Remove(item);
        RebuildSummaryAndChart();
        await SafePersistAsync();
    }

    [RelayCommand]
    private async Task CommitChangesAsync()
    {
        RebuildSummaryAndChart();
        await SafePersistAsync();
    }

    private async Task ChangeMonthAsync(int monthOffset)
    {
        _selectedMonth = _selectedMonth.AddMonths(monthOffset);
        OnPropertyChanged(nameof(SelectedMonthDisplay));
        OnPropertyChanged(nameof(SelectedYearDisplay));
        await LoadSelectedMonthAsync();
    }

    private async Task ChangeYearAsync(int yearOffset)
    {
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
        try
        {
            await PersistCurrentMonthAsync();
            StatusMessage = string.Empty;
        }
        catch (Exception ex)
        {
            StatusMessage = _localization.Format(LocalizationKeys.CashFlowSaveError, ex.Message);
        }
    }

    private Task PersistCurrentMonthAsync()
    {
        var entities = Items.Select((item, idx) => new CashFlowItem
        {
            Year = _selectedMonth.Year,
            Month = _selectedMonth.Month,
            Kind = _kind,
            Name = item.Name,
            Value = item.Value,
            LastEditedUtc = item.LastEdited?.ToUniversalTime(),
            ColorHex = item.ColorHex,
            SortOrder = idx
        }).ToList();

        return _repository.SaveMonthAsync(_kind, _selectedMonth.Year, _selectedMonth.Month, entities);
    }

    private void RebuildSummaryAndChart()
    {
        TotalAmount = Items.Sum(i => i.Value);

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
                Fill = new SolidColorPaint(SKColor.Parse(item.ColorHex)),
                Stroke = new SolidColorPaint(SKColor.Parse("#1A1A1A"), 2),
                ToolTipLabelFormatter = point => _currency.FormatAmount((decimal)point.Coordinate.PrimaryValue, _localization.CurrentCulture)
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
