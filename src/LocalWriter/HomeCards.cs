using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace LocalWriter;

// The heading is followed by the four buttons in reading order.
public sealed class HomeEntryPanel : Panel
{
    private const double SwitchBand = 12;
    private int _columns = 2;

    public static readonly DependencyProperty PageInsetsProperty = DependencyProperty.Register(
        nameof(PageInsets), typeof(Thickness), typeof(HomeEntryPanel),
        new FrameworkPropertyMetadata(default(Thickness), FrameworkPropertyMetadataOptions.AffectsMeasure));

    public Thickness PageInsets { get => (Thickness)GetValue(PageInsetsProperty); set => SetValue(PageInsetsProperty, value); }

    public static readonly DependencyProperty PreferredCardHeightProperty = DependencyProperty.Register(
        nameof(PreferredCardHeight), typeof(double), typeof(HomeEntryPanel),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double PreferredCardHeight
    {
        get => (double)GetValue(PreferredCardHeightProperty);
        set => SetValue(PreferredCardHeightProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : 960,
            double.IsFinite(availableSize.Height) ? availableSize.Height : 640);
        if (InternalChildren.Count == 0)
            return size;
        double rawHeight = size.Height - PageInsets.Top - PageInsets.Bottom;
        var heading = (TextBlock)InternalChildren[0];
        heading.FontSize = Math.Clamp(rawHeight / 8, 24, 32);
        heading.Measure(size);
        double headingHeight = heading.DesiredSize.Height;
        double rawWidth = size.Width - PageInsets.Left - PageInsets.Right;
        double rawCards = rawHeight - headingHeight - HeadingGap(rawHeight);
        double gap = CardGap(rawWidth, rawCards);
        double enterWidth = 4 * HomeCardContent.MinimumWidth + 3 * gap;
        double twoRows = 2 * Math.Max(HomeCardContent.MinimumHeight, PreferredCardHeight) + gap;

        // Re-entry requires a little more width. Leaving the one-row layout
        // requires a little more height so pointer movement does not toggle at the threshold.
        bool fitsFour = rawWidth >= enterWidth + (_columns == 4 ? 0 : SwitchBand);
        _columns = fitsFour && rawCards < twoRows + (_columns == 4 ? SwitchBand : 0) ? 4 : 2;

        var (title, cards, cardWidth, cardHeight, _) = Layout(size, headingHeight);
        heading.Measure(title.Size);
        for (int i = 0; i < cards; i++)
            InternalChildren[i + 1].Measure(new Size(cardWidth, cardHeight));
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count == 0)
            return finalSize;
        var (title, cards, width, height, gap) = Layout(finalSize, InternalChildren[0].DesiredSize.Height);
        InternalChildren[0].Arrange(title);
        double y = title.Bottom + HeadingGap(finalSize.Height - PageInsets.Top - PageInsets.Bottom);
        for (int i = 0; i < cards; i++)
            InternalChildren[i + 1].Arrange(new Rect(title.X + i % _columns * (width + gap),
                y + i / _columns * (height + gap), width, height));
        return finalSize;
    }

    private (Rect Title, int Cards, double Width, double Height, double Gap) Layout(Size size, double headingHeight)
    {
        int cardCount = InternalChildren.Count - 1;
        int rows = Math.Max(1, (cardCount + _columns - 1) / _columns);
        double headingGap = HeadingGap(size.Height - PageInsets.Top - PageInsets.Bottom);
        double rawWidth = size.Width - PageInsets.Left - PageInsets.Right;
        double rawCards = size.Height - PageInsets.Top - PageInsets.Bottom - headingHeight - headingGap;
        double gap = CardGap(rawWidth, rawCards);
        var (left, right) = FitInsets(PageInsets.Left, PageInsets.Right,
            size.Width - _columns * HomeCardContent.MinimumWidth - (_columns - 1) * gap);
        var (top, bottom) = FitInsets(PageInsets.Top, PageInsets.Bottom,
            size.Height - headingHeight - headingGap - rows * HomeCardContent.MinimumHeight - (rows - 1) * gap);
        double width = Math.Max(0, size.Width - left - right);
        double height = Math.Max(0, size.Height - top - bottom - headingHeight - headingGap);
        gap = CardGap(width, height);
        gap = Math.Min(gap, Math.Max(6, (width - _columns * HomeCardContent.MinimumWidth) / (_columns - 1)));
        if (rows > 1)
            gap = Math.Min(gap, Math.Max(6, (height - rows * HomeCardContent.MinimumHeight) / (rows - 1)));
        return (new Rect(left, top, width, headingHeight), cardCount,
            Math.Max(0, (width - (_columns - 1) * gap) / _columns),
            Math.Max(0, (height - (rows - 1) * gap) / rows), gap);
    }

    private static double CardGap(double width, double height) => Math.Clamp(Math.Min(width, height) / 16, 6, 24);
    private static double HeadingGap(double height) => Math.Clamp(height / 19, 6, 18);

    private static (double Start, double End) FitInsets(double start, double end, double budget)
    {
        double total = start + end;
        if (total <= budget || total == 0)
            return (start, end);
        double scale = Math.Max(0, budget) / total;
        return (start * scale, end * scale);
    }
}

// These slots leave a permanent 4 DIP to the right of the arrow for its animation.
public sealed class HomeCardContent : Panel
{
    public static readonly DependencyProperty ArtworkProperty = DependencyProperty.RegisterAttached(
        "Artwork", typeof(Brush), typeof(HomeCardContent));

    public static void SetArtwork(DependencyObject target, Brush? value) => target.SetValue(ArtworkProperty, value);
    public static Brush? GetArtwork(DependencyObject target) => (Brush?)target.GetValue(ArtworkProperty);

    public static readonly DependencyProperty CaptionBrushProperty = DependencyProperty.Register(
        nameof(CaptionBrush), typeof(Brush), typeof(HomeCardContent),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush? CaptionBrush
    {
        get => (Brush?)GetValue(CaptionBrushProperty);
        set => SetValue(CaptionBrushProperty, value);
    }

    private const double ArrowWidth = 15;
    private const double ArrowTravel = 4;
    private const double CompactTile = 32;
    private const double MinimumFont = 16;
    private const double CompactGap = 8;
    private const double CompactPadding = 10;
    internal const double MinimumWidth = 2 * CompactPadding + CompactTile + 2 * CompactGap + 2 * MinimumFont + ArrowWidth + ArrowTravel;
    internal const double MinimumHeight = CompactTile + 2 * CompactPadding + 6;

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : MinimumWidth,
            double.IsFinite(availableSize.Height) ? availableSize.Height : MinimumHeight);
        var (icon, text, arrow, font) = Layout(size);
        var tile = (Border)InternalChildren[0];
        tile.Padding = new Thickness(icon.Width * 0.24);
        TextElement.SetFontSize(InternalChildren[1], font);
        InternalChildren[0].Measure(icon.Size);
        InternalChildren[1].Measure(text.Size);
        InternalChildren[2].Measure(arrow.Size);
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (icon, text, arrow, _) = Layout(finalSize);
        InternalChildren[0].Arrange(icon);
        InternalChildren[1].Arrange(text);
        InternalChildren[2].Arrange(arrow);
        return finalSize;
    }

    protected override void OnRender(DrawingContext context)
    {
        base.OnRender(context);
        if (CaptionBrush is not { } fill)
            return;
        var (_, text, arrow, _) = Layout(RenderSize);
        double width = Math.Min(text.Width, InternalChildren[1].DesiredSize.Width);
        context.DrawRoundedRectangle(fill, null,
            new Rect(text.X - 4, text.Y, width + 8, text.Height), 6, 6);
        context.DrawRoundedRectangle(fill, null,
            new Rect(arrow.X - 4, arrow.Y - 4, arrow.Width + ArrowTravel + 8, arrow.Height + 8), 6, 6);
    }

    private static (Rect Icon, Rect Text, Rect Arrow, double Font) Layout(Size size)
    {
        bool inline = size.Height < 100;
        double font = Math.Clamp(Math.Min(size.Width / (inline ? 12 : 8), size.Height / 4.4), MinimumFont, 28);
        double padding = Math.Clamp(Math.Min(size.Width, size.Height) * (inline ? 0.15 : 0.115), 8, 28);
        double labelHeight = Math.Ceiling(font * 1.55);
        double spacing = Math.Clamp(size.Width / 24, 7, 14);
        double arrowX = Math.Max(padding, size.Width - padding - ArrowWidth - ArrowTravel);
        double tile = inline
            ? Math.Clamp(Math.Min(size.Height / 1.75, size.Width / 4.6), CompactTile, 48)
            : Math.Clamp(size.Height * 0.32, CompactTile, 60);
        double rowY = inline ? Math.Max(0, (size.Height - labelHeight) / 2) : Math.Max(0, size.Height - padding - labelHeight);
        double textX = inline ? padding + tile + spacing : padding;
        double iconY = inline ? Math.Max(0, (size.Height - tile) / 2) : padding;
        return (new Rect(padding, iconY, tile, tile),
            new Rect(textX, rowY, Math.Max(0, arrowX - textX - spacing), labelHeight),
            new Rect(arrowX, rowY + (labelHeight - 11) / 2, ArrowWidth, 11), font);
    }
}
