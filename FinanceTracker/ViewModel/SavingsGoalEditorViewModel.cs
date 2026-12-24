using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceTracker.Core.Domain;
using FinanceTracker.Localization;

namespace FinanceTracker.ViewModel;

public partial class SavingsGoalEditorViewModel : ObservableObject
{
    private readonly int _existingId;
    private readonly DateTime _existingCreatedAtUtc;
    private readonly ILocalizationService _localization;
    private bool _suppressDateSync;

    public IReadOnlyList<SavingsPeriodType> AvailablePeriods { get; } = Enum.GetValues<SavingsPeriodType>();

    public IReadOnlyList<string> AvailableColors { get; } =
    [
        "#2ECC71",
        "#3498DB",
        "#1ABC9C",
        "#F1C40F",
        "#E67E22",
        "#9B59B6",
        "#E84393",
        "#00CEC9"
    ];

    public bool IsEditMode => _existingId > 0;

    public string DialogTitle => _localization.GetString(
        IsEditMode
            ? LocalizationKeys.SavingsGoalDialogEditTitle
            : LocalizationKeys.SavingsGoalDialogAddTitle);

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _targetAmountText = string.Empty;

    [ObservableProperty]
    private SavingsPeriodType _periodType = SavingsPeriodType.Monthly;

    [ObservableProperty]
    private DateTime? _startDate;

    [ObservableProperty]
    private DateTime? _targetDate;

    [ObservableProperty]
    private string _colorHex = "#2ECC71";

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _errorMessage = string.Empty;

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public SavingsGoal? Result { get; private set; }

    public event Action<bool>? RequestClose;

    public SavingsGoalEditorViewModel(
        SavingsGoal? existing = null,
        ILocalizationService? localization = null,
        Func<DateOnly>? todayProvider = null)
    {
        _localization = localization ?? LocalizationService.Current;
        _localization.LanguageChanged += OnLanguageChanged;

        DateOnly today = todayProvider?.Invoke() ?? DateOnly.FromDateTime(DateTime.Today);

        _suppressDateSync = true;
        if (existing is not null)
        {
            _existingId = existing.Id;
            _existingCreatedAtUtc = existing.CreatedAtUtc;
            _name = existing.Name;
            _targetAmountText = DecimalInputParser.FormatEditable(existing.TargetAmount, "0.##");
            _periodType = existing.PeriodType;
            _startDate = existing.StartDate.ToDateTime(TimeOnly.MinValue);
            _targetDate = existing.TargetDate.ToDateTime(TimeOnly.MinValue);
            _colorHex = string.IsNullOrWhiteSpace(existing.ColorHex) ? "#2ECC71" : existing.ColorHex;
            _notes = existing.Notes;
        }
        else
        {
            _startDate = today.ToDateTime(TimeOnly.MinValue);
            _targetDate = CalculatePeriodEnd(today, SavingsPeriodType.Monthly).ToDateTime(TimeOnly.MinValue);
        }
        _suppressDateSync = false;
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(DialogTitle));
    }

    partial void OnPeriodTypeChanged(SavingsPeriodType value)
    {
        if (_suppressDateSync || value == SavingsPeriodType.Custom || !StartDate.HasValue)
        {
            return;
        }

        _suppressDateSync = true;
        TargetDate = CalculatePeriodEnd(DateOnly.FromDateTime(StartDate.Value), value)
            .ToDateTime(TimeOnly.MinValue);
        _suppressDateSync = false;
    }

    partial void OnStartDateChanged(DateTime? value)
    {
        if (_suppressDateSync || PeriodType == SavingsPeriodType.Custom || !value.HasValue)
        {
            return;
        }

        _suppressDateSync = true;
        TargetDate = CalculatePeriodEnd(DateOnly.FromDateTime(value.Value), PeriodType)
            .ToDateTime(TimeOnly.MinValue);
        _suppressDateSync = false;
    }

    partial void OnTargetDateChanged(DateTime? value)
    {
        if (_suppressDateSync || PeriodType == SavingsPeriodType.Custom || !StartDate.HasValue || !value.HasValue)
        {
            return;
        }

        DateOnly expected = CalculatePeriodEnd(DateOnly.FromDateTime(StartDate.Value), PeriodType);
        if (DateOnly.FromDateTime(value.Value) != expected)
        {
            _suppressDateSync = true;
            PeriodType = SavingsPeriodType.Custom;
            _suppressDateSync = false;
        }
    }

    [RelayCommand]
    private void SelectColor(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex))
        {
            ColorHex = hex;
        }
    }

    [RelayCommand]
    private void Save()
    {
        ErrorMessage = string.Empty;

        string trimmedName = Name?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmedName))
        {
            ErrorMessage = _localization.GetString(LocalizationKeys.SavingsGoalDialogErrorNameRequired);
            return;
        }

        if (!DecimalInputParser.TryParse(TargetAmountText, out decimal targetAmount) || targetAmount <= 0m)
        {
            ErrorMessage = _localization.GetString(LocalizationKeys.SavingsGoalDialogErrorTargetPositive);
            return;
        }

        if (!StartDate.HasValue || !TargetDate.HasValue)
        {
            ErrorMessage = _localization.GetString(LocalizationKeys.SavingsGoalDialogErrorDatesRequired);
            return;
        }

        DateOnly start = DateOnly.FromDateTime(StartDate.Value);
        DateOnly target = DateOnly.FromDateTime(TargetDate.Value);
        if (target < start)
        {
            ErrorMessage = _localization.GetString(LocalizationKeys.SavingsGoalDialogErrorDateOrder);
            return;
        }

        Result = new SavingsGoal
        {
            Id = _existingId,
            Name = trimmedName,
            TargetAmount = targetAmount,
            PeriodType = PeriodType,
            StartDate = start,
            TargetDate = target,
            ColorHex = string.IsNullOrWhiteSpace(ColorHex) ? "#2ECC71" : ColorHex.Trim(),
            Notes = Notes?.Trim() ?? string.Empty,
            CreatedAtUtc = _existingCreatedAtUtc == default ? DateTime.UtcNow : _existingCreatedAtUtc
        };

        RequestClose?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel()
    {
        Result = null;
        RequestClose?.Invoke(false);
    }

    public static DateOnly CalculatePeriodEnd(DateOnly startDate, SavingsPeriodType periodType) => periodType switch
    {
        SavingsPeriodType.Monthly => startDate.AddMonths(1),
        SavingsPeriodType.Quarterly => startDate.AddMonths(3),
        SavingsPeriodType.Yearly => startDate.AddYears(1),
        _ => startDate.AddMonths(1)
    };
}

