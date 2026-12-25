using System.Windows;
using System.Windows.Controls.Primitives;

namespace FinanceTracker.View.Behaviors;

public static class ResponsiveGridBehavior
{
    public static readonly DependencyProperty MinColumnWidthProperty =
        DependencyProperty.RegisterAttached(
            "MinColumnWidth",
            typeof(double),
            typeof(ResponsiveGridBehavior),
            new PropertyMetadata(0.0, OnLayoutSettingChanged));

    public static readonly DependencyProperty MaxColumnsProperty =
        DependencyProperty.RegisterAttached(
            "MaxColumns",
            typeof(int),
            typeof(ResponsiveGridBehavior),
            new PropertyMetadata(4, OnLayoutSettingChanged));

    public static double GetMinColumnWidth(DependencyObject obj) => (double)obj.GetValue(MinColumnWidthProperty);

    public static void SetMinColumnWidth(DependencyObject obj, double value) => obj.SetValue(MinColumnWidthProperty, value);

    public static int GetMaxColumns(DependencyObject obj) => (int)obj.GetValue(MaxColumnsProperty);

    public static void SetMaxColumns(DependencyObject obj, int value) => obj.SetValue(MaxColumnsProperty, value);

    private static void OnLayoutSettingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UniformGrid grid)
        {
            return;
        }

        grid.Loaded -= OnGridLoadedOrResized;
        grid.SizeChanged -= OnGridLoadedOrResized;

        if (GetMinColumnWidth(grid) > 0)
        {
            grid.Loaded += OnGridLoadedOrResized;
            grid.SizeChanged += OnGridLoadedOrResized;
            UpdateColumns(grid);
        }
    }

    private static void OnGridLoadedOrResized(object sender, RoutedEventArgs e)
    {
        if (sender is UniformGrid grid)
        {
            UpdateColumns(grid);
        }
    }

    private static void UpdateColumns(UniformGrid grid)
    {
        double minWidth = GetMinColumnWidth(grid);
        if (minWidth <= 0 || grid.ActualWidth <= 0)
        {
            return;
        }

        int maxColumns = Math.Max(1, GetMaxColumns(grid));
        int rawColumns = Math.Max(1, (int)(grid.ActualWidth / minWidth));

        // Snap 4-card grids to 4/2/1 columns to avoid an unbalanced 3+1 row.
        int targetColumns = maxColumns == 4
            ? rawColumns >= 4 ? 4 : rawColumns >= 2 ? 2 : 1
            : Math.Clamp(rawColumns, 1, maxColumns);

        if (grid.Columns != targetColumns)
        {
            grid.Columns = targetColumns;
        }
    }
}

