using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FinanceTracker.Model;

namespace FinanceTracker.View.Controls;

public partial class CategoryAutoCompleteBox : UserControl
{
    private const double PopupWheelScrollFactor = 0.45;
    private const double OuterScrollDismissThreshold = 0.5;

    private bool _isSyncingText;
    private Window? _subscribedWindow;
    private ScrollViewer? _subscribedScrollViewer;

    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(
            nameof(Text),
            typeof(string),
            typeof(CategoryAutoCompleteBox),
            new FrameworkPropertyMetadata(
                string.Empty,
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                OnTextPropertyChanged));

    public static readonly DependencyProperty IconKeyProperty =
        DependencyProperty.Register(
            nameof(IconKey),
            typeof(string),
            typeof(CategoryAutoCompleteBox),
            new PropertyMetadata(null));

    public static readonly DependencyProperty EntryItemProperty =
        DependencyProperty.Register(
            nameof(EntryItem),
            typeof(object),
            typeof(CategoryAutoCompleteBox),
            new PropertyMetadata(null));

    public static readonly DependencyProperty EnableSuggestionsProperty =
        DependencyProperty.Register(
            nameof(EnableSuggestions),
            typeof(bool),
            typeof(CategoryAutoCompleteBox),
            new PropertyMetadata(false));

    public static readonly DependencyProperty SuggestionsProperty =
        DependencyProperty.Register(
            nameof(Suggestions),
            typeof(IEnumerable),
            typeof(CategoryAutoCompleteBox),
            new PropertyMetadata(null));

    public static readonly DependencyProperty SelectedSuggestionProperty =
        DependencyProperty.Register(
            nameof(SelectedSuggestion),
            typeof(object),
            typeof(CategoryAutoCompleteBox),
            new PropertyMetadata(null, OnSelectedSuggestionChanged));

    public static readonly DependencyProperty IsDropDownOpenProperty =
        DependencyProperty.Register(
            nameof(IsDropDownOpen),
            typeof(bool),
            typeof(CategoryAutoCompleteBox),
            new PropertyMetadata(false, OnIsDropDownOpenChanged));

    public static readonly DependencyProperty QueryChangedCommandProperty =
        DependencyProperty.Register(
            nameof(QueryChangedCommand),
            typeof(ICommand),
            typeof(CategoryAutoCompleteBox),
            new PropertyMetadata(null));

    public static readonly DependencyProperty MoveSelectionCommandProperty =
        DependencyProperty.Register(
            nameof(MoveSelectionCommand),
            typeof(ICommand),
            typeof(CategoryAutoCompleteBox),
            new PropertyMetadata(null));

    public static readonly DependencyProperty SelectSuggestionCommandProperty =
        DependencyProperty.Register(
            nameof(SelectSuggestionCommand),
            typeof(ICommand),
            typeof(CategoryAutoCompleteBox),
            new PropertyMetadata(null));

    public static readonly DependencyProperty CloseSuggestionsCommandProperty =
        DependencyProperty.Register(
            nameof(CloseSuggestionsCommand),
            typeof(ICommand),
            typeof(CategoryAutoCompleteBox),
            new PropertyMetadata(null));

    public static readonly DependencyProperty CommitCommandProperty =
        DependencyProperty.Register(
            nameof(CommitCommand),
            typeof(ICommand),
            typeof(CategoryAutoCompleteBox),
            new PropertyMetadata(null));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string? IconKey
    {
        get => (string?)GetValue(IconKeyProperty);
        set => SetValue(IconKeyProperty, value);
    }

    public object? EntryItem
    {
        get => GetValue(EntryItemProperty);
        set => SetValue(EntryItemProperty, value);
    }

    public bool EnableSuggestions
    {
        get => (bool)GetValue(EnableSuggestionsProperty);
        set => SetValue(EnableSuggestionsProperty, value);
    }

    public IEnumerable? Suggestions
    {
        get => (IEnumerable?)GetValue(SuggestionsProperty);
        set => SetValue(SuggestionsProperty, value);
    }

    public object? SelectedSuggestion
    {
        get => GetValue(SelectedSuggestionProperty);
        set => SetValue(SelectedSuggestionProperty, value);
    }

    public bool IsDropDownOpen
    {
        get => (bool)GetValue(IsDropDownOpenProperty);
        set => SetValue(IsDropDownOpenProperty, value);
    }

    public ICommand? QueryChangedCommand
    {
        get => (ICommand?)GetValue(QueryChangedCommandProperty);
        set => SetValue(QueryChangedCommandProperty, value);
    }

    public ICommand? MoveSelectionCommand
    {
        get => (ICommand?)GetValue(MoveSelectionCommandProperty);
        set => SetValue(MoveSelectionCommandProperty, value);
    }

    public ICommand? SelectSuggestionCommand
    {
        get => (ICommand?)GetValue(SelectSuggestionCommandProperty);
        set => SetValue(SelectSuggestionCommandProperty, value);
    }

    public ICommand? CloseSuggestionsCommand
    {
        get => (ICommand?)GetValue(CloseSuggestionsCommandProperty);
        set => SetValue(CloseSuggestionsCommandProperty, value);
    }

    public ICommand? CommitCommand
    {
        get => (ICommand?)GetValue(CommitCommandProperty);
        set => SetValue(CommitCommandProperty, value);
    }

    public CategoryAutoCompleteBox()
    {
        InitializeComponent();
    }

    private static void OnTextPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not CategoryAutoCompleteBox control || control._isSyncingText)
        {
            return;
        }

        string nextText = e.NewValue as string ?? string.Empty;
        if (string.Equals(control.PART_TextBox.Text, nextText, StringComparison.Ordinal))
        {
            return;
        }

        control._isSyncingText = true;
        try
        {
            control.PART_TextBox.Text = nextText;
            if (control.PART_TextBox.IsKeyboardFocused)
            {
                control.PART_TextBox.CaretIndex = nextText.Length;
            }
        }
        finally
        {
            control._isSyncingText = false;
        }
    }

    private static void OnSelectedSuggestionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CategoryAutoCompleteBox control && e.NewValue is not null)
        {
            control.PART_SuggestionsList.ScrollIntoView(e.NewValue);
        }
    }

    private static void OnIsDropDownOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not CategoryAutoCompleteBox control)
        {
            return;
        }

        if (e.NewValue is true)
        {
            control.ResetPopupScrollOffset();
            control.AttachDismissListeners();
        }
        else
        {
            control.DetachDismissListeners();
        }
    }

    private void OnRootBorderMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!PART_TextBox.IsKeyboardFocused)
        {
            PART_TextBox.Focus();
            PART_TextBox.CaretIndex = PART_TextBox.Text.Length;
        }
    }

    private void OnTextBoxTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isSyncingText)
        {
            return;
        }

        string currentText = PART_TextBox.Text;
        _isSyncingText = true;
        try
        {
            SetCurrentValue(TextProperty, currentText);
        }
        finally
        {
            _isSyncingText = false;
        }

        if (EnableSuggestions && (PART_TextBox.IsKeyboardFocused || IsKeyboardFocusWithin) && EntryItem is CashFlowEntryModel entry)
        {
            ExecuteCommand(QueryChangedCommand, new CategorySuggestionQuery(entry, currentText));
            ResetPopupScrollOffset();
        }
    }

    private void OnTextBoxPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (EnableSuggestions && EntryItem is CashFlowEntryModel entry)
        {
            if (e.Key == Key.Down)
            {
                ExecuteCommand(MoveSelectionCommand, new CategorySuggestionNavigation(entry, PART_TextBox.Text, 1));
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Up && IsDropDownOpen)
            {
                ExecuteCommand(MoveSelectionCommand, new CategorySuggestionNavigation(entry, PART_TextBox.Text, -1));
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape && IsDropDownOpen)
            {
                ExecuteCommand(CloseSuggestionsCommand, null);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Tab && IsDropDownOpen && SelectedSuggestion is CategorySuggestion tabSuggestion)
            {
                ExecuteCommand(SelectSuggestionCommand, new CategorySuggestionSelection(entry, tabSuggestion));
                return;
            }
        }

        if (e.Key == Key.Enter)
        {
            if (EnableSuggestions &&
                IsDropDownOpen &&
                EntryItem is CashFlowEntryModel activeEntry &&
                SelectedSuggestion is CategorySuggestion selected)
            {
                ExecuteCommand(SelectSuggestionCommand, new CategorySuggestionSelection(activeEntry, selected));
                e.Handled = true;
                return;
            }

            if (IsDropDownOpen)
            {
                ExecuteCommand(CloseSuggestionsCommand, null);
            }

            ExecuteCommand(CommitCommand, null);
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    private void OnTextBoxLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is DependencyObject newFocus &&
            (IsDescendantOf(newFocus, RootBorder) || IsDescendantOf(newFocus, DropDownBorder)))
        {
            return;
        }

        if (IsDropDownOpen)
        {
            ExecuteCommand(CloseSuggestionsCommand, null);
        }

        ExecuteCommand(CommitCommand, null);
    }

    private void OnSuggestionItemMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBoxItem { DataContext: CategorySuggestion suggestion })
        {
            return;
        }

        ExecuteCommand(SelectSuggestionCommand, new CategorySuggestionSelection(EntryItem as CashFlowEntryModel, suggestion));
        e.Handled = true;
    }

    private void OnDropDownPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var scrollViewer = GetPopupScrollViewer();
        if (scrollViewer is not null && scrollViewer.ScrollableHeight > 0)
        {
            double nextOffset = Math.Clamp(
                scrollViewer.VerticalOffset - (e.Delta * PopupWheelScrollFactor),
                0,
                scrollViewer.ScrollableHeight);
            scrollViewer.ScrollToVerticalOffset(nextOffset);
        }

        e.Handled = true;
    }

    private void OnPopupClosed(object? sender, EventArgs e)
    {
        if (IsDropDownOpen)
        {
            ExecuteCommand(CloseSuggestionsCommand, null);
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        DetachDismissListeners();
    }

    private void AttachDismissListeners()
    {
        DetachDismissListeners();

        var window = Window.GetWindow(this);
        if (window is not null)
        {
            _subscribedWindow = window;
            window.PreviewMouseDown += OnWindowPreviewMouseDown;
            window.Deactivated += OnDismissTriggered;
            window.LocationChanged += OnDismissTriggered;
            window.SizeChanged += OnDismissTriggered;
        }

        var scrollViewer = FindAncestor<ScrollViewer>(this);
        if (scrollViewer is not null)
        {
            _subscribedScrollViewer = scrollViewer;
            scrollViewer.ScrollChanged += OnAncestorScrollChanged;
        }
    }

    private void DetachDismissListeners()
    {
        if (_subscribedWindow is not null)
        {
            _subscribedWindow.PreviewMouseDown -= OnWindowPreviewMouseDown;
            _subscribedWindow.Deactivated -= OnDismissTriggered;
            _subscribedWindow.LocationChanged -= OnDismissTriggered;
            _subscribedWindow.SizeChanged -= OnDismissTriggered;
            _subscribedWindow = null;
        }

        if (_subscribedScrollViewer is not null)
        {
            _subscribedScrollViewer.ScrollChanged -= OnAncestorScrollChanged;
            _subscribedScrollViewer = null;
        }
    }

    private void OnWindowPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsDropDownOpen)
        {
            return;
        }

        if (RootBorder.IsMouseOver || DropDownBorder.IsMouseOver)
        {
            return;
        }

        if (e.OriginalSource is DependencyObject source &&
            (IsDescendantOf(source, RootBorder) || IsDescendantOf(source, DropDownBorder)))
        {
            return;
        }

        ExecuteCommand(CloseSuggestionsCommand, null);
    }

    private void OnDismissTriggered(object? sender, EventArgs e)
    {
        if (IsDropDownOpen)
        {
            ExecuteCommand(CloseSuggestionsCommand, null);
        }
    }

    private void OnAncestorScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        // ScrollChanged bubbles up the logical tree from nested ScrollViewers inside the Popup and TextBox.
        if (!IsDropDownOpen || !ReferenceEquals(e.OriginalSource, _subscribedScrollViewer))
        {
            return;
        }

        if (Math.Abs(e.VerticalChange) > OuterScrollDismissThreshold ||
            Math.Abs(e.HorizontalChange) > OuterScrollDismissThreshold)
        {
            ExecuteCommand(CloseSuggestionsCommand, null);
        }
    }

    private ScrollViewer? GetPopupScrollViewer() =>
        PART_SuggestionsList.Template?.FindName("PART_PopupScrollViewer", PART_SuggestionsList) as ScrollViewer
        ?? FindVisualChild<ScrollViewer>(PART_SuggestionsList);

    private void ResetPopupScrollOffset()
    {
        GetPopupScrollViewer()?.ScrollToVerticalOffset(0);
    }

    private static void ExecuteCommand(ICommand? command, object? parameter)
    {
        if (command?.CanExecute(parameter) == true)
        {
            command.Execute(parameter);
        }
    }

    private static bool IsDescendantOf(DependencyObject element, DependencyObject ancestor)
    {
        var current = element;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            current = GetParentObject(current);
        }

        return false;
    }

    private static DependencyObject? GetParentObject(DependencyObject element)
    {
        if (element is Visual or Visual3D)
        {
            return VisualTreeHelper.GetParent(element) ?? LogicalTreeHelper.GetParent(element);
        }

        if (element is FrameworkContentElement contentElement)
        {
            return contentElement.Parent ?? LogicalTreeHelper.GetParent(contentElement);
        }

        return LogicalTreeHelper.GetParent(element);
    }

    private static T? FindAncestor<T>(DependencyObject element) where T : DependencyObject
    {
        var current = GetParentObject(element);
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = GetParentObject(current);
        }

        return null;
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
            {
                return match;
            }

            var nested = FindVisualChild<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }
}
