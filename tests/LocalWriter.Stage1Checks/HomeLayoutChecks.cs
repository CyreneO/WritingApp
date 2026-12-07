using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using static LocalWriter.Stage1Checks.Round2WindowChecks;

namespace LocalWriter.Stage1Checks;

internal static class HomeLayoutChecks
{
    private static readonly string[] CardNames = ["DiaryCard", "BlogCard", "NovelCard", "PoemCard"];
    private static readonly string[] Labels = ["日记", "博客", "小说", "诗歌"];
    private static readonly string[] Boards = ["Diary", "Blog", "Novel", "Poetry"];

    internal static void Use96DpiThread()
    {
        // Isolated test process, before creating any WPF window.
        if (SetThreadDpiAwarenessContext(new IntPtr(-1)) == IntPtr.Zero)
            throw new InvalidOperationException("Unable to create a 96-DPI test thread.");
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    internal static void Run(WritingDatabase db, string? evidence, bool expect96Dpi)
    {
        var store = new ThemeStore(db);
        store.EnsureFiles();
        var window = new MainWindow(db) { Width = 480, Height = 420 };
        window.Show();
        try
        {
            var home = (HomeEntryPanel)window.FindName("HomePanel");
            var cards = CardNames.Select(name => (Button)window.FindName(name)).ToArray();
            double scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
            Check(!expect96Dpi || Math.Abs(scale - 1) < 0.01, $"96-DPI simulation actually uses scale {scale:P0}");
            Console.WriteLine($"WPF display scale {scale:P0}");

            var min = Verify(2, "light minimum");
            Shot("01-浅色最小窗口.png");
            NavigateEveryCard();
            HoverEveryCard();
            ApplyTheme(window, "dark");
            Verify(2, "dark minimum");
            Shot("02-深色最小窗口.png");
            var rightEdge = cards[^1];
            SetHover(rightEdge, true);
            Verify(2, "dark minimum hovered");
            Shot("03-右下入口悬停.png");
            for (int i = 0; i <= 20; i++)
            {
                window.Width = 480 + 35 * i;
                window.Height = 420 + 17 * i;
                Verify(2);
            }
            for (int i = 20; i >= 0; i--)
            {
                window.Width = 480 + 35 * i;
                window.Height = 420 + 17 * i;
                Verify(2);
            }
            Check(VisualStateManager.GoToState(rightEdge, "Normal", true), "return hover state after resize");
            WaitFor(() => HoverOpacity(rightEdge) < 0.01 && ArrowShift(rightEdge) < 0.01, "hover leaves after resizing");
            Same(min, Verify(2), "minimum layout restores after repeated diagonal resize and theme switch");
            window.Width = 1180;
            window.Height = 760;
            var normal = Verify(2, "default restored size");
            window.WindowState = WindowState.Maximized;
            window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(window.UpdateLayout));
            Verify(2, "maximized");
            Shot("04-最大化.png");
            NavigateEveryCard();
            HoverEveryCard();
            window.WindowState = WindowState.Normal;
            window.Width = 1180;
            window.Height = 760;
            Same(normal, Verify(2), "normal layout restores after maximize");

            var shortTheme = ThemeStore.Preset("light").Configuration with
            {
                Id = "home-wide", Name = "宽矮窗口留白", Margins = new(104, 24, 104, 24)
            };
            store.Save(new(shortTheme, null));
            ApplyTheme(window, shortTheme.Id);
            window.Height = 550;
            Verify(2);
            int changeAt = 0;
            for (int h = 550; h >= 420; h--)
            {
                window.Height = h;
                int columns = Columns(Verify());
                if (columns == 4 && changeAt == 0)
                    changeAt = h;
                else if (changeAt != 0)
                    Check(columns == 4, "one switch while compressing");
            }
            Check(changeAt is > 420 and < 550, $"wide-and-short layout reached, transition {changeAt}");
            var shortBounds = Verify(4, "wide/short with large vertical margins");
            NavigateEveryCard();
            SetHover(rightEdge, true);
            Same(shortBounds, Verify(4, "wide/short last card hovered"), "last card is stationary in the one-row layout");
            Shot("05-宽矮窗口四列悬停.png");
            SetHover(rightEdge, false);
            for (int i = 0; i < 8; i++)
            {
                window.Height = changeAt + (i % 2 == 0 ? 2 : -2);
                Verify(4);
            }
            window.Height = 550;
            Verify(2, "restored height returns to two rows");
            Console.WriteLine($"Wide/short switched at window height {changeAt} DIP. Repeated ±2 DIP changes did not toggle it back.");
            window.Height = 420;
            Verify(4);
            int narrowAt = 0;
            for (int width = 1180; width >= 480; width -= 4)
            {
                window.Width = width;
                if (Columns(Verify()) != 2)
                    continue;
                narrowAt = width;
                break;
            }
            Check(narrowAt > 480, "one row adapts when its four card contents do not fit");
            for (int i = 0; i < 8; i++)
            {
                window.Width = narrowAt + (i % 2 == 0 ? 2 : -2);
                Verify(2);
            }
            Console.WriteLine($"One row switched back at window width {narrowAt} DIP. Repeated ±2 DIP width changes stayed in two rows.");

            var large = shortTheme with { Id = "home-large-margin", Name = "四边各 120", Margins = new(120, 120, 120, 120) };
            store.Save(new(large, null));
            ApplyTheme(window, large.Id);
            window.Width = 480;
            window.Height = 420;
            var squeezed = Verify(2, "minimum with 120 DIP margins");
            Check(squeezed[0].Left < 120 && ((FrameworkElement)window.FindName("HomeHeading"))
                .TranslatePoint(new Point(), home).Y < 120, "current display reduces excess margins");
            Shot("06-大留白最小窗口.png");
            NavigateEveryCard();
            window.Width = 1180;
            window.Height = 760;
            var roomy = Verify(2, "saved margins restored when space returns");
            Check(Near(roomy[0].Left, 120) && Near(roomy[^1].Right, home.ActualWidth - 120) &&
                Near(roomy[^1].Bottom, home.ActualHeight - 120) &&
                store.Current().Configuration.Margins == large.Margins, "saved margins remain intact and fit again");

            ApplyTheme(window, "light");
            window.WindowStyle = WindowStyle.None;
            window.ResizeMode = ResizeMode.NoResize;
            window.Left = 0;
            window.Top = 0;
            window.Width = SystemParameters.PrimaryScreenWidth;
            window.Height = SystemParameters.PrimaryScreenHeight;
            Verify(2, "simulated full-screen window without chrome");
            Shot("07-模拟全屏.png");
            NavigateEveryCard();
            Check(cards.SequenceEqual(CardNames.Select(name => (Button)window.FindName(name))) &&
                home.Children.Count == 5, "one stable set of buttons used through all layouts");
            Console.WriteLine("PASS equal fully visible cards, labels and icon/arrow separation, real hit regions, navigation, resizing, hysteresis, preserved saved margins and visual-state animation");

            void HoverEveryCard()
            {
                var expected = Verify(2);
                foreach (var card in cards)
                {
                    SetHover(card, true);
                    Same(expected, Verify(2), $"{card.Content} mouse-over state does not move cards");
                    SetHover(card, false);
                }
                foreach (var card in cards)
                {
                    Check(VisualStateManager.GoToState(card, "MouseOver", true), "rapid hover enters");
                    Check(VisualStateManager.GoToState(card, "Normal", true), "rapid hover leaves");
                }
                WaitFor(() => cards.All(card => HoverOpacity(card) < 0.01 && ArrowShift(card) < 0.01),
                    "all cards settle after rapid hover");
                Same(expected, Verify(2), "rapid hover does not move cards");
            }

            void NavigateEveryCard()
            {
                for (int i = 0; i < cards.Length; i++)
                {
                    Check(home.IsVisible && cards[i].IsEnabled && cards[i].Focusable, "card remains enabled and focusable");
                    cards[i].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(((FrameworkElement)window.FindName(Boards[i] + "Shell")).IsVisible && !home.IsVisible,
                        "opens " + Labels[i]);
                    Click(window, "BackFrom" + Boards[i]);
                    Check(home.IsVisible, "returns from " + Labels[i]);
                }
                window.UpdateLayout();
            }

            Rect[] Verify(int? expectedColumns = null, string? report = null)
            {
                window.UpdateLayout();
                var view = new Rect(new Size(home.ActualWidth, home.ActualHeight));
                Rect[] boxes = cards.Select(card => Bounds(card, home)).ToArray();
                int cols = Columns(boxes);
                Check(expectedColumns is null || expectedColumns == cols, $"column count {cols} at {window.ActualWidth:F1}×{window.ActualHeight:F1} {report}");
                double gap = boxes[1].Left - boxes[0].Right;
                Check(gap >= 5 && gap <= 25, $"space between cards {gap:F1}");
                Check(BoxesFit(boxes, view) && boxes.All(b => Near(b.Width, boxes[0].Width) && Near(b.Height, boxes[0].Height)),
                    $"{report} visible, equal and nonoverlapping cards: {string.Join(" / ", boxes.Select(b => b.ToString()))}");
                if (cols == 2)
                    Check(Math.Abs(boxes[2].Top - boxes[0].Bottom - gap) <= 2 / scale + 0.02,
                        $"horizontal and vertical gaps agree within device-pixel rounding: {gap:F3} vs {boxes[2].Top - boxes[0].Bottom:F3} at {window.ActualWidth:F1}×{window.ActualHeight:F1}");
                double titleBottom = Bounds((FrameworkElement)window.FindName("HomeHeading"), home).Bottom;
                Check(titleBottom <= boxes[0].Top, "title leaves its own space");
                for (int i = 0; i < cards.Length; i++)
                {
                    var card = cards[i];
                    Check((string)card.Content == Labels[i], "unchanged row-major order");
                    var label = Part<ContentPresenter>(card, "CardLabel");
                    var shown = Descendant<TextBlock>(label) ?? throw new InvalidOperationException("Missing card text visual");
                    var measure = new TextBlock { Text = Labels[i], FontSize = shown.FontSize,
                        FontFamily = shown.FontFamily, FontWeight = shown.FontWeight };
                    measure.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    Check(shown.Text == Labels[i] && shown.FontSize is >= 16 and <= 28 &&
                        shown.ActualWidth + 1 >= measure.DesiredSize.Width && shown.ActualHeight + 1 >= measure.DesiredSize.Height,
                        $"whole name {Labels[i]} at {shown.FontSize:F1} DIP, text {shown.ActualWidth:F1}×{shown.ActualHeight:F1}");
                    var icon = Bounds(Part<FrameworkElement>(card, "IconTile"), card);
                    var symbol = Part<System.Windows.Shapes.Path>(card, "SectionIcon");
                    Check(symbol.Data is not null && symbol.ActualWidth > 10 && symbol.ActualHeight > 10, "vector icon has working bounds");
                    var text = Bounds(label, card);
                    var arrow = Bounds(Part<FrameworkElement>(card, "CardArrow"), card);
                    arrow.Offset(4 - ArrowShift(card), 0);
                    Check(BoxesFit([icon, text, arrow], new Rect(new Size(card.ActualWidth, card.ActualHeight))),
                        $"{card.Content} tile, name and maximum-travel arrow fit separately");
                    Point hit = new(boxes[i].Left + boxes[i].Width / 2, boxes[i].Top + boxes[i].Height / 2);
                    DependencyObject? target = VisualTreeHelper.HitTest(home, hit)?.VisualHit;
                    while (target is not null && target != card)
                        target = VisualTreeHelper.GetParent(target);
                    Check(target == card, $"real hit region at {Labels[i]}");
                }
                if (report is not null)
                    Console.WriteLine($"{report}: {window.ActualWidth:F1}×{window.ActualHeight:F1} DIP, theme {window.ActiveThemeId}, " +
                        $"{4 / cols}×{cols}, cards {boxes[0].Width:F1}×{boxes[0].Height:F1} DIP, gap {gap:F1} DIP");
                return boxes;
            }

            void Shot(string name) => Round2ThemeChecks.SaveImage(window, evidence, name);
        }
        finally { window.Close(); }
    }

    private static void SetHover(Button card, bool entered)
    {
        Check(VisualStateManager.GoToState(card, entered ? "MouseOver" : "Normal", true), "card has the standard hover state");
        WaitFor(() => entered
            ? HoverOpacity(card) > 0.99 && Math.Abs(ArrowShift(card) - 4) < 0.02
            : HoverOpacity(card) < 0.01 && ArrowShift(card) < 0.02, "hover animation settles");
        Check((Part<Border>(card, "HoverOutline").Opacity > 0.99) == entered, "border feedback follows hover");
    }

    private static double HoverOpacity(Button card) => Part<Border>(card, "HoverLayer").Opacity;
    private static double ArrowShift(Button card) =>
        ((TranslateTransform)Part<FrameworkElement>(card, "CardArrow").RenderTransform).X;

    private static T Part<T>(Button card, string name) where T : class =>
        (T)card.Template.FindName(name, card);

    private static T? Descendant<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as T ?? Descendant<T>(child)) is { } result)
                return result;
        }
        return null;
    }

    private static Rect Bounds(FrameworkElement element, Visual parent) =>
        element.TransformToAncestor(parent).TransformBounds(new Rect(new Size(element.ActualWidth, element.ActualHeight)));

    private static int Columns(Rect[] items) => items.Count(item => Near(item.Y, items[0].Y));
    private static bool Near(double a, double b) => Math.Abs(a - b) <= 1;

    private static bool BoxesFit(Rect[] boxes, Rect view)
    {
        view.Inflate(0.75, 0.75); // Permit WPF's device-pixel rounding.
        for (int i = 0; i < boxes.Length; i++)
        {
            if (!view.Contains(boxes[i]))
                return false;
            for (int j = i + 1; j < boxes.Length; j++)
            {
                var shared = Rect.Intersect(boxes[i], boxes[j]);
                if (!shared.IsEmpty && shared.Width > 0.75 && shared.Height > 0.75)
                    return false;
            }
        }
        return true;
    }

    private static void Same(Rect[] original, Rect[] current, string label) =>
        Check(original.Zip(current).All(pair => Near(pair.First.X, pair.Second.X) && Near(pair.First.Y, pair.Second.Y) &&
            Near(pair.First.Width, pair.Second.Width) && Near(pair.First.Height, pair.Second.Height)), label);
}
