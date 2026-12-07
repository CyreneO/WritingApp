using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using static LocalWriter.Stage1Checks.Round2WindowChecks;

namespace LocalWriter.Stage1Checks;

internal static class FourthRevisionChecks
{
    private static readonly DateOnly Today = new(2026, 3, 12);
    private static readonly DateOnly Early = new(2024, 2, 9);
    private static readonly string[] Kinds = ["diary", "blog", "chapter", "poem"];
    private static readonly string[] Hosts = ["Diary", "Blog", "Novel", "Poetry"];
    private const string Draft = "第四轮稿件";

    // This entry point also runs with the original 1.1.3 assembly.
    internal static void Seed(string destination)
    {
        Directory.CreateDirectory(destination);
        string legacy = Path.Combine(destination, "v7.db");
        Round2LegacyFixture.Create(Path.Combine(destination, "v7"), legacy);
        var database = new WritingDatabase(Path.Combine(destination, "v10", "writing.db"));
        var backups = new DatabaseBackups(database);
        backups.OpenAndUpgrade();
        using (var prepared = backups.PrepareRestore(legacy))
            backups.Restore(prepared, () => { });
        var diary = new DiaryStore(database);
        var day = Round2LegacyFixture.WritingDay;
        diary.Save(diary.Create(day) with { Title = "现代日记", Body = "**新日记**\r\n\r\n末句𠮷" });
        diary.SaveEvent(day, null, "旅行");
        diary.SaveEvent(day, null, "旅拍");
        var blogs = new BlogStore(database);
        blogs.Save(blogs.Create(null) with { Title = "现代博客", Body = "标记 **雨夜**", Priority = 37 });
        var poetry = new PoetryStore(database);
        poetry.Save(PoetryStore.NewDraft(PoetryStore.DefaultCollectionId) with
        {
            Title = "现代词", Body = "一段\r\n\r\n\r\n二段", Genre = PoemGenre.Ci
        });
        string photo = Path.Combine(destination, "background.png");
        Round2ThemeChecks.CreatePhoto(photo);
        var theme = ThemeStore.Preset("dark").Configuration with { Id = "revision-fixture", Name = "基线背景", Image = "images/baseline.png" };
        new ThemeStore(database).Save(new WritingTheme(theme, File.ReadAllBytes(photo)));
        byte[] original = Snapshot(database);
        var info = backups.Backup(Path.Combine(destination, "第四次修改前.db"), overwrite: false);
        File.WriteAllBytes(Path.Combine(destination, "基线清单.json"), original);
        Console.WriteLine($"PASS previous product {typeof(App).Assembly.GetName().Version}, schema {info.Version}, {info.Summary}");
    }

    internal static void Run(WritingDatabase database, string scratch, string fixture, string evidence)
    {
        using var network = new Stage7Checks.NetworkEvents();
        Directory.CreateDirectory(evidence);
        string previous = Path.Combine(fixture, "第四次修改前.db");
        var baseline = File.ReadAllBytes(Path.Combine(fixture, "基线清单.json"));
        var direct = new WritingDatabase(Path.Combine(scratch, "直接打开旧库.db"));
        File.Copy(previous, direct.DatabasePath);
        new DatabaseBackups(direct).OpenAndUpgrade();
        Check(baseline.AsSpan().SequenceEqual(Snapshot(direct)), "opening a copy of the previous library preserves original rows");
        var backups = new DatabaseBackups(database);
        backups.OpenAndUpgrade();
        using (var prepared = backups.PrepareRestore(previous))
            backups.Restore(prepared, () => { });
        var store = new DiaryStore(database) { Today = () => Today };
        var library = new LibraryStore(database);
        var window = new MainWindow(database);
        window.Show();
        try
        {
            var works = new[] { "车次日记", "现代博客", "起点", "现代词" }
                .Select(title => library.Search(null, title, default).First()).ToArray();
            foreach (var work in works)
                Check(window.OpenFound(work), "open legacy sample");
            Check(baseline.AsSpan().SequenceEqual(Snapshot(database)), "browse baseline preserves all sample rows and timestamps");
            Check(Kinds.All(database.MarkdownEnabled), "all four old defaults enabled");
            Check(new ThemeStore(database).VisibleCurrent().ImageBytes is { Length: > 0 }, "prior background restored");
            for (int mask = 0; mask < 16; mask++)
            {
                for (int i = 0; i < 4; i++)
                {
                    bool enabled = (mask & (1 << i)) != 0;
                    Check(window.TrySetMarkdown(Kinds[i], enabled) && database.MarkdownEnabled(Kinds[i]) == enabled, $"persist mask {mask}, kind {i}");
                }
                for (int i = 0; i < 4; i++)
                {
                    Check(window.OpenFound(works[i]), "open sample for preference mask");
                    var editor = Editor(Page(window, Hosts[i]));
                    editor.BeginEdit();
                    Check(editor.ShowsPreview == ((mask & (1 << i)) != 0), $"visible edit layout for mask {mask}, kind {i}");
                }
            }
            Check(baseline.AsSpan().SequenceEqual(Snapshot(database)), "all preference toggles preserve works and associations");
            Console.WriteLine("PASS v10 legacy backup, exact row baseline and 16 distinct saved preference combinations");
            CheckEditors(window, database, store, library, evidence);
            CheckLayout();
            CheckCalendar(window, store, database, evidence);
            CheckEvents(database, store, library, backups, scratch);
        }
        finally { window.Close(); }
        var reopened = new MainWindow(database);
        reopened.Show();
        try
        {
            Check(database.MarkdownEnabled("blog") && !database.MarkdownEnabled("poem") &&
                reopened.ActiveThemeId == "revision-fixture", "restore and restart preserve independent preferences and theme");
        }
        finally { reopened.Close(); }
        Check(network.RequestEvents == 0, "no outbound HTTP, DNS or socket connection event");
        Console.WriteLine("PASS zero managed HTTP, DNS or socket connection events for the full fourth-revision workflow");
    }

    private static void CheckEditors(MainWindow window, WritingDatabase database, DiaryStore diary, LibraryStore library, string evidence)
    {
        var blog = new BlogStore(database);
        var novel = new NovelStore(database);
        var poetry = new PoetryStore(database);
        var book = novel.CreateBook(NovelColumn.Personal, "第四轮书");
        var note = diary.Save(diary.Create(Today) with { Title = Draft, Body = "**雨夜**" });
        var post = blog.Save(blog.Create(null) with { Title = Draft, Body = "**雨夜**" });
        var chapter = novel.Save(novel.CreateChapter(book.Id) with { Title = Draft, Body = "**雨夜**" });
        var poem = poetry.Save(poetry.CreateDraft(PoetryStore.DefaultCollectionId) with { Title = Draft, Body = "**雨夜**" });
        var hits = library.Search(null, Draft, default);
        for (int i = 0; i < 4; i++)
        {
            string kind = Kinds[i];
            Check(window.TrySetMarkdown(kind, kind == "blog"), "only blog enabled");
            Check(window.OpenFound(hits.Single(hit => hit.Address.Kind == kind)), "open settings test draft");
            var editor = Editor(Page(window, Hosts[i]));
            editor.BeginEdit();
            Check(editor.IsEditing && editor.ShowsPreview == (kind == "blog"), $"correct open editor for {kind}");
            if (kind == "blog")
            {
                editor.Source.Text = "**雨夜**\r\n已选定的末句𠮷";
                Check(window.TrySetMarkdown(kind, false) && editor.IsEditing && !editor.ShowsPreview, "active blog switches to single column");
                Check(blog.ReadArticle(post.Id).Body.EndsWith("已选定的末句𠮷"), "switch committed current work");
                Click(editor, "ReadButton");
                WaitFor(() => Rendered(editor).Contains("雨夜") && !Rendered(editor).Contains("**"), "Markdown still renders while disabled");
                Check(blog.ReadArticle(post.Id).Format == WorkBodyFormat.Markdown, "format unchanged by single-column edit");
                Check(window.TrySetMarkdown(kind, true), "enable blog again");
                editor.BeginEdit();
                editor.Source.Text += "\r\n写入失败后重试";
                Sql(database, """
                    CREATE TRIGGER preference_save_failure BEFORE UPDATE ON works
                    WHEN NEW.body LIKE '%写入失败后重试%'
                    BEGIN SELECT RAISE(ABORT, 'Injected draft failure'); END;
                    """);
                Check(!window.TrySetMarkdown(kind, false) && editor.IsEditing && editor.ShowsPreview &&
                    editor.Source.Text.EndsWith("写入失败后重试") && database.MarkdownEnabled(kind),
                    "a save failure preserves the old setting and unsaved editor");
                Sql(database, "DROP TRIGGER preference_save_failure;");
                Check(window.TrySetMarkdown(kind, false) && blog.ReadArticle(post.Id).Body.EndsWith("写入失败后重试") &&
                    window.TrySetMarkdown(kind, true), "after retry, the final sentence and setting persist");
            }
        }
        Check(diary.Create(Today).Format == WorkBodyFormat.PlainText &&
            blog.Create(null).Format == WorkBodyFormat.Markdown &&
            novel.CreateChapter(book.Id).Format == WorkBodyFormat.PlainText &&
            poetry.CreateDraft(PoetryStore.DefaultCollectionId).Format == WorkBodyFormat.PlainText, "initial format uses board preference");
        Check(diary.ReadDay(Today).Single(entry => entry.Id == note.Id).Format == WorkBodyFormat.Markdown &&
            novel.ReadChapter(book.Id, chapter.Id).Format == WorkBodyFormat.Markdown && poetry.ReadPoem(poem.Id).Format == WorkBodyFormat.Markdown,
            "previous board formats retained");
        window.Width = window.MinWidth;
        window.UpdateLayout();
        var themeButton = (Button)window.FindName("ThemeButton");
        Check(themeButton.TranslatePoint(new Point(themeButton.ActualWidth, 0), window).X <= window.ActualWidth &&
            ((Button)window.FindName("SettingsButton")).ActualWidth > 0, "header settings and theme fit at minimum width");
        Click(window, "SettingsButton");
        window.UpdateLayout();
        SixthRevisionChecks.ClickText(window, "模块设置");
        var options = new List<bool>();
        foreach (string name in new[] { "日记", "博客", "小说", "诗歌" })
        {
            SixthRevisionChecks.ClickText(window, name);
            window.UpdateLayout();
            options.Add(Children<CheckBox>(window.ActivePage!).Single().IsChecked.GetValueOrDefault());
            window.PopPage();
        }
        Check(options.SequenceEqual(new[] { false, true, false, false }),
            "actual settings page reflects four distinct states");
        Round2ThemeChecks.SaveImage(window, evidence, "01-独立编辑开关.png");
        window.PopPage();
        window.PopPage();
        window.Width = 1180;
        Console.WriteLine("PASS only-blog modal, active switching, committed final sentence, initial format and preserved reading format");
    }

    private static void CheckLayout()
    {
        const string source = "一行很长 **石桥** " + "仍是同一段\r\n短句\r\n\r\n续段\r\n\r\n- 第一条\r\n- 第二条";
        var parsed = MarkdownRenderer.Parse(source, WorkBodyFormat.Markdown, null, readingLayout: ReadingLayout.IndentedParagraphs);
        var (doc, hit) = new MarkdownRenderer(source, null, ReadingLayout.IndentedParagraphs).Draw(parsed, term: "石桥");
        var paragraphs = doc.Blocks.OfType<Paragraph>().ToArray();
        Check(paragraphs.Count(p => p.TextIndent == 32) == 3 && paragraphs.Count(p => p.TextIndent == 0) == 2 &&
            hit?.Text == "石桥" && doc.Blocks.OfType<System.Windows.Documents.List>().Count() == 1,
            "manual line breaks, empty lines, first-line indent, source mapping, and structural Markdown");
        const string ci = "上阕\r\n仍是上阕\r\n\r\n\r\n月出";
        var parsedCi = MarkdownRenderer.Parse(ci, WorkBodyFormat.Markdown, PoemLayout.Center);
        var grouped = new MarkdownRenderer(ci, PoemLayout.Center, genre: PoemGenre.Ci).Draw(parsedCi).Document;
        Check(grouped.Blocks.OfType<Section>().Select(stanza => stanza.Blocks.Count).SequenceEqual(new[] { 2, 1 }) &&
            grouped.Blocks.OfType<Paragraph>().Count() == 2, "Ci uses authored stanzas and retains empty lines");
        const string continuous = "一行\n二行";
        var withoutBlank = new MarkdownRenderer(continuous, PoemLayout.Indented, genre: PoemGenre.Ci)
            .Draw(MarkdownRenderer.Parse(continuous, WorkBodyFormat.PlainText, PoemLayout.Indented)).Document;
        Check(withoutBlank.Blocks.OfType<Section>().Single().Blocks.Count == 2 && withoutBlank.TextAlignment == TextAlignment.Left,
            "unmarked Ci keeps all lines and left alignment");
        Console.WriteLine("PASS display-only paragraphs, structure and search offsets, Ci stanza and alignment");
    }

    private static void CheckCalendar(MainWindow window, DiaryStore store, WritingDatabase database, string evidence)
    {
        store.Create(Early);
        Check(store.ReadRange() == new DiaryDateRange(new(2024, 1, 1), new(2031, 12, 31)), "range uses assigned date");
        var calendar = new DiaryCalendar();
        var reference = new[] { new[] { 209, 210, 404, 610, 917 }, [128, 129, 404, 531, 1006], [216, 217, 405, 619, 925] };
        string[] festivals = ["除夕", "大年初一", "清明节", "端午节", "中秋节"];
        for (int year = 2024; year <= 2026; year++)
            for (int i = 0; i < festivals.Length; i++)
            {
                int md = reference[year - 2024][i];
                Check(calendar.Festivals(new(year, md / 100, md % 100)).Any(ev => ev.Name == festivals[i]), $"{year} {festivals[i]}");
            }
        Check(calendar.Lunar(new(1901, 1, 1)) is { Year: 1900, Month: 11, Day: 11 } &&
            calendar.Lunar(new(2025, 7, 25)) is { Month: 6, Day: 1, Leap: true } &&
            calendar.Lunar(new(1900, 1, 1)) is null && calendar.Lunar(new(2100, 12, 31)) is not null, "verified lunar coverage and leap month");
        foreach (var (md, name) in new (int, string)[] { (101, "元旦"), (501, "劳动节"), (510, "母亲节"), (621, "父亲节"), (1001, "国庆节") })
            Check(calendar.Festivals(new(2026, md / 100, md % 100)).Single().Name == name, "fixed and relative festivals");

        Click(window, "BackFromPoetry");
        Click(window, "DiaryCard");
        var page = (DiaryPage)Page(window, "Diary");
        var start = new DateOnly(2024, 1, 1);
        Check(page.TryChooseDay(start) && !page.TryChooseDay(start.AddDays(-1)), "January lower boundary");
        var events = (ListBox)page.FindName("EventList");
        events.SelectedIndex = 0;
        Check(events.SelectedItem is DiaryDateEvent { IsSystem: true, Name: "元旦" } &&
            !((Button)page.FindName("DeleteEventButton")).IsEnabled, "system event read-only");
        page.ChangeEvent(null, "元旦");
        Check(events.Items.Count == 2 && ((Button)page.FindName("DeleteEventButton")).IsEnabled, "user event can share system name");
        Check(page.TryChooseDay(Today), "March detail");
        foreach (string name in new[] { "旅行", "旅拍", "生日", "𠮷日" })
            page.ChangeEvent(null, name);
        Check(events.Items.OfType<DiaryDateEvent>().Select(item => item.Name).ToHashSet().SetEquals(["旅行", "旅拍", "生日", "𠮷日"]) &&
            new DiaryDateEvent("𠮷日").Initial == "𠮷" && new DiaryDateEvent("旅行").ChipColor == new DiaryDateEvent(" 旅行 ").ChipColor &&
            new DiaryDateEvent("旅行").ChipColor != new DiaryDateEvent("旅拍").ChipColor, "all names, Unicode initial and stable colors");
        var request = EditorDialog.ReadDateEvent(window, Today, store.ReadRange());
        window.UpdateLayout();
        var dialog = window.ActivePage!;
        var input = Children<TextBox>(dialog).Single();
        var annual = Children<CheckBox>(dialog).Single();
        Check(!annual.IsChecked.GetValueOrDefault() && Children<TextBlock>(dialog).Any(label => label.Text.Contains("2024 至 2031")),
            "annual form defaults to single date and shows the actual range");
        input.Text = "点验年度事件";
        annual.IsChecked = true;
        Round2ThemeChecks.SaveImage(window, evidence, "03-年度事件添加窗口.png");
        Children<Button>(dialog).Single(button => button.IsDefault).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WaitFor(() => request.IsCompleted, "annual form returns");
        Check(request.Result == ("点验年度事件", true), "annual form submits once with selected mode");
        var cells = (Panel)page.FindName("CalendarCells");
        var cell = cells.Children.OfType<Button>().Single(button => Equals(button.Tag, Today));
        Check(AutomationProperties.GetName(cell).Contains("旅拍") &&
            !AutomationProperties.GetName(cell).Contains("农历") &&
            ((TextBlock)page.FindName("DateDetail")).Text.Contains("农历"), "lunar only in detail");
        window.UpdateLayout();
        var scroller = Descendant<ScrollViewer>(events);
        Console.WriteLine($"Event list initial: {scroller.ExtentHeight:F2}/{scroller.ViewportHeight:F2} DIP");
        Check(scroller.ComputedVerticalScrollBarVisibility != Visibility.Visible, "small list fits");
        events.Height = scroller.ExtentHeight + events.ActualHeight - scroller.ViewportHeight;
        window.UpdateLayout();
        Check(Math.Abs(scroller.ViewportHeight - scroller.ExtentHeight) < 0.01 &&
            scroller.ComputedVerticalScrollBarVisibility != Visibility.Visible, "exact event viewport fits");
        page.ChangeEvent(null, "第五项");
        WaitFor(() => scroller.ComputedVerticalScrollBarVisibility == Visibility.Visible, "additional row scrolls");
        events.ScrollIntoView(events.Items[events.Items.Count - 1]);
        WaitFor(() => scroller.VerticalOffset > 0, "last event accessible");
        events.SelectedItem = new DiaryDateEvent("第五项");
        store.DeleteEvent(Today, "第五项");
        Check(page.TryChooseDay(Today), "refresh after event removal");
        WaitFor(() => scroller.ComputedVerticalScrollBarVisibility != Visibility.Visible, "removal restores exact fit");
        events.ClearValue(FrameworkElement.HeightProperty);
        Round2ThemeChecks.SaveImage(window, evidence, "02-月历标注与日期详情.png");
        Check(page.TryChooseDay(new(2031, 12, 31)) && !page.TryChooseDay(new(2032, 1, 1)), "December upper boundary");
        Console.WriteLine("PASS 2024–2026 festival reference, leap month, calendar bounds, same-name event, exact-fit scrollbar");
    }

    private static void CheckEvents(WritingDatabase database, DiaryStore store, LibraryStore library, DatabaseBackups backups, string scratch)
    {
        Check(store.SaveAnnualEvent(Today, "植树纪念") == (8, 0) && store.SaveAnnualEvent(Today, "植树纪念") == (0, 8),
            "eight years and skip duplicates");
        Check(store.SaveAnnualEvent(new(2024, 2, 29), "闰日纪念") == (2, 0), "2024 and 2028 leap days");
        store.SaveEvent(new(2024, 1, 1), null, "下界");
        store.SaveEvent(new(2031, 12, 31), null, "上界");
        Reject(() => store.SaveEvent(new(2023, 12, 31), null, "越界"));
        Reject(() => store.SaveAnnualEvent(new(2032, 1, 1), "越界"));
        Sql(database, """
            CREATE TRIGGER annual_failure BEFORE INSERT ON date_events
            WHEN NEW.name = '批次失败' AND NEW.local_date = '2026-03-12'
            BEGIN SELECT RAISE(ABORT, 'Injected failure'); END;
            """);
        try { store.SaveAnnualEvent(Today, "批次失败"); throw new Exception("failure was not injected"); }
        catch (SqliteException) { }
        finally { Sql(database, "DROP TRIGGER annual_failure;"); }
        Check(!store.ReadMarks(new(2024, 3, 12), new(2031, 3, 12)).Values.Any(mark => mark.Events.Contains("批次失败")),
            "mid-batch failure undoes earlier rows");
        var early = store.ReadDay(Early).Single();
        var moved = store.Save(early with { Day = new(2025, 2, 9) });
        Check(store.ReadRange().First.Year == 2025 && store.ReadMarks(new(2024, 1, 1), Early).Values.Any(m => m.Events.Contains("下界")),
            "move shrinks range and preserves legacy user events outside it");
        store.Delete(moved);
        Check(store.ReadRange().First.Year == 2026, "deleting oldest shrinks range again");
        string backup = Path.Combine(scratch, "本轮状态.db");
        byte[] before = Snapshot(database);
        backups.Backup(backup, overwrite: false);
        database.SetMarkdownEnabled("blog", false);
        store.DeleteEvent(Today, "植树纪念");
        using (var prepared = backups.PrepareRestore(backup))
            backups.Restore(prepared, () => { });
        Check(database.MarkdownEnabled("blog") && !database.MarkdownEnabled("poem") && before.AsSpan().SequenceEqual(Snapshot(database)) &&
            store.ReadMarks(Today, Today)[Today].Events.Contains("植树纪念") &&
            new ThemeStore(database).VisibleCurrent().ImageBytes is { Length: > 0 }, "backup restores preferences, all data and theme image");
        var exporter = new MarkdownExporter(library);
        var sample = library.Search("diary", "新日记", default).Single();
        var work = library.ReadExport(sample.Address.Id);
        string single = Path.Combine(scratch, "原稿.md");
        exporter.WriteOne(work, single, overwrite: false);
        Check(File.ReadAllText(single).EndsWith(work.Body, StringComparison.Ordinal), "original characters in single export");
        var report = exporter.WriteAll(scratch);
        string exportedEvents = File.ReadAllText(Path.Combine(report.Root, "日记", "日期事件.md"));
        Check(exportedEvents.Contains("2024-03-12") && exportedEvents.Contains("植树纪念") &&
            !exportedEvents.Contains("清明节"), "all export includes user records only");
        Console.WriteLine("PASS annual writes 8/0 and 0/8, leap days, rollback, old event retention, raw export, snapshot restore");
    }

    private static FrameworkElement Page(MainWindow window, string board) =>
        (FrameworkElement)((ContentControl)window.FindName(board + "Host")).Content;

    private static T Descendant<T>(DependencyObject root) where T : DependencyObject => Children<T>(root).First();

    private static IEnumerable<T> Children<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T item)
                yield return item;
            foreach (var nested in Children<T>(child))
                yield return nested;
        }
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new Exception("out-of-range event was accepted");
    }

    private static void Sql(WritingDatabase database, string sql)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    internal static byte[] Snapshot(WritingDatabase database)
    {
        string[] tables = ["works", "diary_entries", "date_events", "blog_categories", "blog_entries", "novel_books",
            "novel_chapters", "poem_collections", "poem_entries", "tags", "work_tags", "custom_themes"];
        using var connection = database.OpenConnection();
        var rows = new Dictionary<string, string[]>();
        foreach (string table in tables.Append("settings"))
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM {table}" + (table == "settings" ? " WHERE name = 'theme'" : "");
            using var reader = command.ExecuteReader();
            var values = new List<string>();
            while (reader.Read())
            {
                var columns = new object[reader.FieldCount];
                reader.GetValues(columns);
                values.Add(JsonSerializer.Serialize(columns));
            }
            rows.Add(table, values.Order(StringComparer.Ordinal).ToArray());
        }
        return JsonSerializer.SerializeToUtf8Bytes(rows, new JsonSerializerOptions { WriteIndented = true });
    }
}
