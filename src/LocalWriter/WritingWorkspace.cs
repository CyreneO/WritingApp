using System.Windows;
using System.Windows.Controls;

namespace LocalWriter;

// The last child is the work area. The preceding children are navigation panes.
public sealed class WritingWorkspace : Panel
{
    private const double Gap = 12;
    private const double ComfortableWorkWidth = 360;

    public static readonly DependencyProperty NavigationWidthProperty = DependencyProperty.RegisterAttached(
        "NavigationWidth", typeof(double), typeof(WritingWorkspace),
        new FrameworkPropertyMetadata(180d, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static readonly DependencyProperty CompactHeightProperty = DependencyProperty.RegisterAttached(
        "CompactHeight", typeof(double), typeof(WritingWorkspace),
        new FrameworkPropertyMetadata(176d, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static readonly DependencyProperty FitNavigationHeightProperty = DependencyProperty.RegisterAttached(
        "FitNavigationHeight", typeof(bool), typeof(WritingWorkspace),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static readonly DependencyProperty WorkHeightProperty = DependencyProperty.Register(
        nameof(WorkHeight), typeof(double), typeof(WritingWorkspace),
        new FrameworkPropertyMetadata(375d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static void SetNavigationWidth(UIElement element, double value) => element.SetValue(NavigationWidthProperty, value);
    public static double GetNavigationWidth(UIElement element) => (double)element.GetValue(NavigationWidthProperty);
    public static void SetCompactHeight(UIElement element, double value) => element.SetValue(CompactHeightProperty, value);
    public static double GetCompactHeight(UIElement element) => (double)element.GetValue(CompactHeightProperty);
    public static void SetFitNavigationHeight(UIElement element, bool value) => element.SetValue(FitNavigationHeightProperty, value);
    public static bool GetFitNavigationHeight(UIElement element) => (bool)element.GetValue(FitNavigationHeightProperty);

    public double WorkHeight { get => (double)GetValue(WorkHeightProperty); set => SetValue(WorkHeightProperty, value); }

    private double[] _navigationHeights = [];

    protected override Size MeasureOverride(Size availableSize)
    {
        var (initial, _) = Layout(availableSize, []);
        _navigationHeights = new double[Math.Max(0, initial.Length - 1)];
        for (int i = 0; i < _navigationHeights.Length; i++)
        {
            var pane = InternalChildren[i];
            if (!GetFitNavigationHeight(pane))
                continue;
            pane.Measure(new Size(initial[i].Width, double.PositiveInfinity));
            _navigationHeights[i] = pane.DesiredSize.Height;
        }
        var (slots, size) = Layout(availableSize, _navigationHeights);
        for (int i = 0; i < slots.Length; i++)
            InternalChildren[i].Measure(slots[i].Size);
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (slots, _) = Layout(finalSize, _navigationHeights);
        for (int i = 0; i < slots.Length; i++)
            InternalChildren[i].Arrange(slots[i]);
        return finalSize;
    }

    private (Rect[] Slots, Size Size) Layout(Size available, double[] heights)
    {
        var slots = new Rect[InternalChildren.Count];
        int navigationCount = slots.Length - 1;
        if (navigationCount < 0)
            return (slots, default);

        double navigationWidth = 0;
        for (int i = 0; i < navigationCount; i++)
            navigationWidth += GetNavigationWidth(InternalChildren[i]) + Gap;
        double width = double.IsFinite(available.Width) ? available.Width : navigationWidth + ComfortableWorkWidth;
        double workHeight = double.IsFinite(available.Height) ? Math.Max(WorkHeight, available.Height) : WorkHeight;

        if (width >= navigationWidth + ComfortableWorkWidth)
        {
            if (heights.Length != 0)
                workHeight = Math.Max(workHeight, heights.Max());
            double x = 0;
            for (int i = 0; i < navigationCount; i++)
            {
                double paneWidth = GetNavigationWidth(InternalChildren[i]);
                slots[i] = new Rect(x, 0, paneWidth, workHeight);
                x += paneWidth + Gap;
            }
            slots[^1] = new Rect(x, 0, width - x, workHeight);
            return (slots, new Size(width, workHeight));
        }

        // In a narrow window, keep the navigation above the editor. Where the
        // navigation still fits in one row, its width is shared proportionally.
        double top = 0;
        bool oneRow = width >= navigationWidth - Gap;
        double left = 0;
        double rowHeight = 0;
        for (int i = 0; i < navigationCount; i++)
        {
            var pane = InternalChildren[i];
            double height = GetCompactHeight(pane);
            if (i < heights.Length)
                height = Math.Max(height, heights[i]);
            double paneWidth = oneRow
                ? GetNavigationWidth(pane) * (width - (navigationCount - 1) * Gap) / (navigationWidth - navigationCount * Gap)
                : width;
            slots[i] = new Rect(left, top, paneWidth, height);
            if (oneRow)
            {
                left += paneWidth + Gap;
                rowHeight = Math.Max(rowHeight, height);
            }
            else
                top += height + Gap;
        }
        if (oneRow && navigationCount > 0)
            top = rowHeight + Gap;
        workHeight = double.IsFinite(available.Height) ? Math.Max(WorkHeight, available.Height - top) : WorkHeight;
        slots[^1] = new Rect(0, top, width, workHeight);
        return (slots, new Size(width, top + workHeight));
    }
}
