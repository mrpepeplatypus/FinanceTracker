using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using LiveChartsCore.Drawing;
using LiveChartsCore.SkiaSharpView.WPF;

namespace FinanceTracker.View.Behaviors;

public sealed record PriceChartZoomRequest(int Delta, double AnchorRatio);

public sealed record PriceChartRangeRequest(int StartDateIndex, int EndDateIndex);

public static class PriceChartInteractionBehavior
{
    private const double DragThresholdPixels = 4.0;

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(PriceChartInteractionBehavior),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static readonly DependencyProperty ZoomAtPointCommandProperty =
        DependencyProperty.RegisterAttached(
            "ZoomAtPointCommand",
            typeof(ICommand),
            typeof(PriceChartInteractionBehavior),
            new PropertyMetadata(null));

    public static readonly DependencyProperty HoverDateIndexCommandProperty =
        DependencyProperty.RegisterAttached(
            "HoverDateIndexCommand",
            typeof(ICommand),
            typeof(PriceChartInteractionBehavior),
            new PropertyMetadata(null));

    public static readonly DependencyProperty MeasureRangeCommandProperty =
        DependencyProperty.RegisterAttached(
            "MeasureRangeCommand",
            typeof(ICommand),
            typeof(PriceChartInteractionBehavior),
            new PropertyMetadata(null));

    public static readonly DependencyProperty RangeSelectionActiveProperty =
        DependencyProperty.RegisterAttached(
            "RangeSelectionActive",
            typeof(bool),
            typeof(PriceChartInteractionBehavior),
            new PropertyMetadata(false, OnRangeVisualPropertyChanged));

    public static readonly DependencyProperty RangeSelectionPositiveProperty =
        DependencyProperty.RegisterAttached(
            "RangeSelectionPositive",
            typeof(bool),
            typeof(PriceChartInteractionBehavior),
            new PropertyMetadata(true, OnRangeVisualPropertyChanged));

    private static readonly DependencyProperty StateProperty =
        DependencyProperty.RegisterAttached(
            "State",
            typeof(InteractionState),
            typeof(PriceChartInteractionBehavior),
            new PropertyMetadata(null));

    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

    public static ICommand? GetZoomAtPointCommand(DependencyObject obj) => (ICommand?)obj.GetValue(ZoomAtPointCommandProperty);
    public static void SetZoomAtPointCommand(DependencyObject obj, ICommand? value) => obj.SetValue(ZoomAtPointCommandProperty, value);

    public static ICommand? GetHoverDateIndexCommand(DependencyObject obj) => (ICommand?)obj.GetValue(HoverDateIndexCommandProperty);
    public static void SetHoverDateIndexCommand(DependencyObject obj, ICommand? value) => obj.SetValue(HoverDateIndexCommandProperty, value);

    public static ICommand? GetMeasureRangeCommand(DependencyObject obj) => (ICommand?)obj.GetValue(MeasureRangeCommandProperty);
    public static void SetMeasureRangeCommand(DependencyObject obj, ICommand? value) => obj.SetValue(MeasureRangeCommandProperty, value);

    public static bool GetRangeSelectionActive(DependencyObject obj) => (bool)obj.GetValue(RangeSelectionActiveProperty);
    public static void SetRangeSelectionActive(DependencyObject obj, bool value) => obj.SetValue(RangeSelectionActiveProperty, value);

    public static bool GetRangeSelectionPositive(DependencyObject obj) => (bool)obj.GetValue(RangeSelectionPositiveProperty);
    public static void SetRangeSelectionPositive(DependencyObject obj, bool value) => obj.SetValue(RangeSelectionPositiveProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Panel host)
        {
            return;
        }

        Detach(host);
        if ((bool)e.NewValue)
        {
            Attach(host);
        }
    }

    private static void OnRangeVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Panel host || host.GetValue(StateProperty) is not InteractionState state)
        {
            return;
        }

        if (!GetRangeSelectionActive(host))
        {
            state.RangeOverlay.Visibility = Visibility.Collapsed;
            return;
        }

        UpdateRangeBrush(state.RangeOverlay, GetRangeSelectionPositive(host));
    }

    private static void Attach(Panel host)
    {
        var state = new InteractionState();
        host.SetValue(StateProperty, state);
        host.Children.Add(state.OverlayCanvas);

        host.PreviewMouseWheel += OnPreviewMouseWheel;
        host.PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
        host.PreviewMouseMove += OnPreviewMouseMove;
        host.PreviewMouseLeftButtonUp += OnPreviewMouseLeftButtonUp;
        host.MouseLeave += OnMouseLeave;
        host.SizeChanged += OnSizeChanged;
    }

    private static void Detach(Panel host)
    {
        host.PreviewMouseWheel -= OnPreviewMouseWheel;
        host.PreviewMouseLeftButtonDown -= OnPreviewMouseLeftButtonDown;
        host.PreviewMouseMove -= OnPreviewMouseMove;
        host.PreviewMouseLeftButtonUp -= OnPreviewMouseLeftButtonUp;
        host.MouseLeave -= OnMouseLeave;
        host.SizeChanged -= OnSizeChanged;

        if (host.GetValue(StateProperty) is InteractionState state)
        {
            host.Children.Remove(state.OverlayCanvas);
            host.ClearValue(StateProperty);
        }
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is Panel host && host.GetValue(StateProperty) is InteractionState state)
        {
            state.CrosshairLine.Visibility = Visibility.Collapsed;
            if (!state.IsDraggingRange && GetRangeSelectionActive(host))
            {
                state.RangeOverlay.Visibility = Visibility.Collapsed;
            }
        }
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not Panel host ||
            (Keyboard.Modifiers & ModifierKeys.Control) != ModifierKeys.Control)
        {
            return;
        }

        // Mark handled unconditionally so the outer ScrollViewer never shifts during Ctrl+Scroll chart zoom.
        e.Handled = true;

        CartesianChart? chart = FindChart(host);
        ICommand? zoomCmd = GetZoomAtPointCommand(host);
        if (chart is null || chart.Visibility != Visibility.Visible || zoomCmd is null)
        {
            return;
        }

        Point pos = e.GetPosition(chart);
        Rect plotRect = GetPlotRect(chart);
        double anchorRatio = plotRect.Width > 1.0
            ? Math.Clamp((pos.X - plotRect.Left) / plotRect.Width, 0.0, 1.0)
            : 0.5;

        var request = new PriceChartZoomRequest(e.Delta, anchorRatio);
        if (zoomCmd.CanExecute(request))
        {
            zoomCmd.Execute(request);
        }

        if (host.GetValue(StateProperty) is InteractionState state)
        {
            state.RangeOverlay.Visibility = Visibility.Collapsed;
            HideHover(host, state);
        }
    }

    private static void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Panel host || host.GetValue(StateProperty) is not InteractionState state)
        {
            return;
        }

        CartesianChart? chart = FindChart(host);
        if (chart is null || chart.Visibility != Visibility.Visible)
        {
            return;
        }

        Point pos = e.GetPosition(chart);
        Rect plotRect = GetPlotRect(chart);
        if (!plotRect.Contains(pos))
        {
            return;
        }

        if (!TryResolveDateIndex(chart, pos, out int dateIndex))
        {
            return;
        }

        state.IsPotentialDrag = true;
        state.IsDraggingRange = false;
        state.DragStartPoint = pos;
        state.DragStartIndex = dateIndex;
        state.LastRangeEndIndex = dateIndex;
    }

    private static void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not Panel host || host.GetValue(StateProperty) is not InteractionState state)
        {
            return;
        }

        CartesianChart? chart = FindChart(host);
        if (chart is null || chart.Visibility != Visibility.Visible)
        {
            HideHover(host, state);
            return;
        }

        Point pos = e.GetPosition(chart);
        Rect plotRect = GetPlotRect(chart);

        if (state.IsPotentialDrag && e.LeftButton == MouseButtonState.Pressed)
        {
            double clampedX = Math.Clamp(pos.X, plotRect.Left, plotRect.Right);
            double clampedY = Math.Clamp(pos.Y, plotRect.Top, plotRect.Bottom);
            Point clampedPos = new(clampedX, clampedY);

            if (!state.IsDraggingRange && Math.Abs(clampedX - state.DragStartPoint.X) >= DragThresholdPixels)
            {
                state.IsDraggingRange = true;
                host.CaptureMouse();
            }

            if (state.IsDraggingRange)
            {
                if (TryResolveDateIndex(chart, clampedPos, out int endIdx))
                {
                    if (endIdx != state.LastRangeEndIndex)
                    {
                        state.LastRangeEndIndex = endIdx;
                        ExecuteMeasureRange(host, new PriceChartRangeRequest(state.DragStartIndex, endIdx));
                    }

                    UpdateSnappedRangeOverlay(
                        state.RangeOverlay,
                        chart,
                        plotRect,
                        state.DragStartIndex,
                        endIdx,
                        state.DragStartPoint.X,
                        clampedX);
                    UpdateRangeBrush(state.RangeOverlay, GetRangeSelectionPositive(host));
                    state.RangeOverlay.Visibility = Visibility.Visible;

                    UpdateHover(host, state, chart, plotRect, endIdx, clampedX);
                }
                else
                {
                    UpdateRangeOverlayGeometry(state.RangeOverlay, state.DragStartPoint.X, clampedX, plotRect);
                    UpdateRangeBrush(state.RangeOverlay, GetRangeSelectionPositive(host));
                    state.RangeOverlay.Visibility = Visibility.Visible;
                }

                return;
            }
        }
        else if (state.IsPotentialDrag && e.LeftButton != MouseButtonState.Pressed)
        {
            CancelDragCapture(host, state);
        }

        if (!plotRect.Contains(pos) || !TryResolveDateIndex(chart, pos, out int hoveredIdx))
        {
            HideHover(host, state);
            return;
        }

        UpdateHover(host, state, chart, plotRect, hoveredIdx, pos.X);
    }

    private static void OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Panel host || host.GetValue(StateProperty) is not InteractionState state)
        {
            return;
        }

        if (!state.IsPotentialDrag)
        {
            return;
        }

        bool wasDragging = state.IsDraggingRange;
        int startIndex = state.DragStartIndex;
        Point dragStart = state.DragStartPoint;

        CancelDragCapture(host, state);

        CartesianChart? chart = FindChart(host);
        if (wasDragging && chart is not null && chart.Visibility == Visibility.Visible)
        {
            Rect plotRect = GetPlotRect(chart);
            Point pos = e.GetPosition(chart);
            double clampedX = Math.Clamp(pos.X, plotRect.Left, plotRect.Right);
            double clampedY = Math.Clamp(pos.Y, plotRect.Top, plotRect.Bottom);

            if (TryResolveDateIndex(chart, new Point(clampedX, clampedY), out int endIdx) && endIdx != startIndex)
            {
                ExecuteMeasureRange(host, new PriceChartRangeRequest(startIndex, endIdx));
                UpdateSnappedRangeOverlay(state.RangeOverlay, chart, plotRect, startIndex, endIdx, dragStart.X, clampedX);
                UpdateRangeBrush(state.RangeOverlay, GetRangeSelectionPositive(host));
                state.RangeOverlay.Visibility = Visibility.Visible;
            }
            else
            {
                state.RangeOverlay.Visibility = Visibility.Collapsed;
                ExecuteMeasureRange(host, null);
            }

            e.Handled = true;
            return;
        }

        // A plain click (without dragging) dismisses any pinned measurement box while allowing '+' marker clicks through.
        if (GetRangeSelectionActive(host))
        {
            state.RangeOverlay.Visibility = Visibility.Collapsed;
            ExecuteMeasureRange(host, null);
        }
    }

    private static void OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is not Panel host || host.GetValue(StateProperty) is not InteractionState state)
        {
            return;
        }

        if (!state.IsDraggingRange)
        {
            HideHover(host, state);
        }
    }

    private static void CancelDragCapture(Panel host, InteractionState state)
    {
        state.IsPotentialDrag = false;
        state.IsDraggingRange = false;
        if (ReferenceEquals(Mouse.Captured, host))
        {
            host.ReleaseMouseCapture();
        }
    }

    private static void UpdateHover(
        Panel host,
        InteractionState state,
        CartesianChart chart,
        Rect plotRect,
        int dateIndex,
        double fallbackX)
    {
        double lineX = TryResolveDipXForDateIndex(chart, dateIndex, plotRect, out double snappedX)
            ? snappedX
            : Math.Clamp(fallbackX, plotRect.Left, plotRect.Right);

        state.CrosshairLine.X1 = lineX;
        state.CrosshairLine.X2 = lineX;
        state.CrosshairLine.Y1 = plotRect.Top;
        state.CrosshairLine.Y2 = plotRect.Bottom;
        state.CrosshairLine.Visibility = Visibility.Visible;

        if (state.LastHoveredIndex != dateIndex)
        {
            state.LastHoveredIndex = dateIndex;
            ICommand? hoverCmd = GetHoverDateIndexCommand(host);
            if (hoverCmd is not null && hoverCmd.CanExecute(dateIndex))
            {
                hoverCmd.Execute(dateIndex);
            }
        }
    }

    private static void HideHover(Panel host, InteractionState state)
    {
        state.CrosshairLine.Visibility = Visibility.Collapsed;
        if (state.LastHoveredIndex is not null)
        {
            state.LastHoveredIndex = null;
            ICommand? hoverCmd = GetHoverDateIndexCommand(host);
            if (hoverCmd is not null && hoverCmd.CanExecute(null))
            {
                hoverCmd.Execute(null);
            }
        }
    }

    private static void ExecuteMeasureRange(Panel host, PriceChartRangeRequest? request)
    {
        ICommand? cmd = GetMeasureRangeCommand(host);
        if (cmd is not null && cmd.CanExecute(request))
        {
            cmd.Execute(request);
        }
    }

    private static void UpdateSnappedRangeOverlay(
        Border overlay,
        CartesianChart chart,
        Rect plotRect,
        int startIndex,
        int endIndex,
        double fallbackStartX,
        double fallbackEndX)
    {
        if (startIndex != endIndex &&
            TryResolveDipXForDateIndex(chart, startIndex, plotRect, out double snappedStartX) &&
            TryResolveDipXForDateIndex(chart, endIndex, plotRect, out double snappedEndX))
        {
            UpdateRangeOverlayGeometry(overlay, snappedStartX, snappedEndX, plotRect);
            return;
        }

        UpdateRangeOverlayGeometry(overlay, fallbackStartX, fallbackEndX, plotRect);
    }

    private static void UpdateRangeOverlayGeometry(Border overlay, double x1, double x2, Rect plotRect)
    {
        double left = Math.Clamp(Math.Min(x1, x2), plotRect.Left, plotRect.Right);
        double right = Math.Clamp(Math.Max(x1, x2), plotRect.Left, plotRect.Right);
        Canvas.SetLeft(overlay, left);
        Canvas.SetTop(overlay, plotRect.Top);
        overlay.Width = Math.Max(2.0, right - left);
        overlay.Height = Math.Max(2.0, plotRect.Height);
    }

    private static void UpdateRangeBrush(Border overlay, bool isPositive)
    {
        if (isPositive)
        {
            overlay.Background = PositiveFillBrush;
            overlay.BorderBrush = PositiveBorderBrush;
        }
        else
        {
            overlay.Background = NegativeFillBrush;
            overlay.BorderBrush = NegativeBorderBrush;
        }
    }

    private static bool TryResolveDateIndex(CartesianChart chart, Point dipPos, out int dateIndex)
    {
        dateIndex = 0;
        try
        {
            (double scaleX, double scaleY) = GetSurfaceScale(chart);
            LvcPointD data = chart.ScalePixelsToData(new LvcPointD(dipPos.X * scaleX, dipPos.Y * scaleY));
            if (double.IsNaN(data.X) || double.IsInfinity(data.X))
            {
                return false;
            }

            dateIndex = (int)Math.Round(data.X);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryResolveDipXForDateIndex(
        CartesianChart chart,
        int dateIndex,
        Rect plotRect,
        out double dipX)
    {
        dipX = plotRect.Left;
        try
        {
            (double scaleX, _) = GetSurfaceScale(chart);
            LvcPointD px = chart.ScaleDataToPixels(new LvcPointD(dateIndex, 0));
            if (double.IsNaN(px.X) || double.IsInfinity(px.X))
            {
                return false;
            }

            dipX = Math.Clamp(px.X / scaleX, plotRect.Left, plotRect.Right);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static (double ScaleX, double ScaleY) GetSurfaceScale(CartesianChart chart)
    {
        double width = chart.ActualWidth;
        double height = chart.ActualHeight;
        if (width <= 1.0 || height <= 1.0)
        {
            return (1.0, 1.0);
        }

        try
        {
            LvcSize controlSize = chart.CoreChart.ControlSize;
            if (controlSize.Width > 1f && controlSize.Height > 1f)
            {
                double sx = controlSize.Width / width;
                double sy = controlSize.Height / height;
                if (sx is > 0.25 and < 8.0 && sy is > 0.25 and < 8.0)
                {
                    return (sx, sy);
                }
            }
        }
        catch
        {
            // Keep 1:1 scale before the chart's first render pass initializes CoreChart.
        }

        return (1.0, 1.0);
    }

    private static Rect GetPlotRect(CartesianChart chart)
    {
        double width = Math.Max(1.0, chart.ActualWidth);
        double height = Math.Max(1.0, chart.ActualHeight);

        try
        {
            LvcPoint loc = chart.CoreChart.DrawMarginLocation;
            LvcSize size = chart.CoreChart.DrawMarginSize;
            if (size.Width > 10f && size.Height > 10f)
            {
                (double scaleX, double scaleY) = GetSurfaceScale(chart);
                double x = Math.Clamp(loc.X / scaleX, 0.0, width);
                double y = Math.Clamp(loc.Y / scaleY, 0.0, height);
                double w = Math.Clamp(size.Width / scaleX, 1.0, width - x);
                double h = Math.Clamp(size.Height / scaleY, 1.0, height - y);
                return new Rect(x, y, w, h);
            }
        }
        catch
        {
            // Fall back to full chart bounds before the first measure pass completes.
        }

        return new Rect(0, 0, width, height);
    }

    private static CartesianChart? FindChart(Panel host)
    {
        foreach (UIElement child in host.Children)
        {
            if (child is CartesianChart chart)
            {
                return chart;
            }
        }

        return null;
    }

    private static readonly SolidColorBrush PositiveFillBrush = CreateFrozenBrush(Color.FromArgb(44, 76, 175, 80));
    private static readonly SolidColorBrush PositiveBorderBrush = CreateFrozenBrush(Color.FromArgb(185, 81, 205, 89));
    private static readonly SolidColorBrush NegativeFillBrush = CreateFrozenBrush(Color.FromArgb(44, 239, 83, 80));
    private static readonly SolidColorBrush NegativeBorderBrush = CreateFrozenBrush(Color.FromArgb(185, 239, 83, 80));
    private static readonly SolidColorBrush CrosshairBrush = CreateFrozenBrush(Color.FromArgb(135, 190, 190, 190));

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private sealed class InteractionState
    {
        public InteractionState()
        {
            RangeOverlay = new Border
            {
                BorderThickness = new Thickness(1, 0, 1, 0),
                Background = PositiveFillBrush,
                BorderBrush = PositiveBorderBrush,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };

            CrosshairLine = new Line
            {
                Stroke = CrosshairBrush,
                StrokeThickness = 1,
                StrokeDashArray = new DoubleCollection { 3, 3 },
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };

            OverlayCanvas = new Canvas
            {
                IsHitTestVisible = false,
                ClipToBounds = true
            };
            Panel.SetZIndex(OverlayCanvas, 50);
            OverlayCanvas.Children.Add(RangeOverlay);
            OverlayCanvas.Children.Add(CrosshairLine);
        }

        public Canvas OverlayCanvas { get; }
        public Border RangeOverlay { get; }
        public Line CrosshairLine { get; }
        public bool IsPotentialDrag { get; set; }
        public bool IsDraggingRange { get; set; }
        public Point DragStartPoint { get; set; }
        public int DragStartIndex { get; set; }
        public int LastRangeEndIndex { get; set; }
        public int? LastHoveredIndex { get; set; }
    }
}
