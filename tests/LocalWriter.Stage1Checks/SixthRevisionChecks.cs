using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static LocalWriter.Stage1Checks.Round2WindowChecks;

namespace LocalWriter.Stage1Checks;

internal static class SixthRevisionChecks
{
    private static readonly string[] Cards = ["DiaryCard", "BlogCard", "NovelCard", "PoemCard"];
    private static readonly string[] Back = ["BackFromDiary", "BackFromBlog", "BackFromNovel", "BackFromPoetry"];

    internal static void Seed(string source, string output)
    {
        Directory.CreateDirectory(output);
        var database = new WritingDatabase(Path.Combine(output, "样本", "writing.db"));
        var backups = new DatabaseBackups(database);
        backups.OpenAndUpgrade();
        using (var prepared = backups.PrepareRestore(source))
            backups.Restore(prepared, () => { });
        database.WriteSavePreference(new(false, 5));
        var themes = new ThemeStore(database);
        var original = themes.Current();
        themes.Save(new(ThemeStore.Preset("light").Configuration with { Id = "cyrene", Name = "昔涟" }, null));
        themes.Select(original);
        var info = backups.Backup(Path.Combine(output, "1.3.0-原始备份.db"), false);
        File.WriteAllBytes(Path.Combine(output, "1.3.0-原始清单.json"), FourthRevisionChecks.Snapshot(database));
        Console.WriteLine($"BASELINE {typeof(App).Assembly.GetName().Version} SQLite {info.Version} {info.Summary}");
    }

    internal static void Run(WritingDatabase database, string scratch, string oldLibrary, string evidence)
    {
        Directory.CreateDirectory(evidence);
        using var network = new Stage7Checks.NetworkEvents();
        var backups = new DatabaseBackups(database);
        using (var prepared = backups.PrepareRestore(Path.Combine(oldLibrary, "1.3.0-原始备份.db")))
            backups.Restore(prepared, () => { });
        var original = File.ReadAllBytes(Path.Combine(oldLibrary, "1.3.0-原始清单.json"));
        Check(original.AsSpan().SequenceEqual(FourthRevisionChecks.Snapshot(database)), "original work, timestamps, relations and custom themes");
        Check(database.ReadTextSize() == 100 && database.ReadExportDirectory() is null && database.ReadStartPage() is null &&
            database.ReadSavePreference() == new SavePreference(false, 5), "new defaults and old preferences");
        string export = Path.Combine(scratch, "中文导出目录𠮷");
        Directory.CreateDirectory(export);
        var window = new MainWindow(database) { DecideDraft = () => DraftDecision.Discard };
        window.Show();
        try
        {
            CheckSettings(database, window, evidence);
            database.WriteSetting("export_default_directory", export);
            Check(window.ExportInitialDirectory() == export && !Directory.EnumerateFileSystemEntries(export).Any(),
                "Unicode export directory and removable write probe");
            Directory.Move(export, export + "-已移动");
            bool warning = false;
            Check(window.ExportInitialDirectory(() => warning = true) == "" && warning, "moved directory warns and returns picker default");
            Directory.Move(export + "-已移动", export);
            Check(original.AsSpan().SequenceEqual(FourthRevisionChecks.Snapshot(database)), "preferences change no original work, timestamps or associations");
        }
        finally { window.Close(); }
        var restarted = new MainWindow(database);
        restarted.Show();
        try
        {
            Check(((FrameworkElement)restarted.FindName("PoetryShell")).IsVisible && database.ReadTextSize() == 130 &&
                restarted.ExportInitialDirectory() == export, "normal restart opens poetry and loads preferences");
            Click(restarted, "BackFromPoetry");
            CheckTheme(database, restarted, scratch, evidence);
        }
        finally { restarted.Close(); }
        var final = new MainWindow(database);
        final.Show();
        try
        {
            Check(final.ActiveThemeId == ThemeStore.CyrenePreset, "built-in preset persisted after restart");
            ApplyTheme(final, "light");
            database.WriteTextSize(100);
            database.WriteSetting("export_default_directory", "");
            database.WriteSetting("startup_board", "");
            Check(database.ReadTextSize() == 100 && database.ReadExportDirectory() is null &&
                database.ReadStartPage() is null && database.ReadSavePreference() == new SavePreference(false, 5), "restore defaults without overwriting prior save preference");
        }
        finally { final.Close(); }
        Check(network.RequestEvents == 0, "no managed network events");
        Console.WriteLine("PASS restart, defaults and zero managed DNS/HTTP/socket events");
    }

    private static void CheckSettings(WritingDatabase database, MainWindow window, string evidence)
    {
        var library = new LibraryStore(database);
        var match = library.Search("blog", "现代博客", default).Single();
        Check(window.OpenFound(match), "open baseline blog");
        var editor = Editor((FrameworkElement)((ContentControl)window.FindName("BlogHost")).Content);
        editor.BeginEdit();
        editor.Source.Text += "\r\n保留在草稿";
        Click(window, "SettingsButton");
        var settings = window.ActivePage;
        Check(Buttons(window).SequenceEqual(new[] { "通用设置", "模块设置" }), "two settings entries only");
        Round2ThemeChecks.SaveImage(window, evidence, "01-设置首页.png");
        ClickText(window, "模块设置");
        var modules = window.ActivePage;
        Check(Buttons(window).SequenceEqual(new[] { "日记", "博客", "小说", "诗歌" }), "module order");
        database.SetMarkdownEnabled("chapter", true);
        ClickText(window, "小说");
        var option = Children<CheckBox>(Ready(window)).Single();
        Check(option.IsChecked == true && ((TextBlock)window.FindName("RouteTitle")).Text == "小说设置", "chapter settings");
        option.IsChecked = false;
        option.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.PopPage();
        Check(ReferenceEquals(window.ActivePage, modules), "return to module list");
        window.PopPage();
        Check(ReferenceEquals(window.ActivePage, settings), "return to settings landing");
        ClickText(window, "通用设置");
        var general = Ready(window);
        var combos = Children<ComboBox>(general).ToArray();
        Choose(combos.Single(box => AutomationProperties.GetName(box) == "正文显示字号"), "130%");
        Choose(combos.Single(box => AutomationProperties.GetName(box) == "启动默认页面"), "诗歌");
        Check(Children<TextBox>(general).Single().Text == "5", "prior save interval appears");
        Round2ThemeChecks.SaveImage(window, evidence, "02-通用设置.png");
        window.PopPage();
        window.PopPage();
        Check(window.ActivePage is null && editor.IsEditing && editor.Source.Text.EndsWith("保留在草稿") &&
            database.MarkdownEnabled("blog") && !database.MarkdownEnabled("chapter"), "return to original draft and independent switch");
        WaitFor(() => editor.Reader.Document.FontSize == 16 * 1.3, "zoom applies to preview");
        Check(editor.Source.FontSize == 15 * 1.3 && editor.ShowsPreview, "zoom applies to source");
        Check(window.TrySetMarkdown("blog", false) && editor.Source.FontSize == 15 * 1.3 && !editor.ShowsPreview, "zoom applies in a single column");
        Check(window.TrySetMarkdown("blog", true), "restore blog mode");
        var body = "## 标题\r\n\r\n普通文字";
        var document = new MarkdownRenderer(body, null, ReadingLayout.IndentedParagraphs, scale: 1.3)
            .Draw(MarkdownRenderer.Parse(body, WorkBodyFormat.Markdown, null, readingLayout: ReadingLayout.IndentedParagraphs)).Document;
        Check(document.Blocks.OfType<Paragraph>().First().FontSize == 26 * 1.3 &&
            document.Blocks.OfType<Paragraph>().Last().TextIndent == 32 * 1.3, "heading and two-em indents scale");
        var poem = new MarkdownRenderer("首行\r\n\r\n尾行", PoemLayout.Center, genre: PoemGenre.Ci, scale: 1.3)
            .Draw(MarkdownRenderer.Parse("首行\r\n\r\n尾行", WorkBodyFormat.PlainText, PoemLayout.Center)).Document;
        Check(poem.FontSize == 17 * 1.3 && poem.TextAlignment == TextAlignment.Center &&
            poem.Blocks.OfType<Section>().Count() == 2, "poetry retains stanzas and centering");
        Console.WriteLine("PASS level-by-level settings, draft retention, 130% source and preview, headings, indent, stanzas");
    }

    private static void CheckTheme(WritingDatabase database, MainWindow window, string scratch, string evidence)
    {
        var themes = new ThemeStore(database);
        var catalog = themes.Refresh();
        Check(catalog.Errors.Count == 0 && catalog.Themes.Where(theme => theme.IsPreset).Select(theme => theme.Name)
            .SequenceEqual(new[] { "浅色", "深色", "昔涟" }) &&
            catalog.Themes.Count(theme => theme.Id == "cyrene") == 2, "same-name and same-id custom theme coexists");
        var buttons = Cards.Select(name => (Button)window.FindName(name)).ToArray();
        foreach (var key in new[] { ThemeStore.CyrenePreset, "dark", "cyrene", ThemeStore.CyrenePreset, "light", ThemeStore.CyrenePreset })
        {
            ApplyTheme(window, key);
            window.UpdateLayout();
            Check(buttons.All(button => (HomeCardContent.GetArtwork(button) is not null) == (key == ThemeStore.CyrenePreset)),
                "four artwork brushes appear or clear immediately");
        }
        if (HomeCardContent.GetArtwork(buttons[2]) is ImageBrush { ImageSource: CroppedBitmap novelArt })
            Check(novelArt.SourceRect is { X: 0, Width: 1210 }, "novel uses the left section of the supplied cover");
        double contrast = Contrast("TextBrush", "HomeCardCaptionBrush");
        Check(contrast >= 4.5 && Contrast("TextBrush", "CardBrush") >= 4.5 &&
            Contrast("SearchMarkTextBrush", "SearchMarkBrush") >= 4.5 &&
            Contrast("TextBrush", "BackdropBrush") >= 4.5 && Contrast("MutedBrush", "EditorPanelBrush") >= 4.5 &&
            Contrast("SelectedTextBrush", "SelectedBrush") >= 4.5, "card title, reader, gradients, selection and search contrast");
        Layout(window.MinWidth, window.MinHeight, 2, "04-昔涟最小窗口.png");
        Layout(1180, 420, 4, "05-昔涟宽矮窗口.png");
        Layout(1180, 760, 2, "03-昔涟四卡.png");
        window.WindowState = WindowState.Maximized;
        Layout(1180, 760, 2, "06-昔涟最大化.png");
        VisualStateManager.GoToState(buttons[2], "MouseOver", false);
        var arrow = (FrameworkElement)buttons[2].Template.FindName("CardArrow", buttons[2]);
        WaitFor(() => Math.Abs(((TranslateTransform)arrow.RenderTransform).X - 4) < .02, "original hover arrow movement");
        Round2ThemeChecks.SaveImage(window, evidence, "07-昔涟悬停.png");
        VisualStateManager.GoToState(buttons[2], "Normal", false);
        window.WindowState = WindowState.Normal;
        for (int i = 0; i < Cards.Length; i++)
        {
            Click(window, Cards[i]);
            Check(!((FrameworkElement)window.FindName("HomePanel")).IsVisible, "open themed board");
            Click(window, Back[i]);
            Check(((FrameworkElement)window.FindName("HomePanel")).IsVisible, "return to home");
        }
        var backup = new DatabaseBackups(database);
        string path = Path.Combine(scratch, "昔涟与设置.db");
        Check(backup.Backup(path, false).Theme == "昔涟", "preset snapshot validation");
        themes.Select(ThemeStore.Preset("dark"));
        database.WriteTextSize(85);
        using (var prepared = backup.PrepareRestore(path))
            backup.Restore(prepared, () => { });
        Check(themes.Current().SelectionId == ThemeStore.CyrenePreset && database.ReadTextSize() == 130 &&
            themes.Refresh().Themes.Any(theme => theme.Id == "revision-fixture" && theme.ImageBytes is { Length: > 0 }),
            "restore the preset, zoom and prior managed background");
        Console.WriteLine($"PASS four artwork crops, registry collision compatibility, switch/restore and contrast {contrast:F2}:1");

        void Layout(double width, double height, int columns, string filename)
        {
            if (window.WindowState == WindowState.Normal)
            {
                window.Width = width;
                window.Height = height;
            }
            window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(window.UpdateLayout));
            var home = (FrameworkElement)window.FindName("HomePanel");
            var bounds = buttons.Select(button => button.TransformToAncestor(home).TransformBounds(new Rect(button.RenderSize))).ToArray();
            Check(bounds.Count(rect => Math.Abs(rect.Top - bounds[0].Top) < 1) == columns &&
                bounds.All(rect => rect.Left >= -.1 && rect.Top >= -.1 &&
                    rect.Right <= home.ActualWidth + 1 && rect.Bottom <= home.ActualHeight + 1), "responsive art card bounds");
            Round2ThemeChecks.SaveImage(window, evidence, filename);
            Console.WriteLine($"Cyrene {window.ActualWidth:F0}×{window.ActualHeight:F0} DIP: {columns} cards per row");
        }

        double Contrast(string a, string b)
        {
            double first = Luminance(((SolidColorBrush)window.FindResource(a)).Color);
            var colors = window.FindResource(b) is GradientBrush gradient
                ? gradient.GradientStops.Select(stop => stop.Color)
                : new[] { ((SolidColorBrush)window.FindResource(b)).Color };
            return colors.Select(Luminance)
                .Min(second => (Math.Max(first, second) + .05) / (Math.Min(first, second) + .05));
        }
    }

    internal static void ClickText(MainWindow window, string text) => Children<Button>(Ready(window))
        .Single(item => Equals(item.Content, text)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static IEnumerable<string?> Buttons(MainWindow window) =>
        Children<Button>(Ready(window)).Select(button => button.Content as string);

    private static FrameworkElement Ready(MainWindow window)
    {
        window.UpdateLayout();
        return window.ActivePage!;
    }

    private static void Choose(ComboBox box, string text) =>
        box.SelectedItem = box.Items.Cast<object>().Single(item => item.ToString() == text);

    private static IEnumerable<T> Children<T>(DependencyObject view) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(view); i++)
        {
            var child = VisualTreeHelper.GetChild(view, i);
            if (child is T value)
                yield return value;
            foreach (var nested in Children<T>(child))
                yield return nested;
        }
    }

    private static double Luminance(Color c) => .2126 * Linear(c.R) + .7152 * Linear(c.G) + .0722 * Linear(c.B);

    private static double Linear(byte value)
    {
        double s = value / 255d;
        return s <= .04045 ? s / 12.92 : Math.Pow((s + .055) / 1.055, 2.4);
    }
}
