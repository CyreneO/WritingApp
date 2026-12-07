using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LocalWriter;
using Microsoft.Data.Sqlite;

namespace LocalWriter.Stage1Checks;

internal static class Stage7Checks
{
    private const string LastLine = "刚写完的句子：山雨𠮷。";
    private const string PoemText = "山雨過簷\r\n\r\n\r\n  明月依舊𠮷。";

    internal static void Run(WritingDatabase database, string path)
    {
        string directory = Path.GetDirectoryName(path)!;
        using var network = new NetworkEvents();
        var diary = new DiaryStore(database);
        var blog = new BlogStore(database);
        var novel = new NovelStore(database);
        var poetry = new PoetryStore(database);
        var library = new LibraryStore(database);
        var backups = new DatabaseBackups(database);
        var today = DateOnly.FromDateTime(DateTime.Today);
        string a = Path.Combine(directory, "备份 A 𠮷.db");
        string old = Path.Combine(directory, "阶段4旧数据.db");
        string exports = Directory.CreateDirectory(Path.Combine(directory, "导出记录")).FullName;

        using (DatabaseLease.Acquire(path))
        {
            Ensure(Child("--stage7-lease", path) == 48, "another process cannot open the same library");
            var first = diary.Save(diary.Create(today) with { Title = "山雨日记", Body = "A 的日记原文。" });
            diary.Save(diary.Create(today) with { Title = "同日第二篇", Body = "另一篇。" });
            diary.SaveEvent(today.AddDays(3), null, "单独日期事件𠮷");
            var group = blog.SaveCategory(null, "随笔");
            var post = blog.Save(blog.Create(group.Id) with { Title = "山雨博客", Body = "高优先级。", Priority = 0 });
            blog.Save(blog.Create(null) with { Title = "无类别", Priority = 255 });
            var firstBook = novel.CreateBook(NovelColumn.Ai, "山路");
            var secondBook = novel.CreateBook(NovelColumn.Personal, "山路");
            var firstChapter = novel.Save(novel.CreateChapter(firstBook.Id) with { Title = "起点", Body = "第一册正文。" });
            var secondChapter = novel.Save(novel.CreateChapter(firstBook.Id) with { Title = "夜宿", Body = "第一册第二章。" });
            novel.MoveChapter(firstBook.Id, secondChapter.Id, firstChapter.Id, -1);
            var other = novel.Save(novel.CreateChapter(secondBook.Id) with { Title = "起点", Body = "第二册正文𠮷。" });
            var collection = poetry.SaveCollection(null, "旧诗集");
            var poem = poetry.Save(PoetryStore.NewDraft(collection.Id) with
            {
                Title = "山雨诗", Body = PoemText, Genre = PoemGenre.Classical, Layout = PoemLayout.Indented, IsFavorite = true
            });
            library.WriteTags(poem.Id, ["山雨", "收藏样稿"]);
            library.WriteTags(post.Id, ["随笔"]);
            database.WriteSetting("theme", "dark");

            var window = new MainWindow(database);
            window.Show();
            try
            {
                using (var wal = database.OpenConnection())
                {
                    Execute(wal, "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0;");
                    using var readerSnapshot = wal.BeginTransaction(deferred: true);
                    using var read = wal.CreateCommand();
                    read.Transaction = readerSnapshot;
                    read.CommandText = "SELECT body FROM works WHERE id = $id;";
                    read.Parameters.AddWithValue("$id", first.Id.ToString());
                    Ensure((string)read.ExecuteScalar()! == first.Body, "pin earlier WAL snapshot");
                    SetDiary(window, library, first.Id, "A 的日记原文。\r\n" + LastLine);
                    var info = Wait(() => window.BackupTo(a));
                    long walLength = File.Exists(path + "-wal") ? new FileInfo(path + "-wal").Length : -1;
                    Ensure(info is { Diaries: 2, Blogs: 2, Chapters: 3, Poems: 1, Events: 1 } && walLength > 0,
                        $"backup flushes the last edit from WAL (info={info}; WAL={walLength})");
                }
                Ensure(!File.Exists(a + "-wal") && !File.Exists(a + "-journal") &&
                    new DiaryStore(new WritingDatabase(a)).ReadDay(today).Single(item => item.Id == first.Id).Body.EndsWith(LastLine),
                    "backup is a standalone file with the final sentence");

                window.Close();
                window = new MainWindow(database);
                window.Show();
                Ensure(window.ActiveThemeId == "dark" &&
                    library.Search(null, "刚写完", default).Single().Address.Id == first.Id, "close and reopen then search");
                using (var search = new SearchAttempt(window))
                    Ensure(search.Find("刚写完").Address.Id == first.Id, "WPF background search after reopen");
                var exported = new MarkdownExporter(library).WriteAll(exports);
                Ensure(exported is { Works: 8, Lists: 1 } &&
                    File.ReadAllText(Path.Combine(exported.Root, "日记", "日期事件.md")).Contains("单独日期事件𠮷"), "final writing/export flow");

                var edited = diary.ReadDay(today).Single(item => item.Id == first.Id);
                diary.Save(edited with { Body = "只有 B 才有的日记正文。" });
                novel.MoveChapter(firstBook.Id, firstChapter.Id, secondChapter.Id, -1);
                poetry.Save(poetry.ReadPoem(poem.Id) with { IsFavorite = false });
                library.WriteTags(poem.Id, ["B 的标签"]);
                Round2WindowChecks.ApplyTheme(window, "light");
                string beforeCancel = Hash(path);
                bool canceled = Wait(() => window.RestoreFrom(a, (candidate, current) =>
                {
                    Ensure(candidate.Source == a && candidate.Info.Theme == "深色" && current.Theme == "浅色" &&
                        candidate.Info.Events == 1, "confirmation uses verified source and current library");
                    return false;
                }));
                Ensure(!canceled && beforeCancel == Hash(path), "declining restore keeps B byte-for-byte");
                window.Close();
                window = new MainWindow(database);
                window.Show();
                Ensure(diary.ReadDay(today).Single(item => item.Id == first.Id).Body.Contains("只有 B") &&
                    !poetry.ReadPoem(poem.Id).IsFavorite && window.ActiveThemeId == "light", "reopen B after cancel");

                Ensure(Wait(() => window.RestoreFrom(a, (_, _) => true)), "confirm A");
                Ensure(diary.ReadDay(today).Count == 2 &&
                    diary.ReadDay(today).Single(item => item.Id == first.Id).Body.EndsWith(LastLine) &&
                    diary.ReadMarks(today.AddDays(3), today.AddDays(3))[today.AddDays(3)].Events.Single() == "单独日期事件𠮷" &&
                    novel.ReadChapters(firstBook.Id).Select(chapter => chapter.Id).SequenceEqual(new[] { secondChapter.Id, firstChapter.Id }) &&
                    novel.ReadChapter(secondBook.Id, other.Id).Body == "第二册正文𠮷。" &&
                    blog.ReadArticle(post.Id).Priority == 0 && blog.ReadCategories().Single() == group &&
                    poetry.ReadPoem(poem.Id) is { IsFavorite: true, Body: PoemText, Layout: PoemLayout.Indented } &&
                    library.ReadTags(poem.Id).Length == 2 && window.ActiveThemeId == "dark" &&
                    ((FrameworkElement)window.FindName("HomePanel")).IsVisible, "A restored with relations, tags, text and theme");
                Ensure(new DiaryStore(new WritingDatabase(backups.PreviousSnapshot)).ReadDay(today).Single(item => item.Id == first.Id)
                    .Body.Contains("只有 B"), "pre-restore snapshot independently contains B");
                SetDiary(window, library, first.Id, "恢复后可继续写，立即关窗。");
                window.Close();
                Ensure(diary.ReadDay(today).Single(item => item.Id == first.Id).Body == "恢复后可继续写，立即关窗。", "save after restore and close");
                Console.WriteLine("PASS complete A/B, WAL backup, decline, confirmation, refreshed theme and writing after restore");
            }
            finally
            {
                if (window.IsVisible)
                    window.Close();
            }

            CheckInvalidInputs(database, backups, a);
            CheckOldVersions(backups, old, today);

            SetBody("替换失败前的原文。");
            var failed = new DatabaseBackups(database, (candidate, live) =>
            {
                File.Replace(candidate, live, null);
                throw new IOException("模拟替换后报错");
            });
            using (var prepared = failed.PrepareRestore(a))
            {
                try { failed.Restore(prepared, () => { }); throw new InvalidOperationException("expected a replace failure"); }
                catch (RestoreFailure ex) { Ensure(ex.OriginalRecovered && CurrentBody() == "替换失败前的原文。", "replacement failure returns original"); }
            }
            var noSpace = new DatabaseBackups(database, (_, _) => throw new IOException("模拟磁盘空间不足", unchecked((int)0x80070070)));
            using (var prepared = noSpace.PrepareRestore(a))
            {
                try { noSpace.Restore(prepared, () => { }); throw new InvalidOperationException("expected disk failure"); }
                catch (RestoreFailure ex) { Ensure(ex.OriginalRecovered && CurrentBody() == "替换失败前的原文。", "disk-full failure does not replace work"); }
            }
            SetBody("强制中断前的原文。");

            void SetBody(string body) => diary.Save(diary.ReadDay(today).Single(item => item.Id == first.Id) with { Body = body });
            string CurrentBody() => diary.ReadDay(today).Single(item => item.Id == first.Id).Body;
        }

        Ensure(Child("--stage7-interrupt", path, a) == 71 && File.Exists(Path.Combine(directory, "writing.restore-pending")),
            "child exits immediately after the file swap and leaves the recovery marker");
        Ensure(Child("--stage7-recover", path) == 72 && !File.Exists(Path.Combine(directory, "writing.restore-pending")) &&
            diary.ReadDay(today).Any(entry => entry.Body == "强制中断前的原文。"), "restarting in a new process recovers a consistent library");
        Ensure(network.RequestEvents == 0, "no managed DNS, HTTP or socket-start events in the local workflow");
        Console.WriteLine("PASS invalid inputs, old versions, exclusive lease, replacement rollback, disk failure and forced process restart");
        Console.WriteLine($"PASS managed network request/connection events during test process: {network.RequestEvents}");
    }

    internal static int Interrupt(string live, string source)
    {
        var database = new WritingDatabase(live);
        using var lease = DatabaseLease.Acquire(live);
        var backups = new DatabaseBackups(database, (candidate, target) =>
        {
            File.Replace(candidate, target, null);
            Environment.Exit(71);
        });
        using var prepared = backups.PrepareRestore(source);
        backups.Restore(prepared, () => { });
        return 1;
    }

    internal static int Recover(string live)
    {
        var database = new WritingDatabase(live);
        using var lease = DatabaseLease.Acquire(live);
        bool recovered = new DatabaseBackups(database).RecoverPendingOrMissing();
        database.Initialize();
        return recovered ? 72 : 1;
    }

    internal static int ProbeLease(string live)
    {
        try
        {
            using var lease = DatabaseLease.Acquire(live);
            return 1;
        }
        catch (DatabaseInUseException)
        {
            return 48;
        }
    }

    private static void CheckInvalidInputs(WritingDatabase database, DatabaseBackups backups, string valid)
    {
        string root = Path.GetDirectoryName(database.DatabasePath)!;
        string broken = Path.Combine(root, "坏文件.db");
        File.WriteAllBytes(broken, [0, 1, 2, 3]);
        string foreign = Path.Combine(root, "其他程序.db");
        using (var connection = DatabaseValidation.Open(foreign, SqliteOpenMode.ReadWriteCreate))
            Execute(connection, "CREATE TABLE other(id INTEGER PRIMARY KEY);");
        string newer = Path.Combine(root, "新版本.db");
        File.Copy(valid, newer);
        using (var connection = DatabaseValidation.Open(newer, SqliteOpenMode.ReadWrite))
            Execute(connection, "PRAGMA user_version=999;");
        string orphan = Path.Combine(root, "断开关联.db");
        File.Copy(valid, orphan);
        using (var connection = DatabaseValidation.Open(orphan, SqliteOpenMode.ReadWrite))
            Execute(connection, "PRAGMA foreign_keys=OFF; INSERT INTO work_tags VALUES ('orphan','missing');");
        string wrongSchema = Path.Combine(root, "缺少结构.db");
        File.Copy(valid, wrongSchema);
        using (var connection = DatabaseValidation.Open(wrongSchema, SqliteOpenMode.ReadWrite))
            Execute(connection, "DROP INDEX works_by_modified;");
        string before = Hash(database.DatabasePath);
        foreach (string source in new[] { broken, foreign, newer, orphan, wrongSchema })
        {
            string sourceHash = Hash(source);
            try
            {
                using var unexpected = backups.PrepareRestore(source);
                throw new Exception($"invalid backup accepted: {source}");
            }
            catch (Exception ex) when (DatabaseBackups.IsDataError(ex))
            {
                Ensure(Hash(source) == sourceHash && Hash(database.DatabasePath) == before, "failed validation changes no originals");
            }
        }
    }

    private static void CheckOldVersions(DatabaseBackups backups, string old, DateOnly today)
    {
        var oldDatabase = new WritingDatabase(old);
        oldDatabase.Initialize(targetVersion: 4);
        var novel = new NovelStore(oldDatabase);
        var book = novel.CreateBook(NovelColumn.Personal, "阶段 4");
        var one = novel.Save(novel.CreateChapter(book.Id) with { Title = "同名", Body = "甲" });
        var two = novel.Save(novel.CreateChapter(book.Id) with { Title = "同名", Body = "乙𠮷" });
        var diary = new DiaryStore(oldDatabase);
        diary.SaveEvent(today, null, "旧阶段日期事件");
        string before = Hash(old);
        using var staged = backups.PrepareRestore(old);
        var stagedDb = new WritingDatabase(staged.Staging);
        var stagedNovel = new NovelStore(stagedDb);
        Ensure(staged.SourceVersion == 4 && staged.Info.Version == WritingDatabase.SchemaVersion && staged.Info.Events == 1 &&
            stagedNovel.ReadChapter(book.Id, one.Id).Body == "甲" && stagedNovel.ReadChapter(book.Id, two.Id).Body == "乙𠮷" &&
            Hash(old) == before, "older library migrates the copy only");
    }

    private sealed class SearchAttempt : IDisposable
    {
        private readonly MainWindow _owner;

        internal SearchAttempt(MainWindow owner)
        {
            _owner = owner;
        }

        internal SearchResult Find(string word)
        {
            ((TextBox)_owner.FindName("TopSearchInput")).Text = word;
            var search = (SearchWindow)((ContentControl)_owner.FindName("SearchHost")).Content;
            var results = (ListBox)search.FindName("Results");
            var timer = Stopwatch.StartNew();
            while (results.Items.Count == 0 && timer.Elapsed < TimeSpan.FromSeconds(5))
                Pump(20);
            return results.Items.OfType<SearchResult>().Single();
        }

        public void Dispose()
        {
            ((TextBox)_owner.FindName("TopSearchInput")).Clear();
        }
    }

    internal sealed class NetworkEvents : EventListener
    {
        private int _requests;
        internal int RequestEvents => Volatile.Read(ref _requests);

        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name is "System.Net.Http" or "System.Net.Sockets" or "System.Net.NameResolution")
                EnableEvents(eventSource, EventLevel.Informational);
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (eventData.EventName is "RequestStart" or "ConnectStart" or "ResolutionStart")
                Interlocked.Increment(ref _requests);
        }
    }

    private static void SetDiary(MainWindow window, LibraryStore library, Guid id, string text)
    {
        var result = library.Search("diary", "山雨", default).Single(hit => hit.Address.Id == id);
        Ensure(window.OpenFound(result), "open diary by result");
        window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(window.UpdateLayout));
        var page = (DiaryPage)((ContentControl)window.FindName("DiaryHost")).Content;
        Round2WindowChecks.Editor(page).BeginEdit();
        ((TextBox)page.FindName("EntryBody")).Text = text;
    }

    private static T Wait<T>(Func<Task<T>> start)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            var task = start();
            while (!task.IsCompleted)
                Pump(20);
            return task.GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private static void Pump(int delay)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(delay) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static int Child(params string[] arguments)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        if (!process.WaitForExit(15000))
        {
            process.Kill();
            throw new InvalidOperationException("test child did not exit");
        }
        return process.ExitCode;
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Click(FrameworkElement window, string name) =>
        ((System.Windows.Controls.Primitives.ButtonBase)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Ensure(bool passed, string failure)
    {
        if (!passed)
            throw new InvalidOperationException(failure);
    }
}
