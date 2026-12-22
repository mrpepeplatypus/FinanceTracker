using System.Windows;

namespace FinanceTracker.View.Dialogs;

public partial class ConfirmDialogWindow : Window
{
    public ConfirmDialogWindow(string title, string message)
    {
        InitializeComponent();
        Title = title;
        HeaderTitleText.Text = title;
        MessageText.Text = message;
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}

