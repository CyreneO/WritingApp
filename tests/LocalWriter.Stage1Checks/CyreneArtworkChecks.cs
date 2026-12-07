using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static LocalWriter.Stage1Checks.Round2WindowChecks;

namespace LocalWriter.Stage1Checks;

internal static class CyreneArtworkChecks
{
    internal static void Run(WritingDatabase database, string evidence)
    {
        using var network = new Stage7Checks.NetworkEvents();
        var window = new MainWindow(database);
        window.Show();
        try
        {
            ApplyTheme(window, ThemeStore.CyrenePreset);
            Layout();
            var floralFrame = (Control)window.FindName("HomeFloralFrame");
            Check(floralFrame.IsVisible && floralFrame.Template is not null &&
                !floralFrame.IsHitTestVisible && !floralFrame.Focusable, "the home decoration is visible and non-interactive");
            string[] cards = ["DiaryCard", "BlogCard", "NovelCard", "PoemCard"];
            var buttons = cards.Select(name => (Button)window.FindName(name)).ToArray();
            var layers = buttons.Select(button => (Border)button.Template.FindName("CardArtwork", button)).ToArray();
            var artwork = layers.Select(layer => layer.Background).ToArray();
            string[] names = ["diary-scene.png", "blog-scene.png", "fate-arrow.jpg", "poem-scene.png"];
            Check(artwork.All(brush => brush is { IsFrozen: true }) && artwork.Distinct().Count() == 4,
                "each module has a distinct immutable background");
            for (int i = 0; i < artwork.Length; i++)
            {
                using var asset = typeof(App).Assembly.GetManifestResourceStream($"LocalWriter.Themes.Cyrene.{names[i]}");
                if (asset is null)
                {
                    Check(artwork[i] is LinearGradientBrush, $"{buttons[i].Content} uses a gradient without the local asset");
                    continue;
                }
                Check(artwork[i] is ImageBrush { Stretch: Stretch.UniformToFill, ImageSource: CroppedBitmap },
                    $"{buttons[i].Content} fills the card proportionally with a cropped image");
                if (i == 2)
                {
                    var cover = (ImageBrush)artwork[i];
                    Check(cover.ImageSource is CroppedBitmap { SourceRect: { X: 0, Y: 95, Width: 1210, Height: 890 } } &&
                        cover.AlignmentX == AlignmentX.Center && cover.AlignmentY == AlignmentY.Center,
                        "novel retains the original crop and alignment");
                    Check(Convert.ToHexString(SHA256.HashData(asset)) ==
                        "786A199AF59E10765B34A2AECB72E6F5D62485A44B58DDF32BBA841422087649",
                        "novel uses the same original cover");
                }
                else
                {
                    Check(((ImageBrush)artwork[i]).ImageSource is CroppedBitmap { Source: { PixelWidth: 1280, PixelHeight: 720 } },
                        $"{buttons[i].Content} displays the story frame");
                }
            }

            window.Width = 480;
            window.Height = 420;
            CheckLayout(2, "01-最小窗口.png");
            window.Width = 1180;
            CheckLayout(4, "02-宽矮窗口.png");
            window.Height = 760;
            CheckLayout(2, "03-默认窗口.png");
            window.WindowState = WindowState.Maximized;
            CheckLayout(2, "04-最大化.png");
            window.WindowState = WindowState.Normal;
            Layout();

            string[] boards = ["Diary", "Blog", "Novel", "Poetry"];
            var fixedBounds = Bounds();
            for (int i = 0; i < buttons.Length; i++)
            {
                var button = buttons[i];
                VisualStateManager.GoToState(button, "MouseOver", true);
                var arrow = (FrameworkElement)button.Template.FindName("CardArrow", button);
                var hoverLayer = (Border)button.Template.FindName("HoverLayer", button);
                var outline = (Border)button.Template.FindName("HoverOutline", button);
                WaitFor(() => ((TranslateTransform)arrow.RenderTransform).X == 4 &&
                    hoverLayer.Opacity == 1 && outline.Opacity == 1, $"{button.Content} retains all hover feedback");
                Shot($"悬停-{button.Content}.png");
                Check(ReferenceEquals(layers[i].Background, artwork[i]), $"{button.Content} keeps its illustration on hover");
                Check(fixedBounds.SequenceEqual(Bounds()), $"{button.Content} hover geometry is stable");
                VisualStateManager.GoToState(button, "Normal", true);
                WaitFor(() => hoverLayer.Opacity == 0 && outline.Opacity == 0, $"{button.Content} clears its hover");

                Click(window, button.Name);
                Check(((FrameworkElement)window.FindName(boards[i] + "Shell")).IsVisible, $"{button.Content} opens its module");
                Check(!floralFrame.IsVisible, "home decoration hides when a module opens");
                Shot($"板块-{button.Content}.png");
                Click(window, "BackFrom" + boards[i]);
                Layout();
                Check(floralFrame.IsVisible, "home decoration returns with the home page");
            }

            foreach (string theme in new[] { "dark", "light" })
            {
                ApplyTheme(window, theme);
                Layout();
                Check(layers.All(layer => layer.Background is null), $"{theme} theme clears the Cyrene illustrations");
                Check(floralFrame.Template is null, $"{theme} theme clears the Cyrene decoration");
            }
            ApplyTheme(window, ThemeStore.CyrenePreset);
            Layout();
            Check(layers.Select(layer => layer.Background).SequenceEqual(artwork), "returning to Cyrene restores all four illustrations");
            Check(floralFrame.Template is not null, "returning to Cyrene restores the decoration");
            Check(network.RequestEvents == 0, "no managed DNS, HTTP or socket start events while displaying the theme");
            Console.WriteLine($"PASS four card backgrounds, hover, navigation, theme switching and no network events; WPF DPI {VisualTreeHelper.GetDpi(window).DpiScaleX:P0}");

            void Layout() => window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(window.UpdateLayout));
            void Shot(string name) => Round2ThemeChecks.SaveImage(window, evidence, name);

            Rect[] Bounds()
            {
                var panel = (HomeEntryPanel)window.FindName("HomePanel");
                return buttons.Select(button => button.TransformToAncestor(panel).TransformBounds(new Rect(button.RenderSize))).ToArray();
            }

            void CheckLayout(int columns, string shot)
            {
                Layout();
                var panel = (HomeEntryPanel)window.FindName("HomePanel");
                var bounds = Bounds();
                Check(bounds.Count(rect => Math.Abs(rect.Top - bounds[0].Top) < 1) == columns &&
                    bounds.All(rect => rect.Left >= -.1 && rect.Top >= -.1 &&
                                       rect.Right <= panel.ActualWidth + 1 && rect.Bottom <= panel.ActualHeight + 1),
                    "all four cards fit the current layout");
                Shot(shot);
                Console.WriteLine($"{window.ActualWidth:F0}×{window.ActualHeight:F0} DIP, {columns} columns");
            }
        }
        finally
        {
            window.Close();
        }
    }
}
