using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace FinanceTracker.ViewModel;

public partial class DelayedConfirmDialogViewModel : ObservableObject
{
    private readonly string _yesLabel;

    public string Title { get; }
    public string Message { get; }
    public string NoLabel { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirm))]
    [NotifyPropertyChangedFor(nameof(ConfirmButtonLabel))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private int _remainingSeconds;

    public bool CanConfirm => RemainingSeconds <= 0;

    public string ConfirmButtonLabel => CanConfirm
        ? _yesLabel
        : $"{_yesLabel} ({RemainingSeconds}s)";

    public event Action<bool>? RequestClose;

    public DelayedConfirmDialogViewModel(
        string title,
        string message,
        int delaySeconds = 5,
        string yesLabel = "Yes",
        string noLabel = "No")
    {
        Title = title;
        Message = message;
        _yesLabel = yesLabel;
        NoLabel = noLabel;
        _remainingSeconds = Math.Max(0, delaySeconds);
    }

    public void Tick()
    {
        if (RemainingSeconds > 0)
        {
            RemainingSeconds--;
        }
    }

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm()
    {
        if (!CanConfirm)
        {
            return;
        }

        RequestClose?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(false);
}
