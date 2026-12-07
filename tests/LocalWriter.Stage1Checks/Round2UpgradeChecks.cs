using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LocalWriter;
using Microsoft.Data.Sqlite;

namespace LocalWriter.Stage1Checks;

internal static class Round2UpgradeChecks
{
    private static readonly (string Table, string Query)[] LegacyRows =
    [
        ("settings", "SELECT name,value FROM settings WHERE name <> 'themes_generation' ORDER BY name"),
        ("works", "SELECT id,kind,title,body,created_utc,modified_utc,revision FROM works ORDER BY id"),
        ("diary_entries", "SELECT * FROM diary_entries ORDER BY work_id"),
        ("date_events", "SELECT * FROM date_events ORDER BY local_date,name"),
        ("blog_categories", "SELECT * FROM blog_categories ORDER BY id"),
        ("blog_entries", "SELECT * FROM blog_entries ORDER BY work_id"),
        ("novel_books", "SELECT * FROM novel_books ORDER BY id"),
        ("novel_chapters", "SELECT * FROM novel_chapters ORDER BY work_id"),
        ("poem_collections", "SELECT * FROM poem_collections ORDER BY id"),
        ("poem_entries", "SELECT * FROM poem_entries ORDER BY work_id"),
        ("tags", "SELECT * FROM tags ORDER BY name"),
        ("work_tags", "SELECT * FROM work_tags ORDER BY work_id,tag_name")
    ];

    internal static void Run(string directory, string? sample)
    {
        string expected = sample ?? Path.Combine(directory, "generated-v7.db");
        if (sample is null)
            Round2LegacyFixture.Create(Path.Combine(directory, "基线"), expected);
        var info = DatabaseValidation.Inspect(expected);
        Ensure(info is { Version: 7, Diaries: 2, Blogs: 2, Chapters: 3, Poems: 1, Events: 1, Theme: "深色" }, "version 7 sample counts and theme");
        string originalBytes = Hash(expected);
        string expectedData = DataDigest(expected);
        string live = Path.Combine(Directory.CreateDirectory(Path.Combine(directory, "升级验证 中文𠮷")).FullName, "writing.db");
        File.Copy(expected, live);
        var database = new WritingDatabase(live);
        using (DatabaseLease.Acquire(live))
        {
            var backups = new DatabaseBackups(database);
            backups.OpenAndUpgrade();
            Ensure(DatabaseValidation.Inspect(live, requireCurrent: true).Version == WritingDatabase.SchemaVersion, "working library upgraded to current schema");
            var savedBeforeUpgrade = Directory.GetFiles(Path.GetDirectoryName(live)!, "writing.before-upgrade-v7-*.db").Single();
            Ensure(DatabaseValidation.Inspect(savedBeforeUpgrade).Version == 7 && DataDigest(savedBeforeUpgrade) == expectedData,
                "verified pre-upgrade snapshot retains schema and data");
            Ensure(DataDigest(live) == expectedData && ReadFormats(live).All(format => format == WorkBodyFormat.PlainText),
                "migration changes format metadata only");
            backups.OpenAndUpgrade();
            Ensure(Directory.GetFiles(Path.GetDirectoryName(live)!, "writing.before-upgrade-v7-*.db").Length == 1,
                "normal reopen does not create redundant upgrade backups");

            string beforeOpen = Hash(live);
            OpenAndCloseSamples(database);
            Ensure(DataDigest(live) == expectedData && Hash(live) == beforeOpen,
                "view and close keep IDs, body, revision, modification time and relations");

            var diary = new DiaryStore(database);
            var blog = new BlogStore(database);
            var novel = new NovelStore(database);
            var poetry = new PoetryStore(database);
            var entry = diary.Create(Round2LegacyFixture.WritingDay);
            var article = blog.Create(null);
            var book = novel.ReadBooks(NovelColumn.Personal).Single();
            var chapter = novel.CreateChapter(book.Id);
            var poem = poetry.Save(PoetryStore.NewDraft(PoetryStore.DefaultCollectionId) with { Title = "新诗", Body = "# 新稿" });
            Ensure(diary.ReadDay(entry.Day).Single(item => item.Id == entry.Id).Format == WorkBodyFormat.Markdown &&
                blog.ReadArticle(article.Id).Format == WorkBodyFormat.Markdown &&
                novel.ReadChapter(book.Id, chapter.Id).Format == WorkBodyFormat.Markdown &&
                poetry.ReadPoem(poem.Id).Format == WorkBodyFormat.Markdown, "all four new work types explicitly use Markdown");
            var existing = diary.ReadDay(entry.Day).Single(item => item.Title == "车次日记");
            diary.Save(existing with { Body = existing.Body + "\r\n后续修改" });
            Ensure(diary.ReadDay(entry.Day).Single(item => item.Id == existing.Id).Format == WorkBodyFormat.PlainText,
                "editing old text during the baseline stage keeps its format");
            database.WriteSetting("theme", "light");

            using var prepared = backups.PrepareRestore(expected);
            Ensure(prepared.SourceVersion == 7 && prepared.Info.Version == WritingDatabase.SchemaVersion && Hash(expected) == originalBytes,
                "preparing a restore migrates the candidate and leaves the original file intact");
            bool reloaded = false;
            backups.Restore(prepared, () => reloaded = true);
            Ensure(reloaded && DataDigest(live) == expectedData && ReadFormats(live).All(format => format == WorkBodyFormat.PlainText),
                "restore recovers all legacy works and settings in the upgraded library");
            Ensure(DatabaseValidation.Inspect(backups.PreviousSnapshot).Theme == "浅色", "restore also keeps pre-restore state");
            OpenAndCloseSamples(database);
        }
        Ensure(Hash(expected) == originalBytes, "original version 7 backup is byte-identical after all tests");

        string recovery = Path.Combine(Directory.CreateDirectory(Path.Combine(directory, "中断恢复验证")).FullName, "writing.db");
        File.Copy(expected, recovery);
        var recoveryDatabase = new WritingDatabase(recovery);
        using (DatabaseLease.Acquire(recovery))
        {
            var backups = new DatabaseBackups(recoveryDatabase);
            File.Copy(expected, backups.PreviousSnapshot);
            File.Copy(expected, Path.Combine(Path.GetDirectoryName(recovery)!, "writing.restore-rollback.tmp"));
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(recovery)!, "writing.restore-pending"), "LWRT restore\n");
            recoveryDatabase.Initialize(targetVersion: 7);
            recoveryDatabase.WriteSetting("theme", "light");
            Ensure(backups.RecoverPendingOrMissing() && DatabaseValidation.Inspect(recovery).Version == 7,
                "new process recognizes recovery marker and snapshot left by schema 7");
            backups.OpenAndUpgrade();
            Ensure(DataDigest(recovery) == expectedData && DatabaseValidation.Inspect(recovery).Version == WritingDatabase.SchemaVersion,
                "interrupted restore rolls back before upgrading the verified original");
            var sealedCopy = Directory.GetFiles(Path.GetDirectoryName(recovery)!, "writing.before-upgrade-v7-*.db").Single();
            Ensure(DataDigest(sealedCopy) == expectedData, "recovered version 7 state also has a pre-upgrade backup");
        }

        Console.WriteLine($"PASS 7 → {WritingDatabase.SchemaVersion}, 8 legacy works, format and exact WPF text, new work flags, old-file restore and interrupted restore then upgrade");
        Console.WriteLine($"Legacy data SHA-256: {expectedData}");
        Console.WriteLine($"Original backup SHA-256: {originalBytes}");
        Console.WriteLine($"Counts: {info.Summary}");
    }

    private static void OpenAndCloseSamples(WritingDatabase database)
    {
        var library = new LibraryStore(database);
        ExportWork[] works;
        using (var connection = library.OpenConnection())
        using (var transaction = connection.BeginTransaction(deferred: true))
            works = library.ReadExports(transaction).ToArray();
        Ensure(works.Length == 8 && works.Any(work => work.Body == Round2LegacyFixture.Diary) &&
            works.Any(work => work.Body == Round2LegacyFixture.Blog) &&
            works.Any(work => work.Body == Round2LegacyFixture.Chapter) &&
            works.Any(work => work.Body == Round2LegacyFixture.Poem), "exact literal samples");
        var window = new MainWindow(database);
        window.Show();
        try
        {
            foreach (var work in works)
            {
                var (host, name) = work.Address.Kind switch
                {
                    "diary" => ("DiaryHost", "EntryBody"),
                    "blog" => ("BlogHost", "ArticleBody"),
                    "chapter" => ("NovelHost", "ChapterBody"),
                    "poem" => ("PoetryHost", "PoemBody"),
                    _ => throw new InvalidOperationException("unknown work kind")
                };
                var hit = new SearchResult(work.Address, work.Title, new HighlightedExcerpt("", []), "");
                Ensure(window.OpenFound(hit), $"open {work.Address.Kind} {work.Address.Id}");
                window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(window.UpdateLayout));
                var page = (FrameworkElement)((ContentControl)window.FindName(host)).Content;
                Ensure(((TextBox)page.FindName(name)).Text == work.Body, $"literal original text for {work.Address.Id}");
            }
            Ensure(window.ActiveThemeId == "dark", "legacy dark theme");
        }
        finally
        {
            window.Close();
        }
    }

    private static string DataDigest(string path)
    {
        using var connection = DatabaseValidation.Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        bool numericPriority = (long)command.ExecuteScalar()! >= WritingDatabase.NumericBlogPriorityVersion;
        using var output = new MemoryStream();
        using (var json = new Utf8JsonWriter(output))
        {
            json.WriteStartObject();
            foreach (var (table, query) in LegacyRows)
            {
                // Preserve the published version-7 digest while comparing equivalent priorities.
                command.CommandText = numericPriority && table == "blog_entries"
                    ? """
                        SELECT work_id, CASE priority WHEN 0 THEN 3 WHEN 128 THEN 2 WHEN 255 THEN 1 ELSE -1 END,
                            category_id FROM blog_entries ORDER BY work_id
                        """
                    : query;
                using var reader = command.ExecuteReader();
                json.WriteStartArray(table);
                while (reader.Read())
                {
                    json.WriteStartArray();
                    for (int index = 0; index < reader.FieldCount; index++)
                        JsonSerializer.Serialize(json, reader.IsDBNull(index) ? null : reader.GetValue(index));
                    json.WriteEndArray();
                }
                json.WriteEndArray();
            }
            json.WriteEndObject();
        }
        return Convert.ToHexString(SHA256.HashData(output.ToArray()));
    }

    private static IReadOnlyList<WorkBodyFormat> ReadFormats(string path)
    {
        using var connection = DatabaseValidation.Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT body_format FROM works ORDER BY id;";
        using var reader = command.ExecuteReader();
        var formats = new List<WorkBodyFormat>();
        while (reader.Read())
            formats.Add((WorkBodyFormat)reader.GetInt32(0));
        return formats;
    }

    private static string Hash(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    private static void Ensure(bool passed, string description)
    {
        if (!passed)
            throw new InvalidOperationException(description);
    }
}
