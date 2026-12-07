using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LocalWriter;

namespace LocalWriter.Stage1Checks;

internal static class Stage6Checks
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private const string PoemText = "雨落簷前𠮷\r\n\r\n\r\n  山雨 綿綿  \r\n100%";

    internal static void Run(WritingDatabase database, string path)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var diary = new DiaryStore(database);
        var entry = diary.Save(diary.Create(today) with { Title = "山雨/驿站", Body = "寫日記。100%" });
        diary.Save(diary.Create(today) with { Title = "山雨/驿站", Body = "同名日記" });
        diary.SaveEvent(today.AddDays(2), null, "只有事件𠮷");
        var blog = new BlogStore(database);
        var category = blog.SaveCategory(null, "旅/記");
        var post = BlogPriorityChecks.SeedLegacy(database, "CON.txt", "山雨；百分號100%_正斜線/。再寫山雨。", 3, category.Id);
        BlogPriorityChecks.SeedLegacy(database, "筆記/草", "左斜線", 2);
        BlogPriorityChecks.SeedLegacy(database, "筆記\\草", "右斜線", 2);
        var novel = new NovelStore(database);
        var mountain = novel.CreateBook(NovelColumn.Personal, "AUX.txt");
        var valley = novel.CreateBook(NovelColumn.Personal, "谷路");
        var duplicate = novel.CreateBook(NovelColumn.Personal, "AUX.txt");
        var moved = novel.Save(novel.CreateChapter(mountain.Id) with { Title = "山雨", Body = "甲章正文" });
        var front = novel.Save(novel.CreateChapter(mountain.Id) with { Title = "起點", Body = "首章正文" });
        novel.MoveChapter(mountain.Id, front.Id, moved.Id, -1);
        var other = novel.Save(novel.CreateChapter(valley.Id) with { Title = "山雨", Body = "乙章正文" });
        novel.Save(novel.CreateChapter(duplicate.Id) with { Title = "山雨", Body = "同名書中的章" });
        var poetry = new PoetryStore(database);
        var collection = poetry.SaveCollection(null, "LPT1.詩集");
        var poem = poetry.Save(PoetryStore.NewDraft(collection.Id) with
        {
            Title = "山門", Body = PoemText, Genre = PoemGenre.Classical, Layout = PoemLayout.Indented, IsFavorite = true
        });
        database.Initialize();
        var library = new LibraryStore(database);
        Ensure(library.ReadTags(poem.Id).Length == 0 && poetry.ReadPoem(poem.Id).Body == PoemText, "version 5 migration keeps poem and starts without tags");
        library.WriteTags(post.Id, new[] { "博客", "共用" });
        library.WriteTags(poem.Id, new[] { " 共用 ", "詩詞、山水", "詩詞、山水", "" });
        var independent = new LibraryStore(new WritingDatabase(path));
        Ensure(independent.ReadTags(poem.Id).SequenceEqual(new[] { "共用", "詩詞、山水" }) &&
            independent.ReadTags(post.Id).Length == 2, "tag persistence and deduplication");

        var all = library.Search(null, "山雨", default);
        Ensure(all.Count == 7 && library.Search("diary", "山雨", default).Count == 2 &&
            library.Search("blog", "山雨", default).Single().Address.Id == post.Id &&
            library.Search("poem", "山雨", default).Single().Address.Id == poem.Id, "scope searches titles and bodies");
        Ensure(all.Single(hit => hit.Address.Id == moved.Id).Address.Context.Contains("AUX.txt") &&
            all.Single(hit => hit.Address.Id == other.Id).Address.Context.Contains("谷路"), "identical chapter titles have book context");
        Ensure(library.Search(null, "雨", default).Count == all.Count &&
            library.Search(null, "%", default).Select(hit => hit.Address.Id).ToHashSet().SetEquals(new[] { entry.Id, post.Id, poem.Id }) &&
            library.Search(null, "%_", default).Single().Address.Id == post.Id &&
            library.Search(null, "𠮷", default).Single().Address.Id == poem.Id, "single Han, literal percent, underscore and supplementary Unicode");
        var excerpt = library.Search("poem", "%", default).Single().Summary;
        Ensure(excerpt.Ranges.Count == 1 && excerpt.Text.Substring(excerpt.Ranges[0].Start, excerpt.Ranges[0].Length) == "%",
            "summary highlights exact literal span");
        var shortExcerpt = library.Search("poem", "山雨", default).Single().Summary;
        Ensure(!shortExcerpt.Text.Contains('\n') &&
            shortExcerpt.Text.Substring(shortExcerpt.Ranges[0].Start, shortExcerpt.Ranges[0].Length) == "山雨",
            "blank lines do not hide the matching part of a summary");
        CheckWindows(database, library, all, entry.Id, post.Id, moved.Id, poem.Id);
        Console.WriteLine("PASS scope, Chinese and symbols, four editor locations, canceled stale search and isolated tags");

        string parent = Path.Combine(Path.GetDirectoryName(path)!, "exports");
        Directory.CreateDirectory(parent);
        var exporter = new MarkdownExporter(library);
        var work = library.ReadExport(poem.Id);
        string single = Path.Combine(parent, "单篇.md");
        exporter.WriteOne(work, single, false);
        string markdown = File.ReadAllText(single, Utf8);
        Ensure(markdown.EndsWith("\n\n" + PoemText, StringComparison.Ordinal) &&
            markdown.Contains("  - 共用\n  - 詩詞、山水\n") && markdown.Contains("排版：左侧缩进") &&
            markdown.Contains("体裁：古体诗") && markdown.Contains("收藏：是") && !markdown.Contains("<mark"),
            "UTF-8 exact poem body, metadata and independent tags with no highlight");
        Ensure(!File.ReadAllBytes(single).AsSpan().StartsWith(Utf8Bom), "UTF-8 without BOM");

        var first = exporter.WriteAll(parent);
        var second = exporter.WriteAll(parent);
        Ensure(first != second && first.Works == 10 && second.Works == 10 && first.Lists == 1 &&
            Directory.GetFiles(first.Root, "*.md", SearchOption.AllDirectories).Length == 11 &&
            Directory.GetFiles(second.Root, "*.md", SearchOption.AllDirectories).Length == 11, "two complete, separate exports");
        var diaries = Directory.GetFiles(Path.Combine(first.Root, "日记"), "山雨_驿站--*.md");
        Ensure(diaries.Length == 2 && diaries.All(file => File.ReadAllText(file).StartsWith("# 山雨/驿站")), "same titles get stable IDs and keep original slash");
        string events = File.ReadAllText(Path.Combine(first.Root, "日记", "日期事件.md"), Utf8);
        Ensure(events.Contains($"{today.AddDays(2):yyyy-MM-dd} · 只有事件𠮷"), "events with no diary also exported");
        var blogFiles = Directory.GetFiles(Path.Combine(first.Root, "博客"), "*.md");
        Ensure(blogFiles.Length == 3 && blogFiles.Count(file => Path.GetFileName(file).StartsWith("筆記_草--")) == 2 &&
            blogFiles.Any(file => Path.GetFileName(file).StartsWith("_CON.txt--") &&
                File.ReadAllText(file).Contains("优先级：0\n- 类别：旅/記")), "reserved and sanitized duplicate names");
        var books = Directory.GetDirectories(Path.Combine(first.Root, "小说", "本人创作"), "_AUX.txt--*");
        Ensure(books.Length == 2 && books.Any(book => Directory.GetFiles(book, "0001-起點--*.md").Length == 1 &&
            Directory.GetFiles(book, "0002-山雨--*.md").Length == 1), "book ID folders and actual chapter order");
        var poemFolders = Directory.GetDirectories(Path.Combine(first.Root, "诗歌"), "_LPT1.詩集--*");
        Ensure(poemFolders.Length == 1 && File.ReadAllText(Directory.GetFiles(poemFolders[0]).Single(), Utf8) == markdown,
            "poetry collection folder and byte-identical individual file");
        try
        {
            exporter.WriteOne(work with { Body = "\uD800" }, single, true);
            throw new InvalidOperationException("invalid UTF-8 fixture should fail");
        }
        catch (ExportFailure ex)
        {
            Ensure(ex.FailedPath == single && ex.Report.Works == 0 && File.ReadAllText(single, Utf8) == markdown &&
                Directory.GetFiles(parent, "*.tmp").Length == 0, "failed export reports location, amount and preserves the destination");
        }
        try
        {
            exporter.WriteAll(single);
            throw new InvalidOperationException("invalid parent should fail");
        }
        catch (ExportFailure ex)
        {
            Ensure(ex.Report.Works == 0 && ex.FailedPath.StartsWith(single, StringComparison.OrdinalIgnoreCase), "batch failure identifies failed path and completed count");
        }
        Console.WriteLine("PASS single UTF-8 round trip, two batches of 10 works plus one event list, safe names and failure reporting");
        CheckPerformance(database, library, mountain.Id);
    }

    private static void CheckWindows(WritingDatabase database, LibraryStore store, IReadOnlyList<SearchResult> hits,
        Guid diary, Guid blog, Guid chapter, Guid poem)
    {
        var window = new MainWindow(database);
        window.Show();
        try
        {
            foreach (var (id, board, field) in new[] {
                (diary, "Diary", "EntryTitle"), (blog, "Blog", "ArticleBody"), (chapter, "Novel", "ChapterTitle"), (poem, "Poetry", "PoemBody") })
            {
                Ensure(window.OpenFound(hits.Single(hit => hit.Address.Id == id)), "open " + board);
                window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(window.UpdateLayout));
                var page = (FrameworkElement)((ContentControl)window.FindName(board + "Host")).Content;
                var editor = Round2WindowChecks.Editor(page);
                var box = (TextBox)page.FindName(field);
                if (field.EndsWith("Title", StringComparison.Ordinal))
                    Round2WindowChecks.WaitFor(() => box.SelectedText == "山雨", "title selection " + board);
                else
                    Round2WindowChecks.WaitFor(() => Round2WindowChecks.Rendered(editor).Contains("山雨") &&
                        !editor.Source.IsVisible, "reading text and active view " + board);
            }

            Click(window, "TagsButton");
            var tagForm = (ScrollViewer)window.ActivePage!;
            var panel = (Panel)tagForm.Content;
            panel.Children.OfType<TextBox>().Single().Text = "共用\r\n詩詞、山水\r\n新標籤";
            var confirm = panel.Children.OfType<StackPanel>().Single().Children.OfType<Button>().Single(button => button.IsDefault);
            confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Await(() => store.ReadTags(poem).Length == 3);
            Ensure(store.ReadTags(blog).Length == 2, "shared tag form only edits open poem");
            store.WriteTags(poem, new[] { "共用", "詩詞、山水" });

            var input = (TextBox)window.FindName("TopSearchInput");
            input.Text = "山雨";
            var search = (SearchWindow)((ContentControl)window.FindName("SearchHost")).Content;
            var allBoards = (CheckBox)search.FindName("AllBoards");
            var rows = (ListBox)search.FindName("Results");
            input.Text = "山雨";
            Await(() => rows.Items.Count == 1);
            Ensure(allBoards.IsChecked == false, "search opens in current board");
            allBoards.IsChecked = true;
            Await(() => rows.Items.Count == hits.Count);
            rows.SelectedItem = rows.Items.OfType<SearchResult>().Single(hit => hit.Address.Id == blog);
            Click(search, "OpenButton");
            Ensure(!search.IsVisible && ((FrameworkElement)window.FindName("BlogShell")).IsVisible, "search row opens original board");

            using var release = new ManualResetEventSlim(false);
            bool started = false;
            CancellationToken old = default;
            var concurrency = new SearchWindow((board, term, token) =>
            {
                if (term == "舊")
                {
                    old = token;
                    Volatile.Write(ref started, true);
                    release.Wait(TimeSpan.FromSeconds(6));
                    return hits;
                }
                return store.Search(board, term, token);
            }, _ => true);
            try
            {
                concurrency.ShowFor(null);
                var changing = (TextBox)concurrency.FindName("SearchInput");
                var visible = (ListBox)concurrency.FindName("Results");
                changing.Text = "舊";
                Await(() => Volatile.Read(ref started));
                changing.Text = "%_";
                Await(() => visible.Items.Count == 1);
                Ensure(old.IsCancellationRequested, "new search cancels older query");
                release.Set();
                Pump(260);
                Ensure(visible.Items.Cast<SearchResult>().Single().Term == "%_", "even a late response cannot replace the last query");
            }
            finally
            {
                release.Set();
                concurrency.StopAndDrain();
            }
        }
        finally
        {
            window.Close();
        }
    }

    private static void CheckPerformance(WritingDatabase database, LibraryStore store, Guid book)
    {
        const int posts = 2400;
        const int chapters = 8;
        string article = new('文', 6200);
        string longChapter = new('長', 300000);
        const string key = "性能收束%";
        using (var connection = database.OpenConnection())
        using (var transaction = connection.BeginTransaction())
        using (var work = connection.CreateCommand())
        using (var link = connection.CreateCommand())
        {
            work.Transaction = transaction;
            link.Transaction = transaction;
            work.CommandText = """
                INSERT INTO works (id,kind,title,body,created_utc,modified_utc)
                VALUES ($id,$kind,'測試內容',$body,'2026-01-01','2026-01-01');
                """;
            var id = work.Parameters.Add("$id", Microsoft.Data.Sqlite.SqliteType.Text);
            var kind = work.Parameters.Add("$kind", Microsoft.Data.Sqlite.SqliteType.Text);
            var body = work.Parameters.Add("$body", Microsoft.Data.Sqlite.SqliteType.Text);
            for (int i = 0; i < posts + chapters; i++)
            {
                id.Value = Guid.NewGuid().ToString();
                bool isChapter = i >= posts;
                kind.Value = isChapter ? "chapter" : "blog";
                body.Value = i == posts + chapters - 1 ? longChapter + key : isChapter ? longChapter : article;
                work.ExecuteNonQuery();
                link.CommandText = isChapter
                    ? "INSERT INTO novel_chapters (work_id,book_id,position) VALUES ($id,$book,$pos);"
                    : "INSERT INTO blog_entries (work_id) VALUES ($id);";
                link.Parameters.Clear();
                link.Parameters.AddWithValue("$id", id.Value);
                if (isChapter)
                {
                    link.Parameters.AddWithValue("$book", book.ToString());
                    link.Parameters.AddWithValue("$pos", i + 1);
                }
                link.ExecuteNonQuery();
            }
            transaction.Commit();
        }
        using var scan = database.OpenConnection();
        using var count = scan.CreateCommand();
        count.CommandText = "SELECT count(*), sum(length(CAST(body AS BLOB))) FROM works;";
        using var totals = count.ExecuteReader();
        totals.Read();
        long works = totals.GetInt64(0), bytes = totals.GetInt64(1);
        totals.Close();
        var stopwatch = Stopwatch.StartNew();
        Ensure(store.Search(null, key, default).Count == 1, "large corpus main scan");
        long scanMs = stopwatch.ElapsedMilliseconds;

        var owner = new MainWindow(database);
        owner.Show();
        bool largeQueryStarted = false;
        var search = new SearchWindow((board, term, token) =>
        {
            if (term == "文")
                Volatile.Write(ref largeQueryStarted, true);
            return store.Search(board, term, token);
        }, owner.OpenFound);
        try
        {
            search.ShowFor(null);
            var input = (TextBox)search.FindName("SearchInput");
            var rows = (ListBox)search.FindName("Results");
            input.Text = "文";
            Await(() => Volatile.Read(ref largeQueryStarted));
            foreach (string term in new[] { "山", "不存在", "𠮷", "性能收" })
            {
                input.Text = term;
                Pump(85);
            }
            stopwatch.Restart();
            input.Text = key;
            Await(() => rows.Items.Count == 1 && rows.Items.OfType<SearchResult>().First().Term == key);
            long uiMs = stopwatch.ElapsedMilliseconds;
            Click(search, "OpenButton");
            owner.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(owner.UpdateLayout));
            var novel = (FrameworkElement)((ContentControl)owner.FindName("NovelHost")).Content;
            Round2WindowChecks.WaitFor(() => Round2WindowChecks.HasMarkedRun(Round2WindowChecks.Editor(novel), key),
                "large chapter opens and highlights final keyword in reading view");
            Console.WriteLine($"PASS performance: {works} works, {bytes} UTF-8 body bytes, direct scan {scanMs} ms, last typed keyword to UI {uiMs} ms");
        }
        finally
        {
            search.StopAndDrain();
            owner.Close();
        }
    }

    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];
    private static void Click(FrameworkElement root, string name) => ((Button)root.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Await(Func<bool> condition)
    {
        long until = Environment.TickCount64 + 8000;
        while (!condition() && Environment.TickCount64 < until)
            Pump(25);
        Ensure(condition(), "waiting for background search");
    }

    private static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void Ensure(bool passed, string failure)
    {
        if (!passed)
            throw new InvalidOperationException(failure);
    }
}
