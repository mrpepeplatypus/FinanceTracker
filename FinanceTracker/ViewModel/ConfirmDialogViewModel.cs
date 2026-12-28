using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace FinanceTracker.ViewModel;

public partial class ConfirmDialogViewModel : ObservableObject
{
    public string Title { get; }
    public string Message { get; }

    public event Action<bool>? RequestClose;

    public ConfirmDialogViewModel(string title, string message)
    {
        Title = title;
        Message = message;
    }

    [RelayCommand]
    private void Confirm() => RequestClose?.Invoke(true);

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(false);
}

