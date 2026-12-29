using CommunityToolkit.Mvvm.ComponentModel;

namespace FinanceTracker.Model;

public partial class CashFlowEntryModel : ObservableObject
{
    private readonly Stack<(decimal Value, DateTime? LastEdited)> _history = new();

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private decimal _value;

    [ObservableProperty]
    private decimal _sharePercent;

    [ObservableProperty]
    private string _amountToAdd = string.Empty;

    [ObservableProperty]
    private DateTime? _lastEdited;

    [ObservableProperty]
    private string _colorHex = "#2ECC71";

    [ObservableProperty]
    private string? _iconKey;

    public bool CanUndo => _history.Count > 0;

    public CashFlowEntryModel()
    {
    }

    public CashFlowEntryModel(string name, decimal value, DateTime? lastEdited, string colorHex)
    {
        _name = name;
        _value = value;
        _lastEdited = lastEdited;
        _colorHex = colorHex;
    }

    public void AddValue(decimal amount)
    {
        if (amount <= 0m)
        {
            return;
        }

        _history.Push((Value, LastEdited));
        Value += amount;
        LastEdited = DateTime.Now;
        AmountToAdd = string.Empty;
        OnPropertyChanged(nameof(CanUndo));
    }

    public bool Undo()
    {
        if (_history.Count == 0)
        {
            return false;
        }

        var (previousValue, previousLastEdited) = _history.Pop();
        Value = previousValue;
        LastEdited = previousLastEdited;
        OnPropertyChanged(nameof(CanUndo));
        return true;
    }
}

