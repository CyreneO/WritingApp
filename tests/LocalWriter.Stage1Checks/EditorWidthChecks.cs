using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using static LocalWriter.Stage1Checks.Round2WindowChecks;

namespace LocalWriter.Stage1Checks;

internal static class EditorWidthChecks
{
    private const string Short = "边界测试";
    private static readonly string Word = string.Concat(Enumerable.Repeat("windowwidth", 35)) + "WORDEND";
    private static readonly string Url = "https://example.invalid/read?chapter=" +
        string.Concat(Enumerable.Repeat("abcdefgh01234567", 25)) + "URLEND";
    private static readonly string Chinese = string.Concat(Enumerable.Repeat("窗口边界折行", 52)) + "中文末尾";

    private sealed record Widths(double Viewport, double Page, double Editor, double Source, double Preview,
        double Split, double Right, double Overflow, double SourceLine, double PreviewLine)
    {
        public override string ToString() => FormattableString.Invariant(
            $"view={Viewport:F1} page={Page:F1} editor={Editor:F1} source={Source:F1} preview={Preview:F1} split={Split:F1} right={Right:F1} overflow={Overflow:F1} sourceText={SourceLine:F1} previewText={PreviewLine:F1}");
    }

    internal static void Run(WritingDatabase db, string scratch, bool baseline)
    {
        var d = new DiaryStore(db);
        var day = DateOnly.FromDateTime(DateTime.Today);
        d.Save(d.Create(day) with { Title = "页宽复现日记", Body = Short });
        var b = new BlogStore(db);
        b.Save(b.Create(null) with { Title = "页宽复现博客", Body = Short });
        var n = new NovelStore(db);
        var book = n.CreateBook(NovelColumn.Personal, "页宽复现");
        n.Save(n.CreateChapter(book.Id) with { Title = "页宽复现章节", Body = Short });
        var p = new PoetryStore(db);
        p.Save(PoetryStore.NewDraft(PoetryStore.DefaultCollectionId) with { Title = "页宽复现诗作", Body = Short });
        var library = new LibraryStore(db);
        var results = library.Search(null, "页宽复现", default).ToDictionary(hit => hit.Address.Kind);
        var window = new MainWindow(db);
        window.Show();
        try
        {
            Console.WriteLine($"WPF display scale {VisualTreeHelper.GetDpi(window).DpiScaleX:P0}");
            var boards = new[] { ("Diary", "diary"), ("Blog", "blog"), ("Novel", "chapter"), ("Poetry", "poem") };
            foreach (var (board, kind) in boards)
            {
                Check(window.OpenFound(results[kind]), "open " + board);
                var page = (FrameworkElement)((ContentControl)window.FindName(board + "Host")).Content;
                var scroll = (ScrollViewer)window.FindName(board + "Scroll");
                var editor = Editor(page);
                window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(window.UpdateLayout));
                editor.BeginEdit();
                var sizes = baseline ? new[] { 480, 800, 1180 } : [480, 800, 1180, 0];
                foreach (int width in sizes)
                {
                    if (width == 0)
                        window.WindowState = WindowState.Maximized;
                    else
                        window.Width = width;
                    var small = Arrange(Short);
                    string label = width == 0 ? $"max/{window.ActualWidth:F0}" : width.ToString(CultureInfo.InvariantCulture);
                    Compare(small, Word, "WORDEND");
                    Compare(small, Url, "URLEND");
                    if (!baseline)
                    {
                        Compare(small, "`" + Url + "`", "URLEND");
                        Compare(small, "```text\n" + Url + "\n```", "URLEND");
                        Compare(small, string.Join("\n\n", Enumerable.Repeat(Word, 8)), "WORDEND");
                        Compare(small, Chinese, "中文末尾");
                    }
                    var after = Arrange(Short);
                    if (!baseline)
                        Stable(small, after, board + " reset");
                    Console.WriteLine($"{board} {label} short {small}");
                    Console.WriteLine($"{board} {label} reset {after}");

                    void Compare(Widths before, string raw, string marker)
                    {
                        string expected = raw.StartsWith("```") ? Url : raw.Contains("\n\n") ? Word : raw.Trim('`');
                        var next = Arrange(raw, expected);
                        Console.WriteLine($"{board} {label} {marker} ({raw.Length}) {next}");
                        if (baseline)
                            return;
                        Stable(before, next, board + " " + label);
                        CheckWrapping(window, editor, raw, marker);
                    }
                }

                if (!baseline)
                {
                    window.WindowState = WindowState.Normal;
                    window.Width = 480;
                    var initial = Arrange(Url);
                    var movement = Enumerable.Range(0, 21).Select(index => 480 + index * 42).ToArray();
                    foreach (int width in movement.Concat(movement.Reverse()))
                    {
                        window.Width = width;
                        var resized = Arrange(Url);
                        Fits(resized, board + " resizing " + width);
                    }
                    Stable(initial, Arrange(Url), board + " resize round trip");
                    if (kind == "poem")
                    {
                        editor.SetLayout(PoemLayout.Indented);
                        Arrange("檐前\r\n\r\n\r\n" + Url, Url);
                        Check(editor.Reader.Document.Blocks.Count == 4 &&
                            editor.Reader.Document.Blocks.LastBlock!.Margin.Left > 0, "poetry preserves two blank lines and indent");
                    }

                    Arrange(Url);
                    Click(editor, "ReadButton");
                    window.UpdateLayout();
                    Check(!editor.Source.IsVisible && Near(editor.Reader.ActualWidth, editor.ActualWidth), "reading has the full work area");
                    var saved = library.ReadExport(results[kind].Address.Id);
                    string path = Path.Combine(scratch, board + ".md");
                    new MarkdownExporter(library).WriteOne(saved, path, overwrite: false);
                    Check(saved.Body == Url && File.ReadAllText(path).EndsWith(Url, StringComparison.Ordinal),
                        board + " soft wraps do not change saved or exported source");
                    var match = library.Search(kind, "URLEND", default).Single();
                    Check(window.OpenFound(match), "reopen saved work by the end marker");
                    WaitFor(() => HasMarkedRun(editor, "URLEND"), "search highlights end marker after reopen");
                    Check(editor.Source.Text == Url, "source survives reopening");
                }

                Widths Arrange(string value, string? expected = null)
                {
                    bool changed = editor.Source.Text != value;
                    var old = editor.Reader.Document;
                    if (changed)
                        editor.Source.Text = value;
                    WaitFor(() => (!changed || !ReferenceEquals(old, editor.Reader.Document)) &&
                        Rendered(editor).Contains(expected ?? value, StringComparison.Ordinal), "preview contains sample");
                    window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(window.UpdateLayout));
                    Point start = editor.Source.TranslatePoint(new Point(), scroll);
                    Point end = editor.Reader.TranslatePoint(new Point(editor.Reader.ActualWidth, 0), scroll);
                    return new(scroll.ViewportWidth, page.ActualWidth, editor.ActualWidth, editor.Source.ActualWidth,
                        editor.Reader.ActualWidth, start.X + editor.Source.ActualWidth, end.X, scroll.ScrollableWidth,
                        editor.Source.ViewportWidth, editor.Reader.ViewportWidth);
                }
            }

            if (!baseline)
                CheckLargeMarginsAndPages(window, db, results);
        }
        finally { window.Close(); }
    }

    private static bool Near(double a, double b) => Math.Abs(a - b) <= 1;

    private static void Fits(Widths items, string scope)
    {
        Check(items.Overflow <= 1 && items.Right <= items.Viewport + 1 && Near(items.Viewport, items.Page) &&
              Near(items.Source, (items.Editor - 9) / 2) && Near(items.Preview, (items.Editor - 9) / 2),
            scope + " equal panes fit the viewport " + items);
    }

    private static void Stable(Widths expected, Widths actual, string scope)
    {
        Fits(actual, scope);
        Check(Near(expected.Source, actual.Source) && Near(expected.Preview, actual.Preview) &&
              Near(expected.Split, actual.Split) && Near(expected.Right, actual.Right) &&
              Near(expected.SourceLine, actual.SourceLine) && Near(expected.PreviewLine, actual.PreviewLine),
            scope + " stable geometry " + expected + " / " + actual);
    }

    private static void CheckWrapping(Window window, MarkdownEditor editor, string raw, string marker)
    {
        bool multiline = raw.Contains("\n\n", StringComparison.Ordinal);
        int sourceStart = raw.StartsWith("```") ? raw.IndexOf('\n') + 1 : raw.StartsWith('`') ? 1 : 0;
        var source = editor.Source;
        var reader = editor.Reader;
        Check(Near(reader.Document.PageWidth, reader.ViewportWidth) &&
            source.ExtentWidth <= source.ViewportWidth + 1 && reader.ExtentWidth <= reader.ViewportWidth + 1,
            "text stays within each viewport");

        source.ScrollToHome();
        reader.ScrollToHome();
        window.UpdateLayout();
        int first = source.GetLineIndexFromCharacterIndex(sourceStart);
        int last = source.GetLineIndexFromCharacterIndex(raw.LastIndexOf(marker, StringComparison.Ordinal) + marker.Length - 1);
        Check(last > first && source.GetFirstVisibleLineIndex() <= first &&
            source.GetLastVisibleLineIndex() >= first, "source visibly wraps its long line");
        source.ScrollToLine(last);
        window.UpdateLayout();
        Check(source.GetFirstVisibleLineIndex() <= last && source.GetLastVisibleLineIndex() >= last,
            "source end is reachable vertically");

        string prefix = marker switch { "WORDEND" => "windowwidth", "URLEND" => "https://", _ => "窗口边界" };
        var start = FindRun(reader, prefix, first: true);
        var end = FindRun(reader, marker, first: false);
        var startRect = start.GetCharacterRect(LogicalDirection.Forward);
        var endRect = end.GetCharacterRect(LogicalDirection.Backward);
        Check(!startRect.IsEmpty && startRect.Top >= -1 && startRect.Bottom <= reader.ActualHeight + 1 &&
              ScreenX(startRect, reader) && (endRect.IsEmpty || endRect.Top > startRect.Top + 1 || multiline),
            $"preview begins within the pane; long line wraps ({startRect}; {endRect})");
        reader.ScrollToEnd();
        window.UpdateLayout();
        var tail = end.GetCharacterRect(LogicalDirection.Backward);
        Check(!tail.IsEmpty && tail.Top >= -1 && tail.Bottom <= reader.ActualHeight + 1 && ScreenX(tail, reader),
            $"preview line end is reachable vertically ({tail}; reader {reader.ActualWidth}×{reader.ActualHeight})");

        static bool ScreenX(Rect box, RichTextBox view) => box.Left >= -1 && box.Right <= view.ViewportWidth + 1;
    }

    private static TextPointer FindRun(RichTextBox reader, string value, bool first)
    {
        TextPointer? result = null;
        for (var pointer = reader.Document.ContentStart; pointer is not null;
             pointer = pointer.GetNextContextPosition(LogicalDirection.Forward))
        {
            if (pointer.GetAdjacentElement(LogicalDirection.Forward) is not Run run)
                continue;
            int offset = first ? run.Text.IndexOf(value, StringComparison.Ordinal) : run.Text.LastIndexOf(value, StringComparison.Ordinal);
            if (offset < 0)
                continue;
            result = run.ContentStart.GetPositionAtOffset(offset + (first ? 0 : value.Length));
            if (first)
                break;
        }
        return result ?? throw new InvalidOperationException("Missing visible marker " + value);
    }

    private static void CheckLargeMarginsAndPages(MainWindow window, WritingDatabase db, Dictionary<string, SearchResult> results)
    {
        var store = new ThemeStore(db);
        store.EnsureFiles();
        var theme = ThemeStore.Preset("light").Configuration with
        {
            Name = "大留白点验", Id = "width-regression", Margins = new(90, 120, 90, 120)
        };
        store.Save(new(theme, null));
        ApplyTheme(window, theme.Id);
        window.Width = 480;
        window.Height = 420;
        foreach (var (board, kind, navigation) in new[] {
            ("Diary", "diary", "NewEntryButton"), ("Blog", "blog", "NewArticleButton"),
            ("Novel", "chapter", "NewChapterButton"), ("Poetry", "poem", "NewPoemButton") })
        {
            Check(window.OpenFound(results[kind]), board + " opens with large margins");
            var page = (FrameworkElement)((ContentControl)window.FindName(board + "Host")).Content;
            var scroll = (ScrollViewer)window.FindName(board + "Scroll");
            var editor = Editor(page);
            window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(window.UpdateLayout));
            editor.BeginEdit();
            window.UpdateLayout();
            Check(Near(editor.Source.ActualWidth, editor.Reader.ActualWidth) &&
                editor.Reader.TranslatePoint(new Point(editor.Reader.ActualWidth, 0), scroll).X <= scroll.ViewportWidth + 1,
                board + " both panes are fully inside narrow custom theme");
            WaitFor(() => Rendered(editor).Contains(Url), board + " narrow preview");
            CheckWrapping(window, editor, Url, "URLEND");
            var nav = (Button)page.FindName(navigation);
            nav.BringIntoView();
            window.UpdateLayout();
            var origin = nav.TranslatePoint(new Point(), scroll);
            Check(nav.IsVisible && nav.IsEnabled && origin.X >= -1 && origin.X + nav.ActualWidth <= scroll.ViewportWidth + 1 &&
                origin.Y >= -1 && origin.Y + nav.ActualHeight <= scroll.ViewportHeight + 1, board + " narrow navigation reachable");
            Console.WriteLine($"{board} 480×420 custom margins 120/90, view={scroll.ViewportWidth:F1}, panes={editor.Source.ActualWidth:F1}/{editor.Reader.ActualWidth:F1}, navigation reachable");

            if (kind != "chapter")
                continue;
            editor.Source.Text = string.Concat(Enumerable.Repeat(Word + "\n\n", 34)) + "FLIPEND";
            editor.Source.CaretIndex = 0;
            var next = (Button)editor.FindName("NextPage");
            WaitFor(() => next.IsVisible && next.IsEnabled, "long chapter displays page controls");
            double width = editor.Reader.ActualWidth;
            Click(editor, "NextPage");
            WaitFor(() => Rendered(editor).Contains("FLIPEND"), "last page visible");
            Check(Near(width, editor.Reader.ActualWidth) && Near(editor.Reader.Document.PageWidth, editor.Reader.ViewportWidth),
                "pagination preserves pane and current text viewport");
            editor.Source.Text = Url;
        }
    }
}
