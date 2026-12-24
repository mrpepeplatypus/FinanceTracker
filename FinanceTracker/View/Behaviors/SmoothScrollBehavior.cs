using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace FinanceTracker.View.Behaviors;

public static class SmoothScrollBehavior
{
    private const double ScrollFactor = 0.6;
    private const double SmoothingSpeed = 14.0;
    private const double StopThreshold = 0.5;

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(SmoothScrollBehavior),
            new PropertyMetadata(false, OnIsEnabledChanged));

    private static readonly DependencyProperty StateProperty =
        DependencyProperty.RegisterAttached(
            "State",
            typeof(SmoothScrollState),
            typeof(SmoothScrollBehavior),
            new PropertyMetadata(null));

    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer scrollViewer)
        {
            return;
        }

        if ((bool)e.NewValue)
        {
            var state = new SmoothScrollState(scrollViewer);
            scrollViewer.SetValue(StateProperty, state);
            scrollViewer.PreviewMouseWheel += OnPreviewMouseWheel;
            scrollViewer.ScrollChanged += OnScrollChanged;
            scrollViewer.Unloaded += OnUnloaded;
        }
        else
        {
            scrollViewer.PreviewMouseWheel -= OnPreviewMouseWheel;
            scrollViewer.ScrollChanged -= OnScrollChanged;
            scrollViewer.Unloaded -= OnUnloaded;

            if (scrollViewer.GetValue(StateProperty) is SmoothScrollState state)
            {
                state.Stop();
                scrollViewer.ClearValue(StateProperty);
            }
        }
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled ||
            sender is not ScrollViewer scrollViewer ||
            scrollViewer.ScrollableHeight <= 0 ||
            scrollViewer.GetValue(StateProperty) is not SmoothScrollState state)
        {
            return;
        }

        // Let nested scrollable controls (e.g. DataGrid, ComboBox dropdowns, inner ScrollViewers) scroll first.
        if (HasNestedScrollableRegion(e.OriginalSource as DependencyObject, scrollViewer, e.Delta))
        {
            return;
        }

        if (!state.IsAnimating)
        {
            state.CurrentOffset = scrollViewer.VerticalOffset;
            state.TargetOffset = scrollViewer.VerticalOffset;
        }

        double nextTarget = state.TargetOffset - (e.Delta * ScrollFactor);
        state.TargetOffset = Math.Clamp(nextTarget, 0, scrollViewer.ScrollableHeight);
        state.Start();
        e.Handled = true;
    }

    private static bool HasNestedScrollableRegion(DependencyObject? source, ScrollViewer outer, int wheelDelta)
    {
        var current = source;
        while (current is not null && !ReferenceEquals(current, outer))
        {
            if (current is ComboBox { IsDropDownOpen: true })
            {
                return true;
            }

            if (current is ScrollViewer inner && inner.ScrollableHeight > 0)
            {
                bool canScrollUp = wheelDelta > 0 && inner.VerticalOffset > 0;
                bool canScrollDown = wheelDelta < 0 && inner.VerticalOffset < inner.ScrollableHeight;
                if (canScrollUp || canScrollDown)
                {
                    return true;
                }
            }

            current = GetParentObject(current);
        }

        return false;
    }

    private static DependencyObject? GetParentObject(DependencyObject element)
    {
        // ContentElements (e.g. Run) are not Visuals and throw in VisualTreeHelper.GetParent.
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

    private static void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (sender is not ScrollViewer scrollViewer ||
            scrollViewer.GetValue(StateProperty) is not SmoothScrollState state ||
            state.IsInternalScroll)
        {
            return;
        }

        if (e.VerticalChange != 0 || e.ExtentHeightChange != 0)
        {
            state.Stop();
            state.CurrentOffset = scrollViewer.VerticalOffset;
            state.TargetOffset = scrollViewer.VerticalOffset;
        }
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is ScrollViewer scrollViewer &&
            scrollViewer.GetValue(StateProperty) is SmoothScrollState state)
        {
            state.Stop();
        }
    }

    private sealed class SmoothScrollState
    {
        private readonly ScrollViewer _scrollViewer;
        private TimeSpan _lastRenderTime;

        public SmoothScrollState(ScrollViewer scrollViewer)
        {
            _scrollViewer = scrollViewer;
        }

        public double TargetOffset { get; set; }
        public double CurrentOffset { get; set; }
        public bool IsAnimating { get; private set; }
        public bool IsInternalScroll { get; private set; }

        public void Start()
        {
            if (IsAnimating)
            {
                return;
            }

            IsAnimating = true;
            _lastRenderTime = TimeSpan.Zero;
            CompositionTarget.Rendering += OnRendering;
        }

        public void Stop()
        {
            if (!IsAnimating)
            {
                return;
            }

            IsAnimating = false;
            CompositionTarget.Rendering -= OnRendering;
        }

        private void OnRendering(object? sender, EventArgs e)
        {
            if (e is not RenderingEventArgs renderingArgs)
            {
                return;
            }

            double dt;
            if (_lastRenderTime == TimeSpan.Zero)
            {
                _lastRenderTime = renderingArgs.RenderingTime;
                dt = 1.0 / 60.0;
            }
            else
            {
                dt = (renderingArgs.RenderingTime - _lastRenderTime).TotalSeconds;
                _lastRenderTime = renderingArgs.RenderingTime;
                if (dt <= 0)
                {
                    return;
                }

                dt = Math.Min(dt, 0.05);
            }

            TargetOffset = Math.Clamp(TargetOffset, 0, _scrollViewer.ScrollableHeight);
            double diff = TargetOffset - CurrentOffset;

            if (Math.Abs(diff) < StopThreshold)
            {
                ApplyOffset(TargetOffset);
                Stop();
                return;
            }

            double factor = 1.0 - Math.Exp(-SmoothingSpeed * dt);
            ApplyOffset(CurrentOffset + (diff * factor));
        }

        private void ApplyOffset(double offset)
        {
            CurrentOffset = offset;
            IsInternalScroll = true;
            try
            {
                _scrollViewer.ScrollToVerticalOffset(offset);
            }
            finally
            {
                IsInternalScroll = false;
            }
        }
    }
}
