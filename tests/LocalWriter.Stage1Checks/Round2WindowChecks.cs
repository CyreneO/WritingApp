using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;

namespace LocalWriter.Stage1Checks;

internal static class Round2WindowChecks
{
    private const string Body = "## 夜行\n\n路过**石桥**。\n\n- 带伞\n- 记下水声\n\n> 水声 *很轻*\n\n`明灯`\n\n```\n短代码𠮷\n```\n\n[桥边](https://example.invalid/) ![桥边照片](https://example.invalid/a.png)\n\n<script>普通文字</script>";

    internal static void Run(WritingDatabase database, string directory)
    {
        var diary = new DiaryStore(database);
        var day = DateOnly.FromDateTime(DateTime.Today);
        var note = diary.Save(diary.Create(day) with { Title = "**雨夜**", Body = Body });
        var old = diary.Save(diary.Create(day) with { Title = "旧稿", Body = "# 旧稿\n\n**原样**", Format = WorkBodyFormat.PlainText });
        var blog = new BlogStore(database);
        blog.Save(blog.Create(null) with { Title = "**雨夜**", Body = Body });
        var novels = new NovelStore(database);
        var book = novels.CreateBook(NovelColumn.Ai, "山路");
        novels.Save(novels.CreateChapter(book.Id) with { Title = "**雨夜**", Body = Body });
        var poetry = new PoetryStore(database);
        var poem = poetry.Save(PoetryStore.NewDraft(PoetryStore.DefaultCollectionId) with
        {
            Title = "**雨夜**", Body = Body + "\r\n雨落檐前\r\n\r\n\r\n  月过山门  ", Layout = PoemLayout.Indented
        });
        var library = new LibraryStore(database);
        var window = new MainWindow(database);
        window.Show();
        try
        {
            var results = Find(library, "石桥");
            Check(results.Count == 4, "4 board source hits");
            foreach (var hit in results)
            {
                var editor = Open(window, hit);
                WaitFor(() => Rendered(editor).Contains("桥边照片"), "render Markdown in " + hit.Address.Kind);
                Check(!editor.Source.IsVisible && Rendered(editor).Contains("路过石桥") &&
                    !Rendered(editor).Contains("https://") && Rendered(editor).Contains("普通文字"),
                    "safe reading view in " + hit.Address.Kind);
                if (hit.Address.Kind != "poem")
                {
                    var blocks = editor.Reader.Document.Blocks;
                    Check(blocks.OfType<Paragraph>().First().FontWeight == FontWeights.SemiBold &&
                        blocks.OfType<System.Windows.Documents.List>().Count() == 1 &&
                        blocks.OfType<Section>().Count() == 1 && blocks.OfType<Paragraph>()
                            .Any(p => p.FontFamily.Source == "Consolas"), "headings, lists, quote and code blocks");
                }
                Check(Rendered(editor).Contains("短代码𠮷"), "Unicode in code");
                editor.BeginEdit();
                Check(editor.IsEditing && editor.Source.IsVisible, "edit has two panes");
                editor.Source.Text += "\r\n\r\n已确认的末句。";
                WaitFor(() => Rendered(editor).Contains("已确认的末句。"), "live preview updates");
                Click(editor, "ReadButton");
                Check(library.ReadExport(hit.Address.Id).Body.EndsWith("已确认的末句。"), "reading transition flushes source");
            }

            var editorDiary = Open(window, Find(library, "石桥").Single(hit => hit.Address.Id == note.Id));
            WaitFor(() => HasMarkedRun(editorDiary, "石桥"), "reading highlights a mapped source match");
            Check(!editorDiary.Source.IsVisible, "mapped result uses reader");
            Open(window, Find(library, "**").Single(hit => hit.Address.Id == old.Id));
            WaitFor(() => Rendered(editorDiary).Contains("**原样**"), "legacy literal reading");
            editorDiary.BeginEdit();
            WaitFor(() => Rendered(editorDiary).Contains("原样") && !Rendered(editorDiary).Contains("**原样**"), "optional conversion preview");
            Check(editorDiary.Source.IsReadOnly, "convert requires confirmation");
            Click(editorDiary, "CancelButton");
            Check(diary.ReadDay(day).Single(item => item.Id == old.Id) == old, "cancel keeps old draft and metadata");
            editorDiary.BeginEdit();
            Click(editorDiary, "AcceptButton");
            Check(diary.ReadDay(day).Single(item => item.Id == old.Id) is { Format: WorkBodyFormat.Markdown } changed &&
                changed.Body == old.Body, "explicit format change commits with exact original text");
            var hidden = diary.Save(diary.Create(day) with { Title = "符号测试", Body = "路过**石桥**。" });
            Open(window, Find(library, "**").Single(hit => hit.Address.Id == hidden.Id));
            WaitFor(() => editorDiary.Source.SelectedText == "**", "hidden syntax mapped to source");
            Check(editorDiary.Source.IsReadOnly, "inspecting search source does not edit");
            var onlyTitle = diary.Save(diary.Create(day) with { Title = "**独有标题**", Body = "没有命中" });
            Open(window, Find(library, "独有标题").Single(hit => hit.Address.Id == onlyTitle.Id));
            var page = Page(window, "Diary");
            WaitFor(() => ((TextBox)page.FindName("EntryTitle")).SelectedText == "独有标题", "title match in unchanged display text");

            var savedPoem = library.ReadExport(poem.Id);
            var exporter = new MarkdownExporter(library);
            string output = Path.Combine(directory, "原稿导出.md");
            exporter.WriteOne(savedPoem, output, overwrite: false);
            Check(File.ReadAllText(output).EndsWith(savedPoem.Body, StringComparison.Ordinal) &&
                savedPoem.Body.Contains("\r\n\r\n\r\n  月过山门  "), "original Markdown including empty lines exported");

            var chapter = results.Single(hit => hit.Address.Kind == "chapter");
            var current = Open(window, chapter);
            current.BeginEdit();
            const int paragraphs = 2500;
            string longBody = string.Concat(Enumerable.Repeat("长文段落 **灯火**𠮷。\n\n", paragraphs));
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            current.Source.Text = longBody + "旧预览";
            current.Source.Text = longBody + "长文末句";
            var other = novels.Save(novels.CreateChapter(book.Id) with { Title = "另一章节", Body = "新预览对应另一章" });
            Open(window, Find(library, "新预览").Single(hit => hit.Address.Id == other.Id));
            WaitFor(() => Rendered(current).Contains("新预览对应另一章"), "latest chapter render");
            Check(novels.ReadChapter(book.Id, chapter.Address.Id).Body.EndsWith("长文末句") &&
                !Rendered(current).Contains("旧预览"), "switch flushes chapter and rejects stale preview");
            Console.WriteLine($"PASS four native renderers, offline links and images, explicit conversion, search and UTF-8 export. Edited {longBody.Length} UTF-16 units and switched chapters in {elapsed.Elapsed.TotalMilliseconds:F0} ms.");
        }
        finally { window.Close(); }
    }

    internal static void ApplyTheme(MainWindow window, string id)
    {
        Click(window, "ThemeButton");
        var library = (ThemeLibraryWindow)window.ActivePage!;
        var list = (ListBox)library.FindName("ThemeList");
        list.SelectedItem = list.Items.OfType<ThemeLibraryWindow.Item>().Single(item => item.Theme.SelectionId == id);
        Click(library, "ApplyButton");
        Check(window.ActiveThemeId == id, "selected theme from library " + id);
    }

    internal static MarkdownEditor Editor(FrameworkElement page) => (MarkdownEditor)page.FindName("WorkEditor");

    internal static string Rendered(MarkdownEditor editor) =>
        new TextRange(editor.Reader.Document.ContentStart, editor.Reader.Document.ContentEnd).Text;

    internal static bool HasMarkedRun(MarkdownEditor editor, string text)
    {
        var brush = editor.FindResource("SearchMarkBrush");
        var pointer = editor.Reader.Document.ContentStart;
        while (pointer is not null)
        {
            if (pointer.GetAdjacentElement(LogicalDirection.Forward) is Run run && run.Text == text && Equals(run.Background, brush))
                return true;
            pointer = pointer.GetNextContextPosition(LogicalDirection.Forward);
        }
        return false;
    }

    private static IReadOnlyList<SearchResult> Find(LibraryStore store, string term) => store.Search(null, term, default);

    private static MarkdownEditor Open(MainWindow window, SearchResult result)
    {
        Check(window.OpenFound(result), "open correct search result");
        return Editor(Page(window, result.Address.Kind switch
        {
            "diary" => "Diary",
            "blog" => "Blog",
            "chapter" => "Novel",
            _ => "Poetry"
        }));
    }

    private static FrameworkElement Page(MainWindow window, string board) =>
        (FrameworkElement)((ContentControl)window.FindName(board + "Host")).Content;

    internal static void Click(FrameworkElement host, string name) =>
        ((Button)host.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    internal static void WaitFor(Func<bool> condition, string context)
    {
        if (condition())
            return;
        var frame = new DispatcherFrame();
        long timeout = Environment.TickCount64 + 5000;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        timer.Tick += (_, _) =>
        {
            if (condition() || Environment.TickCount64 >= timeout)
                frame.Continue = false;
        };
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        Check(condition(), context);
    }

    internal static void Check(bool condition, string context)
    {
        if (!condition)
            throw new InvalidOperationException("Verification failed: " + context);
    }
}
