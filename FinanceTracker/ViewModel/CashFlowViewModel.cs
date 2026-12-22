using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceTracker.Core.Data;
using FinanceTracker.Core.Domain;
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
    private readonly CashFlowKind _kind;
    private readonly string _defaultCategoryName;
    private readonly string[] _seedCategoryNames;

    private DateTime _selectedMonth;
    private bool _hasLoadedOnce;

    public ObservableCollection<CashFlowEntryModel> Items { get; } = new();

    public string HeaderTitle { get; }
    public string TotalLabel { get; }
    public string ValueToolTip { get; }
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
        _selectedMonth.ToString("MMMM", CultureInfo.InvariantCulture).ToUpperInvariant();

    public string SelectedYearDisplay =>
        _selectedMonth.Year.ToString(CultureInfo.InvariantCulture);

    protected CashFlowViewModel(
        ICashFlowRepository repository,
        IDialogService dialogService,
        CashFlowKind kind,
        string headerTitle,
        string totalLabel,
        string valueToolTip,
        string accentColorHex,
        string valueColorHex,
        string defaultCategoryName,
        string[] seedCategoryNames)
    {
        _repository = repository;
        _dialogService = dialogService;
        _kind = kind;
        HeaderTitle = headerTitle;
        TotalLabel = totalLabel;
        ValueToolTip = valueToolTip;
        AccentColorHex = accentColorHex;
        ValueColorHex = valueColorHex;
        _defaultCategoryName = defaultCategoryName;
        _seedCategoryNames = seedCategoryNames;

        var today = DateTime.Today;
        _selectedMonth = new DateTime(today.Year, today.Month, 1);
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
                for (int i = 0; i < _seedCategoryNames.Length; i++)
                {
                    loadedItems.Add(new CashFlowEntryModel(
                        _seedCategoryNames[i],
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
            StatusMessage = $"Failed to load data: {ex.Message}";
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
            _defaultCategoryName,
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

        string displayName = string.IsNullOrWhiteSpace(item.Name) ? _defaultCategoryName : item.Name.Trim();
        if (!_dialogService.Confirm("Remove Category", $"Remove \"{displayName}\" ({item.Value:N2} zł) from {SelectedMonthDisplay} {SelectedYearDisplay}?"))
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
            StatusMessage = $"Failed to save changes: {ex.Message}";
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

        var series = new List<ISeries>(positiveItems.Count);
        foreach (var item in positiveItems)
        {
            series.Add(new PieSeries<double>
            {
                Name = string.IsNullOrWhiteSpace(item.Name) ? _defaultCategoryName : item.Name,
                Values = new[] { (double)item.Value },
                InnerRadius = 56,
                HoverPushout = 6,
                Fill = new SolidColorPaint(SKColor.Parse(item.ColorHex)),
                Stroke = new SolidColorPaint(SKColor.Parse("#1A1A1A"), 2)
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
