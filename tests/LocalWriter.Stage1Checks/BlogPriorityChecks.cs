using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Data.Sqlite;
using static LocalWriter.Stage1Checks.Round2WindowChecks;

namespace LocalWriter.Stage1Checks;

internal static class BlogPriorityChecks
{
    private static readonly DateTimeOffset OldTime = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    internal static BlogArticle SeedLegacy(WritingDatabase db, string title, string body, int legacyValue,
        Guid? category = null, DateTimeOffset? created = null, Guid? id = null, WorkBodyFormat format = WorkBodyFormat.PlainText)
    {
        Guid work = id ?? Guid.NewGuid();
        DateTimeOffset timestamp = created ?? DateTimeOffset.UtcNow;
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        string bodyFormatColumns = db.HasBodyFormat ? ", body_format" : "";
        string bodyFormatValues = db.HasBodyFormat ? ", $format" : "";
        command.CommandText = $"""
            INSERT INTO works (id, kind, title, body, created_utc, modified_utc{bodyFormatColumns})
            VALUES ($id, 'blog', $title, $body, $created, $modified{bodyFormatValues});
            INSERT INTO blog_entries (work_id, priority, category_id) VALUES ($id, $legacy, $category);
            """;
        command.Parameters.AddWithValue("$id", work.ToString());
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$body", body);
        command.Parameters.AddWithValue("$created", timestamp.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$modified", (created is null ? timestamp : timestamp.AddHours(1))
            .ToString("O", CultureInfo.InvariantCulture));
        if (db.HasBodyFormat)
            command.Parameters.AddWithValue("$format", (int)format);
        command.Parameters.AddWithValue("$legacy", legacyValue);
        command.Parameters.AddWithValue("$category", (object?)category?.ToString() ?? DBNull.Value);
        command.ExecuteNonQuery();
        return new(work, title, body, 0, MapOld(legacyValue), category, format);
    }

    internal static void Run(WritingDatabase db, string root, string? evidence)
    {
        VerifyLegacy(root, evidence);
        VerifyEditing(db, root);
    }

    private static void VerifyLegacy(string root, string? evidence)
    {
        var old = NewLibrary(root, "v9-sample");
        old.Initialize(targetVersion: 9);
        var category = new BlogStore(old).SaveCategory(null, "升级前分类");
        var library = new LibraryStore(old);
        for (int priority = 1; priority <= 3; priority++)
        {
            for (int i = 3; i > 0; i--)
            {
                Guid id = Guid.Parse($"00000000-0000-0000-0000-0000000000{priority}{i}");
                var item = SeedLegacy(old, $"旧稿 {priority}-{i}", $"原文𠮷 #{priority}-{i}\r\n\r\n",
                    priority, i == 3 ? null : category.Id, i == 3 ? OldTime.AddMinutes(1) : OldTime, id,
                    i == 1 ? WorkBodyFormat.Markdown : WorkBodyFormat.PlainText);
                library.WriteTags(item.Id, ["测试", $"旧组{priority}"]);
            }
        }
        string source = Path.Combine(root, "version-9.db");
        new DatabaseBackups(old).Backup(source, overwrite: false);
        byte[] original = SHA256.HashData(File.ReadAllBytes(source));
        var expected = LegacyOrder(source);
        var expectedCategory = LegacyOrder(source, category.Id);
        var originalExports = expected.ToDictionary(row => row.Id, row => library.ReadExport(row.Id));
        var originalArticles = expected.ToDictionary(row => row.Id, row => new BlogStore(old).ReadArticle(row.Id));
        var live = NewLibrary(root, "direct upgrade");
        File.Copy(source, live.DatabasePath);
        using (DatabaseLease.Acquire(live.DatabasePath))
        {
            var backups = new DatabaseBackups(live);
            backups.OpenAndUpgrade();
            var snapshot = Directory.GetFiles(Path.GetDirectoryName(live.DatabasePath)!, "writing.before-upgrade-v9-*.db").Single();
            Check(DatabaseValidation.Inspect(snapshot).Version == 9 && LegacyOrder(snapshot).SequenceEqual(expected),
                "sealed upgrade snapshot contains original order");
            Compare(live, "direct upgrade");
            backups.OpenAndUpgrade();
            Compare(live, "reopen");
            Check(Directory.GetFiles(Path.GetDirectoryName(snapshot)!, "writing.before-upgrade-v9-*.db").Single() == snapshot,
                "reopening does not make another migration snapshot");
        }

        var restored = NewLibrary(root, "旧备份恢复");
        using (DatabaseLease.Acquire(restored.DatabasePath))
        {
            var backups = new DatabaseBackups(restored);
            backups.OpenAndUpgrade();
            using var prepared = backups.PrepareRestore(source);
            Check(prepared.SourceVersion == 9 && prepared.Info.Version == WritingDatabase.SchemaVersion, "restore stages an upgraded copy");
            backups.Restore(prepared, () => { });
            Compare(restored, "older backup restore");
        }
        Check(SHA256.HashData(File.ReadAllBytes(source)).SequenceEqual(original), "original v9 backup stays byte-identical");

        var malformed = NewLibrary(root, "malformed v9 test");
        File.Copy(source, malformed.DatabasePath);
        Execute(malformed, "PRAGMA ignore_check_constraints=ON; UPDATE blog_entries SET priority=4;");
        bool failed = false;
        try { malformed.Initialize(); }
        catch (SqliteException) { failed = true; }
        Check(failed && Convert.ToInt32(Execute(malformed, "PRAGMA user_version;")) == 9 &&
            Convert.ToInt32(Execute(malformed, "SELECT count(*) FROM blog_entries WHERE priority=4;")) == 9 &&
            Convert.ToInt32(Execute(malformed, "SELECT count(*) FROM sqlite_schema WHERE name='blog_entries_v10';")) == 0,
            "failed conversion rolls SQLite back to the old table and version");
        using (DatabaseLease.Acquire(restored.DatabasePath))
        {
            bool rejected = false;
            try { using var _ = new DatabaseBackups(restored).PrepareRestore(malformed.DatabasePath); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, "integrity check rejects corrupt old backup");
            Compare(restored, "after rejecting invalid backup");
        }

        string[] order = expected.Select((row, i) =>
            $"{i + 1}. {row.Id} | {row.Priority} → {MapOld(row.Priority)} | {originalExports[row.Id].Title} | {originalExports[row.Id].Created}")
            .ToArray();
        if (evidence is not null)
        {
            Directory.CreateDirectory(evidence);
            File.WriteAllLines(Path.Combine(evidence, "旧库排序对照.txt"), order);
            File.Copy(source, Path.Combine(evidence, "博客优先级-v9-验收样本.db"), overwrite: true);
        }
        Console.WriteLine("PASS v9 → v10 maps all nine articles, stable created/ID order in All and category, original metadata, staged restore, snapshot and rollback");
        foreach (string line in order)
            Console.WriteLine(line);

        void Compare(WritingDatabase candidate, string scenario)
        {
            var store = new BlogStore(candidate);
            var exports = new LibraryStore(candidate);
            Check(store.ReadRows().Select(row => (row.Id, row.Priority)).SequenceEqual(expected.Select(row => (row.Id, MapOld(row.Priority)))) &&
                store.ReadRows(category.Id).Select(row => (row.Id, row.Priority)).SequenceEqual(expectedCategory.Select(row => (row.Id, MapOld(row.Priority)))) &&
                store.ReadCategories().Single() == category, scenario + " preserves All/category order and counts");
            foreach (var row in expected)
            {
                var current = exports.ReadExport(row.Id);
                var previous = originalExports[row.Id];
                Check(current with { Priority = previous.Priority, Tags = previous.Tags } == previous &&
                    current.Tags.SequenceEqual(previous.Tags) &&
                    store.ReadArticle(row.Id) == originalArticles[row.Id] with { Priority = MapOld(row.Priority) },
                    scenario + " preserves text, title, timestamps, tags, body format and revisions");
            }
        }
    }

    private static void VerifyEditing(WritingDatabase db, string root)
    {
        var store = new BlogStore(db);
        var group = store.SaveCategory(null, "数字排序");
        var window = new MainWindow(db);
        window.Show();
        Guid a, b, c, d;
        try
        {
            Click(window, "BlogCard");
            var page = (BlogPage)((ContentControl)window.FindName("BlogHost")).Content;
            var rows = (ListBox)page.FindName("ArticleList");
            var title = (TextBox)page.FindName("ArticleTitle");
            var body = (TextBox)page.FindName("ArticleBody");
            var priority = (TextBox)page.FindName("PriorityInput");
            var error = (TextBlock)page.FindName("PriorityError");
            var category = (ComboBox)page.FindName("CategoryChoice");
            var categoryList = (ListBox)page.FindName("CategoryList");
            a = Make("甲");
            b = Make("乙", "255");
            c = Make("丙", "0");
            d = Make("丁", "128");
            SameOrder((c, 0), (d, 128), (a, 128), (b, 255));
            Choose(a);
            string created = new LibraryStore(db).ReadExport(a).Created;
            body.Text += "只改正文";
            Check(page.TryFlush() && new LibraryStore(db).ReadExport(a).Created == created, "body-only edit preserves creation time");
            SameOrder((c, 0), (d, 128), (a, 128), (b, 255));
            Choose(b);
            priority.Text = "";
            priority.Text = "3";
            Check(store.ReadArticle(b).Priority == 255, "partial input does not commit");
            priority.Text = "37";
            LoseFocus(priority, body);
            SameOrder((c, 0), (b, 37), (d, 128), (a, 128));
            Check(((BlogRow)rows.SelectedItem).Id == b && title.Text == "乙", "focus commit keeps current article selected");

            string originalBody = body.Text;
            body.Text += "未提交的中文正文𠮷。";
            var before = store.ReadArticle(b);
            foreach (string invalid in new[] { "-1", "256", "abc", "1.5", "" })
            {
                Enter(priority, invalid);
                Check(priority.Text == "37" && error.Visibility == Visibility.Visible &&
                    error.Text == "请输入 0～255 的整数" && store.ReadArticle(b) == before &&
                    body.Text == originalBody + "未提交的中文正文𠮷。", "invalid commit " + invalid);
                SameOrder((c, 0), (b, 37), (d, 128), (a, 128));
            }
            Enter(priority, "42");
            Check(error.Visibility == Visibility.Collapsed && store.ReadArticle(b) is { Priority: 42 } after &&
                after.Body == body.Text, "valid correction saves the pending body");

            foreach (var (id, value) in new[] { (b, "100"), (a, "10"), (d, "2") })
            {
                Choose(id);
                Enter(priority, value);
                category.SelectedItem = category.Items.OfType<BlogCategory>().Single(item => item.Id == group.Id);
            }
            categoryList.SelectedItem = categoryList.Items.OfType<BlogCategory>().Single(item => item.Id == group.Id);
            SameOrder((d, 2), (a, 10), (b, 100));
            Click(window, "BackFromBlog");
            Click(window, "BlogCard");
            categoryList.SelectedItem = categoryList.Items.OfType<BlogCategory>().Single(item => item.Id == group.Id);
            SameOrder((d, 2), (a, 10), (b, 100));
            foreach (var (id, value) in new[] { (a, "1"), (b, "2"), (d, "3") })
            {
                Choose(id);
                Enter(priority, value);
            }

            Guid Make(string name, string? value = null)
            {
                Click(page, "NewArticleButton");
                title.Text = name;
                body.Text = name + "的完整正文。";
                if (value is not null)
                    Enter(priority, value);
                else
                    Check(priority.Text == "128", "new article displays the default");
                Check(page.TryFlush(), "save " + name);
                return page.CurrentWork!.Value;
            }
            void Choose(Guid id) => rows.SelectedItem = rows.Items.OfType<BlogRow>().Single(row => row.Id == id);
            void SameOrder(params (Guid Id, int Value)[] expected)
            {
                var actual = rows.Items.OfType<BlogRow>().ToArray();
                Check(actual.Select(row => (row.Id, row.Priority)).SequenceEqual(expected) &&
                    actual.All(row => row.DisplayPriority == row.Priority.ToString(CultureInfo.InvariantCulture)),
                    "numeric visible ordering and display");
            }
        }
        finally { window.Close(); }

        db.Initialize();
        CheckValues(store);
        foreach (object invalid in new object[] { -1, 256, 1.5, "abc" })
        {
            bool rejected = false;
            try { Execute(db, "UPDATE blog_entries SET priority=$value;", invalid); }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19) { rejected = true; }
            Check(rejected, "SQLite rejects invalid priority " + invalid);
        }
        var initial = store.ReadArticle(c);
        bool rejectedByStore = false;
        try { store.Save(initial with { Priority = 256, Body = "错误修改" }); }
        catch (InvalidOperationException ex) when (ex.Message == BlogStore.InvalidPriorityMessage) { rejectedByStore = true; }
        Check(rejectedByStore && store.ReadArticle(c) == initial, "store rejects invalid priority and preserves work");
        Check(Convert.ToInt32(Execute(db, "SELECT dflt_value FROM pragma_table_info('blog_entries') WHERE name='priority';")) == 128,
            "SQLite default is 128");

        string snapshot = Path.Combine(root, "v10-numeric.db");
        using (DatabaseLease.Acquire(db.DatabasePath))
            new DatabaseBackups(db).Backup(snapshot, overwrite: false);
        var target = NewLibrary(root, "新版独立恢复");
        using (DatabaseLease.Acquire(target.DatabasePath))
        {
            var backups = new DatabaseBackups(target);
            backups.OpenAndUpgrade();
            using var prepared = backups.PrepareRestore(snapshot);
            Check(prepared.SourceVersion == WritingDatabase.SchemaVersion, "numeric backup already current");
            backups.Restore(prepared, () => { });
            var recovered = new BlogStore(target);
            CheckValues(recovered);
            recovered.Save(recovered.ReadArticle(b) with { Body = "恢复后继续编辑𠮷" });
            var library = new LibraryStore(target);
            var exporter = new MarkdownExporter(library);
            string single = Path.Combine(root, "数字优先级单篇.md");
            exporter.WriteOne(library.ReadExport(b), single, overwrite: false);
            Check(File.ReadAllText(single).Contains("- 优先级：2\n") &&
                File.ReadAllText(single).EndsWith("恢复后继续编辑𠮷"), "single Markdown includes numeric priority and current text");
            var many = exporter.WriteAll(root);
            var articles = Directory.GetFiles(many.Root, "*.md", SearchOption.AllDirectories)
                .Select(File.ReadAllText).ToArray();
            foreach (var (name, value) in new[] { ("甲", 1), ("乙", 2), ("丙", 0), ("丁", 3) })
                Check(articles.Any(text => text.StartsWith($"# {name}\n") && text.Contains($"- 优先级：{value}\n")),
                    "bulk Markdown contains " + name);
        }
        Console.WriteLine("PASS new default, Enter and focus commits, numeric list 2/10/100, five invalid inputs preserve text, DB and store reject invalid values, 1/2/3 restart+restore and numeric exports");

        void CheckValues(BlogStore current) => Check(current.ReadRows(group.Id).Select(row => (row.Id, row.Priority))
            .SequenceEqual(new[] { (a, 1), (b, 2), (d, 3) }), "current schema keeps legal priority values 1, 2 and 3");
    }

    internal static void Enter(TextBox field, string text)
    {
        field.Text = text;
        var window = Window.GetWindow(field) ?? Application.Current.Windows.OfType<MainWindow>().Single(item => item.IsVisible);
        window.UpdateLayout();
        var source = PresentationSource.FromVisual(window) ?? throw new InvalidOperationException("Priority window has no WPF source.");
        field.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Enter)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    }

    private static void LoseFocus(TextBox field, IInputElement next)
    {
        field.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, Environment.TickCount, field, next)
            { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
    }

    private static WritingDatabase NewLibrary(string root, string folder) =>
        new(Path.Combine(Directory.CreateDirectory(Path.Combine(root, folder)).FullName, "writing.db"));

    private static int MapOld(int priority) => priority switch { 3 => 0, 2 => 128, 1 => 255, _ => throw new ArgumentOutOfRangeException(nameof(priority)) };

    private static (Guid Id, int Priority)[] LegacyOrder(string path, Guid? category = null)
    {
        using var connection = DatabaseValidation.Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT w.id, b.priority FROM blog_entries b JOIN works w ON w.id=b.work_id
            WHERE $category IS NULL OR b.category_id=$category
            ORDER BY b.priority DESC, w.created_utc DESC, w.id ASC;
            """;
        command.Parameters.AddWithValue("$category", (object?)category?.ToString() ?? DBNull.Value);
        using var reader = command.ExecuteReader();
        var result = new List<(Guid, int)>();
        while (reader.Read())
            result.Add((Guid.Parse(reader.GetString(0)), reader.GetInt32(1)));
        return result.ToArray();
    }

    private static object? Execute(WritingDatabase db, string sql, object? parameter = null)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        if (parameter is not null)
            command.Parameters.AddWithValue("$value", parameter);
        return command.ExecuteScalar();
    }
}
