using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static LocalWriter.Stage1Checks.Round2WindowChecks;

namespace LocalWriter.Stage1Checks;

internal static class FifthRevisionChecks
{
    private static readonly DateOnly Day = Round2LegacyFixture.WritingDay;

    internal static void Seed(string previous, string output)
    {
        Directory.CreateDirectory(output);
        var database = new WritingDatabase(Path.Combine(output, "原始样本", "writing.db"));
        var backups = new DatabaseBackups(database);
        backups.OpenAndUpgrade();
        using (var prepared = backups.PrepareRestore(previous))
            backups.Restore(prepared, () => { });
        foreach (string kind in new[] { "diary", "chapter", "poem" })
            database.SetMarkdownEnabled(kind, false);
        var diary = new DiaryStore(database);
        diary.Create(new DateOnly(2024, 3, 12));
        var result = diary.SaveAnnualEvent(new(2026, 3, 12), "旧年度纪念");
        var info = backups.Backup(Path.Combine(output, "1.2.0-原始备份.db"), false);
        File.WriteAllBytes(Path.Combine(output, "1.2.0-原始清单.json"), FourthRevisionChecks.Snapshot(database));
        Console.WriteLine($"BASELINE {typeof(App).Assembly.GetName().Version} SQLite {info.Version} {info.Summary}, annual: {result.Added}");
    }

    internal static void Run(WritingDatabase database, string scratch, string previous, string evidence)
    {
        Directory.CreateDirectory(evidence);
        using var network = new Stage7Checks.NetworkEvents();
        var backups = new DatabaseBackups(database);
        backups.OpenAndUpgrade();
        using (var prepared = backups.PrepareRestore(Path.Combine(previous, "1.2.0-原始备份.db")))
            backups.Restore(prepared, () => { });
        Check(File.ReadAllBytes(Path.Combine(previous, "1.2.0-原始清单.json")).AsSpan()
            .SequenceEqual(FourthRevisionChecks.Snapshot(database)), "rows, UTC times, ids, links, order, favorites, custom image and events match the old package");
        Check(database.ReadSavePreference() == new SavePreference(true, 2) &&
            database.MarkdownEnabled("blog") && !database.MarkdownEnabled("diary") &&
            !database.MarkdownEnabled("chapter") && !database.MarkdownEnabled("poem"), "missing save settings default without changing module choices");
        var store = new LibraryStore(database);
        var window = new MainWindow(database);
        window.Show();
        try
        {
            CheckLabels(database, store, window, scratch, evidence);
            CheckSaving(database, store, window, scratch);
            CheckRoutes(database, window, evidence);
        }
        finally
        {
            window.DecideDraft = () => DraftDecision.Discard;
            window.Close();
        }
        Check(network.RequestEvents == 0, "no managed outbound HTTP, DNS or socket connection events");
        Console.WriteLine("PASS 1.2.0 baseline preserves data and old settings; network events: 0");
    }

    private static void CheckLabels(WritingDatabase db, LibraryStore library, MainWindow window, string scratch, string evidence)
    {
        var diary = new DiaryStore(db);
        var legacy = diary.ReadDay(Day).Single(work => work.Title == "车次日记");
        Check(library.ReadTags(legacy.Id).Contains("旅途") && library.Search(null, "旅途", default).Count == 0 &&
            library.Search(null, "原样", default).Any(item => item.Address.Id == legacy.Id), "invisible diary tag and visible original body");
        var chapters = library.Search("chapter", "起点", default);
        Check(chapters.Count >= 2 && library.Search(null, "第一本", default).All(hit => hit.Address.Kind != "chapter"),
            "chapter titles and bodies remain searchable, historical label excluded");
        try
        {
            library.WriteTags(legacy.Id, ["越权修改"]);
            throw new Exception("legacy tag accepted a write");
        }
        catch (InvalidOperationException) { }
        var exporter = new MarkdownExporter(library);
        string target = Path.Combine(scratch, "旧稿输出.md");
        exporter.WriteOne(library.ReadExport(legacy.Id), target, false);
        Check(File.ReadAllText(target).Contains("旅途"), "export retains hidden historical label");
        diary.SaveEvent(Day, null, "旅途");
        Check(diary.ReadMarks(Day, Day)[Day].Events.Contains("旅途"), "date event independent of work labels");

        const string query = "桥%";
        var blog = new BlogStore(db);
        var group = blog.SaveCategory(null, "第五轮分类");
        var exact = blog.Save(blog.Create(group.Id) with { Title = query, Body = "桥% 同时有正文" });
        var prefix = blog.Save(blog.Create(group.Id) with { Title = $"{query}前缀" });
        var contains = blog.Save(blog.Create(null) with { Title = $"中间有{query}" });
        var tag = blog.Save(blog.Create(group.Id) with { Title = "标签候选", Body = "可点击打开" });
        var body = blog.Save(blog.Create(group.Id) with { Title = "正文候选", Body = $"正文含 {query} 字面符号" });
        library.WriteTags(tag.Id, [$"单独{query}标签", "主题甲"]);
        library.WriteTags(exact.Id, ["主题甲"]);
        var poems = new PoetryStore(db);
        var poem = poems.Save(poems.CreateDraft(PoetryStore.DefaultCollectionId) with { Title = "同标签诗作", Genre = PoemGenre.Ci });
        library.WriteTags(poem.Id, ["主题甲"]);
        Check(blog.ReadRows(group.Id, "主题甲").Select(row => row.Id).ToHashSet().SetEquals([tag.Id, exact.Id]) &&
            poems.ReadRows(poem.CollectionId, true, PoemGenre.Ci, "主题甲").Single().Id == poem.Id,
            "tag filter composes with blog category and poetry collection/genre");
        Check(library.Search(null, query, default).Select(hit => hit.Address.Id)
            .SequenceEqual([exact.Id, prefix.Id, contains.Id, tag.Id, body.Id]),
            "exact, prefix, contains, tag, body order, literal percent and deduplication");
        Check(window.OpenFound(library.Search("blog", "标签候选", default).Single()), "source work");
        var origin = Page(window, "Blog");
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        window.UpdateLayout();
        var input = TopSearch(window);
        Check(input.ActualWidth > 48 && Window.GetWindow(origin) == window, "search usable at smallest width");
        input.Text = query;
        var search = Search(window);
        var rows = (ListBox)search.FindName("Results");
        WaitFor(() => rows.Items.Count == 5, "live search suggestions");
        Round2ThemeChecks.SaveImage(window, evidence, "02-最小窗口搜索候选.png");
        rows.SelectedItem = rows.Items.Cast<SearchResult>().Single(row => row.Address.Id == tag.Id);
        Click(search, "OpenButton");
        Check(!ReferenceEquals(origin, Page(window, "Blog")) && ((FrameworkElement)window.FindName("BlogShell")).IsVisible,
            "candidate opens in main work area");
        WaitFor(() => ((ItemsControl)Editor(Page(window, "Blog")).FindName("WorkTags")).Items.Cast<SearchTag>()
            .Any(chip => chip.Label.Ranges.Count > 0), "only-tag hit displays marked badge");
        Click(window, "BackFromBlog");
        WaitFor(() => rows.Items.Count == 5, "back restores query results");
        Check(ReferenceEquals(origin, Page(window, "Blog")) && input.Text == query &&
            (rows.SelectedItem as SearchResult)?.Address.Id == tag.Id && window.OwnedWindows.Count == 0,
            "two-step return preserves source board, selection and query in one native window");
        input.Text = "词将被替换";
        input.Text = " ";
        input.Clear();
        WaitFor(() => !search.IsVisible, "clear hides suggestions");
        Check(rows.Items.Count == 0, "stale suggestions do not reappear");
        window.Width = 1180;
        window.Height = 760;
        Console.WriteLine("PASS scoped labels, legacy metadata/export, ranking, literal percent, narrow candidates and two-step return");
    }

    private static void CheckSaving(WritingDatabase db, LibraryStore library, MainWindow window, string scratch)
    {
        var auto = new BlogStore(db);
        var post = auto.Save(auto.Create(null) with { Title = "周期保存稿", Body = "最初已保存" });
        Check(window.OpenFound(library.Search(null, post.Title, default).Single()), "open auto test work");
        var editor = Editor(Page(window, "Blog"));
        editor.BeginEdit();
        var clock = Stopwatch.StartNew();
        var snapshots = new HashSet<string>();
        for (int i = 0; clock.ElapsedMilliseconds < 4600; i++)
        {
            editor.Source.Text = $"持续输入 {i} 𠮷";
            Pump(125);
            var current = auto.ReadArticle(post.Id);
            if (current.Body != post.Body)
                snapshots.Add(current.Body);
        }
        Check(snapshots.Count >= 2 && !snapshots.Contains(editor.Source.Text), "continuous input writes at least two intermediate versions");

        Check(window.TrySetSavePreference(new(false, 2)), "switch while unsaved without flushing");
        string persisted = auto.ReadArticle(post.Id).Body;
        editor.Source.Text = "手动编辑暂存𠮷";
        TopSearch(window).Text = "桥";
        Pump(2450);
        Check(auto.ReadArticle(post.Id).Body == persisted, "manual time and search preserve stored version");
        TopSearch(window).Clear();
        window.DecideDraft = () => DraftDecision.Cancel;
        Click(window, "BackFromBlog");
        Check(editor.Source.Text == "手动编辑暂存𠮷" && editor.IsEditing, "cancel departure retains edit pane and draft");
        window.DecideSnapshot = () => DraftDecision.Discard;
        string before = Path.Combine(scratch, "手动备份.db");
        var backup = window.Dispatcher.InvokeAsync(() => window.BackupTo(before)).Task.Unwrap();
        WaitFor(() => backup.IsCompleted, "manual saved-version backup");
        Check(backup.GetAwaiter().GetResult() is not null &&
            new BlogStore(new WritingDatabase(before)).ReadArticle(post.Id).Body == persisted &&
            editor.Source.Text == "手动编辑暂存𠮷", "backup uses saved version and leaves draft");
        Click(Page(window, "Blog"), "RetryArticleButton");
        Check(auto.ReadArticle(post.Id).Body == "手动编辑暂存𠮷", "manual Save button writes");
        editor.Source.Text = "自动切换保留并保存";
        Check(window.TrySetSavePreference(new(true, 1)), "manual to automatic schedules next period");
        WaitFor(() => auto.ReadArticle(post.Id).Body == "自动切换保留并保存", "new timer writes current draft");
        Check(window.TrySetSavePreference(new(false, 5)), "set manual interval before four-board test");

        var diary = new DiaryStore(db);
        var first = diary.Save(diary.Create(Day) with { Title = "手动日记", Body = "日记旧稿" });
        var novice = new NovelStore(db);
        var book = novice.CreateBook(NovelColumn.Personal, "手动测试书");
        var chapter = novice.Save(novice.CreateChapter(book.Id) with { Title = "手动章节", Body = "章节旧稿" });
        var poems = new PoetryStore(db);
        var poem = poems.Save(poems.CreateDraft(PoetryStore.DefaultCollectionId) with { Title = "手动诗作", Body = "诗作旧稿" });
        var cases = new[] { ("Diary", first.Id, first.Title, DraftDecision.Save), ("Novel", chapter.Id, chapter.Title, DraftDecision.Discard),
            ("Poetry", poem.Id, poem.Title, DraftDecision.Cancel), ("Blog", post.Id, post.Title, DraftDecision.Save) };
        foreach (var (board, id, title, decision) in cases)
        {
            Check(window.OpenFound(library.Search(null, title, default).Single(hit => hit.Address.Id == id)), "open draft independently");
            var page = Page(window, board);
            var workEditor = Editor(page);
            string oldBody = library.ReadExport(id).Body;
            workEditor.BeginEdit();
            workEditor.Source.Text = $"保存测试 {board} 𠮷";
            window.DecideDraft = () => decision;
            if (board == "Blog")
            {
                ((TextBox)page.FindName("PriorityInput")).Text = "37";
                var choices = (ComboBox)page.FindName("CategoryChoice");
                choices.SelectedItem = choices.Items.OfType<BlogCategory>().Single(item => item.Name == "第五轮分类");
                ((BlogPage)page).EditDraftTags(["随稿原子保存"]);
                Check(auto.ReadArticle(id) is { Priority: 128, CategoryId: null } && library.ReadTags(id).Length == 0,
                    "manual priority, category and labels stay in memory");
                Execute(db, "CREATE TRIGGER fail_fifth BEFORE INSERT ON work_tags WHEN NEW.tag_name = '随稿原子保存' BEGIN SELECT RAISE(ABORT, 'forced tag failure'); END;");
                Click(window, "BackFromBlog");
                Check(auto.ReadArticle(id).Body == oldBody && workEditor.Source.Text.Contains("保存测试") &&
                    auto.ReadArticle(id).Priority == 128, "metadata failure rolls back draft transaction and keeps UI");
                Execute(db, "DROP TRIGGER fail_fifth;");
            }
            if (board == "Poetry")
            {
                var genres = (ComboBox)page.FindName("GenreChoice");
                genres.SelectedItem = genres.Items.Cast<object>().Single(item => item.ToString() == "词");
                var layouts = (ComboBox)page.FindName("LayoutChoice");
                layouts.SelectedIndex = 1;
                Check(poems.ReadPoem(id) is { Genre: null, Layout: PoemLayout.Center }, "manual poetry attributes remain in memory");
            }
            Click(window, $"BackFrom{board}");
            if (decision == DraftDecision.Cancel)
            {
                Check(workEditor.Source.Text.Contains("保存测试") && library.ReadExport(id).Body == oldBody, "cancel keeps draft without write");
                window.DecideDraft = () => DraftDecision.Discard;
                Click(window, $"BackFrom{board}");
            }
            else
                Check(library.ReadExport(id).Body == (decision == DraftDecision.Save ? $"保存测试 {board} 𠮷" : oldBody), "save or discard update verified in database");
        }
        Check(auto.ReadArticle(post.Id).Priority == 37 && library.ReadTags(post.Id).SequenceEqual(["随稿原子保存"]), "retry saves body, priority and labels together");
        AssertTemporary(window, library, "Diary", "DiaryCard", "NewEntryButton", "BackFromDiary");
        AssertTemporary(window, library, "Blog", "BlogCard", "NewArticleButton", "BackFromBlog");
        AssertTemporary(window, library, "Poetry", "PoemCard", "NewPoemButton", "BackFromPoetry");
        Check(window.OpenFound(library.Search(null, chapter.Title, default).Single()), "open book for temporary chapter");
        Click(Page(window, "Novel"), "NewChapterButton");
        Editor(Page(window, "Novel")).Source.Text = "废弃的临时稿";
        window.DecideDraft = () => DraftDecision.Discard;
        Click(window, "BackFromNovel");
        Check(novice.ReadChapters(book.Id).Count == 1 && library.Search(null, "废弃的临时稿", default).Count == 0, "temporary chapter not inserted");

        string newBackup = Path.Combine(scratch, "本轮备份.db");
        var snapshot = window.Dispatcher.InvokeAsync(() => window.BackupTo(newBackup)).Task.Unwrap();
        WaitFor(() => snapshot.IsCompleted, "backup new preference");
        Check(snapshot.GetAwaiter().GetResult() is not null && window.TrySetSavePreference(new(true, 7)), "alter settings after backup");
        var restore = window.Dispatcher.InvokeAsync(() => window.RestoreFrom(newBackup, (_, _) => true)).Task.Unwrap();
        WaitFor(() => restore.IsCompleted, "restore confirms current preferences");
        Check(restore.GetAwaiter().GetResult() && db.ReadSavePreference() == new SavePreference(false, 5) &&
            library.ReadTags(post.Id).Single() == "随稿原子保存" && window.ActivePage is null, "restore settings, labels and clear navigation");
        Console.WriteLine($"PASS {snapshots.Count} intermediate saves, explicit save, backup snapshot, cancel/discard, atomic label failure, all four temporary drafts and restore");
    }

    private static void AssertTemporary(MainWindow window, LibraryStore store, string board, string card, string create, string back)
    {
        Click(window, card);
        Click(Page(window, board), create);
        Editor(Page(window, board)).Source.Text = "废弃的临时稿";
        window.DecideDraft = () => DraftDecision.Discard;
        Click(window, back);
        Check(store.Search(null, "废弃的临时稿", default).Count == 0, $"{board} temporary draft not persisted");
    }

    private static void CheckRoutes(WritingDatabase db, MainWindow window, string evidence)
    {
        Click(window, "SettingsButton");
        SixthRevisionChecks.ClickText(window, "通用设置");
        window.UpdateLayout();
        var settings = window.ActivePage!;
        var control = Descendants<CheckBox>(settings).Single(option => Equals(option.Content, "自动保存"));
        var interval = Descendants<TextBox>(settings).Single();
        Check(control.IsChecked == false && !interval.IsEnabled && interval.Text == "5", "manual preference in settings after restore");
        control.IsChecked = true;
        control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        interval.Text = "301";
        interval.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, interval, null)
            { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
        Check(interval.Text == "5" && db.ReadSavePreference() == new SavePreference(true, 5), "invalid interval leaves the previous valid value");
        Round2ThemeChecks.SaveImage(window, evidence, "01-主窗口设置.png");
        window.PopPage();
        window.PopPage();
        Click(window, "ThemeButton");
        var themes = (ThemeLibraryWindow)window.ActivePage!;
        Click(themes, "EditButton");
        Check(window.ActivePage is ThemeEditorWindow && window.OwnedWindows.Count == 0, "theme editor and library in same window");
        window.PopPage();
        Check(ReferenceEquals(window.ActivePage, themes), "theme editor returns to original list");
        window.PopPage();

        Click(window, "DiaryCard");
        var diary = Page(window, "Diary");
        Check(((Button)window.FindName("TagsButton")).Visibility == Visibility.Collapsed, "no diary article label command");
        foreach (string button in new[] { "MonthButton", "BackdateButton", "AddEventButton" })
            Form(diary, button);
        Check(((DiaryPage)diary).TryChooseDay(Day), "choose existing diary and event date");
        Form(diary, "MoveButton");
        Form(diary, "EditEventButton");
        Click(window, "BackFromDiary");
        Click(window, "BlogCard");
        var blog = Page(window, "Blog");
        Form(blog, "AddCategoryButton");
        var categories = (ListBox)blog.FindName("CategoryList");
        categories.SelectedItem = categories.Items.OfType<BlogCategory>().Single(item => item.Name == "第五轮分类");
        Form(blog, "RenameCategoryButton");
        Click(window, "BackFromBlog");
        Click(window, "NovelCard");
        var novel = Page(window, "Novel");
        Form(novel, "NewBookButton");
        var chapter = new LibraryStore(db).Search("chapter", "起点", default).First();
        Check(window.OpenFound(chapter), "book and chapter route");
        Form(novel, "RenameBookButton");
        Click(novel, "BackToChaptersButton");
        Check(((FrameworkElement)novel.FindName("ChapterEditor")).Visibility == Visibility.Collapsed, "chapter returns to book");
        Click(novel, "BackToShelfButton");
        Check(((FrameworkElement)novel.FindName("Bookshelf")).Visibility == Visibility.Visible, "book returns to shelf");
        Click(window, "BackFromNovel");
        Click(window, "PoemCard");
        var poetry = Page(window, "Poetry");
        Form(poetry, "NewCollectionButton");
        var collections = (ListBox)poetry.FindName("Collections");
        collections.SelectedItem = collections.Items.OfType<PoemCollection>().Single(item => item.Name == "山月");
        Form(poetry, "RenameCollectionButton");
        Click(window, "BackFromPoetry");
        Console.WriteLine("PASS inline forms, theme navigation, persisted setting and invalid interval feedback");

        void Form(FrameworkElement page, string button)
        {
            Click(page, button);
            Check(window.ActivePage is ScrollViewer && window.OwnedWindows.Count == 0, button + " form is inline");
            window.PopPage();
            Check(window.ActivePage is null, "form cancel returns to source");
        }
    }

    private static void Execute(WritingDatabase database, string sql)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static FrameworkElement Page(MainWindow window, string name) =>
        (FrameworkElement)((ContentControl)window.FindName(name + "Host")).Content;

    private static TextBox TopSearch(MainWindow window) => (TextBox)window.FindName("TopSearchInput");
    private static SearchWindow Search(MainWindow window) => (SearchWindow)((ContentControl)window.FindName("SearchHost")).Content;

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T item)
                yield return item;
            foreach (var descendant in Descendants<T>(child))
                yield return descendant;
        }
    }

    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => frame.Continue = false;
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }
}
