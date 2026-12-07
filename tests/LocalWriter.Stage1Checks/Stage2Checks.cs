using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using LocalWriter;
using Microsoft.Data.Sqlite;

namespace LocalWriter.Stage1Checks;

internal static class Stage2Checks
{
    internal static void Run(WritingDatabase database, string databasePath)
    {
        CheckUpgrade(Path.Combine(Path.GetDirectoryName(databasePath)!, "v1.db"));
        var store = new DiaryStore(database);
        bool confirm = false;
        string? question = null;
        var window = new MainWindow(database, (message, _) =>
        {
            question = message;
            return confirm;
        });
        window.Show();
        try
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var day = today.AddDays(-5);
            Click(window, "DiaryCard");
            var page = (DiaryPage)((ContentControl)window.FindName("DiaryHost")).Content;
            var title = (TextBox)page.FindName("EntryTitle");
            var body = (TextBox)page.FindName("EntryBody");
            var entries = (ListBox)page.FindName("EntryList");
            var retry = (Button)page.FindName("RetryButton");
            var status = (TextBlock)page.FindName("SaveStatus");
            Ensure(((TextBlock)page.FindName("DayLabel")).Text.StartsWith($"{today.Month} 月 {today.Day} 日"), "today selected on entry");

            Ensure(page.TryChooseDay(day), "select an earlier day");
            page.ChangeEvent(null, "旅行");
            Ensure(MarkName(page, day).EndsWith("旅行") && !MarkName(page, day).Contains("有日记"), "event without diary dot");
            Ensure(page.TryChooseDay(day.AddMonths(1)) && page.TryChooseDay(day), "month round trip");
            Ensure(MarkName(page, day).EndsWith("旅行"), "event survives month navigation");
            page.ChangeEvent("旅行", "出游");
            Ensure(MarkName(page, day).EndsWith("出游"), "rename event");
            page.ChangeEvent("出游", "旅行");

            Click(page, "NewEntryButton");
            title.Text = "启程";
            body.Text = "第一句。";
            var elapsed = Stopwatch.StartNew();
            Pump(1000);
            Ensure(store.ReadDay(day).Single().Body == "", "does not write before idle window");
            while (elapsed.ElapsedMilliseconds < 3500 && store.ReadDay(day).Single().Body == "")
                Pump(40);
            Ensure(store.ReadDay(day).Single().Body == "第一句。" && elapsed.ElapsedMilliseconds >= 1850,
                "debounced write landed after roughly two seconds");
            Console.WriteLine($"PASS debounce observed at {elapsed.ElapsedMilliseconds} ms");

            Click(page, "NewEntryButton");
            title.Text = "抵达";
            body.Text = "第二句。";
            Ensure(page.TryFlush() && store.ReadDay(day).Count == 2, "two notes on the same date");
            page.MoveActiveEntry(today);
            Ensure(store.ReadDay(today).Single().Title == "抵达" && store.ReadDay(day).Single().Title == "启程", "date move");
            Ensure(MarkName(page, today).Contains("有日记"), "target day diary dot");
            Ensure(page.TryChooseDay(day) && MarkName(page, day).Contains("有日记"), "source remains marked while it has a note");
            Click(page, "DeleteEntryButton");
            Ensure(question?.Contains("启程") == true && store.ReadDay(day).Count == 1, "cancel deletion after title prompt");
            body.Text = "这个待保存版本会随日记一起删掉。";
            confirm = true;
            Click(page, "DeleteEntryButton");
            Pump(2150);
            Ensure(store.ReadDay(day).Count == 0 && MarkName(page, day).EndsWith("旅行") &&
                !MarkName(page, day).Contains("有日记"), "confirmed deletion cancels pending saves and keeps event");
            page.ChangeEvent(null, "测试可删除事件");
            Click(page, "DeleteEventButton");
            Ensure(store.ReadMarks(day, day)[day].Events.SequenceEqual(new[] { "旅行" }), "delete a selected event");
            Console.WriteLine("PASS month navigation, event add/edit/delete, same-date notes, move, delete/cancel, visible marks");

            Ensure(page.TryChooseDay(today), "select today");
            Click(page, "NewEntryButton");
            title.Text = "甲篇";
            body.Text = "开头。";
            Ensure(page.TryFlush(), "save initial first text");
            var other = entries.Items.Cast<DiaryEntry>().Single(entry => entry.Title == "抵达");
            body.Text += "确认的前句。";
            var preedit = new TextComposition(InputManager.Current, body, "", TextCompositionAutoComplete.Off);
            body.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, preedit)
                { RoutedEvent = TextCompositionManager.PreviewTextInputStartEvent });
            body.Text += "chuangwai";
            Pump(2180);
            string confirmed = "开头。确认的前句。";
            Ensure(store.ReadDay(today).Single(entry => entry.Title == "甲篇").Body == confirmed,
                "timer saves confirmed content and excludes IME preedit");
            Ensure(!page.TryFlush(), "navigation waits for the IME composition");
            body.Text = confirmed + "窗外下雨了";
            var result = new TextComposition(InputManager.Current, body, "", TextCompositionAutoComplete.Off);
            body.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, result)
                { RoutedEvent = TextCompositionManager.TextInputEvent });
            entries.SelectedItem = other;
            Ensure(store.ReadDay(today).Single(entry => entry.Title == "甲篇").Body.EndsWith("窗外下雨了"), "switch flushes old work");
            Ensure(body.Text == "第二句。", "switch loads selected work");

            Execute(database, """
                CREATE TRIGGER fail_stage2 BEFORE UPDATE ON diary_entries
                BEGIN SELECT RAISE(ABORT, 'stage2 test write denied'); END;
                """);
            body.Text += "屋里灯亮了𠮷";
            string draft = body.Text;
            Pump(2180);
            Ensure(retry.IsVisible && status.Text.Contains("保存失败"), "failed autosave surfaces retry");
            Ensure(body.Text == draft && store.ReadDay(today).Single(entry => entry.Title == "抵达").Body == "第二句。",
                "body stays editable and partial transaction rolled back");
            Click(window, "BackFromDiary");
            Ensure(window.IsVisible && page.IsVisible && body.Text == draft, "failed save blocks home");
            window.Close();
            Ensure(window.IsVisible && body.Text == draft, "failed save cancels close");
            Execute(database, "DROP TRIGGER fail_stage2;");
            Click(page, "RetryButton");
            Ensure(!retry.IsVisible && store.ReadDay(today).Single(entry => entry.Title == "抵达").Body == draft, "retry commits");
            body.Text += "立即返回。";
            draft = body.Text;
            Click(window, "BackFromDiary");
            Ensure(!page.IsVisible && store.ReadDay(today).Single(entry => entry.Title == "抵达").Body == draft, "home flush persists");
            Click(window, "DiaryCard");
            entries.SelectedItem = entries.Items.Cast<DiaryEntry>().Single(entry => entry.Title == "抵达");
            Ensure(body.Text == draft, "return to editor contains saved body");
            body.Text += "立即关闭。";
            window.Close();
            Ensure(!window.IsVisible, "normal close");
            var reopenedStore = new DiaryStore(new WritingDatabase(databasePath));
            Ensure(reopenedStore.ReadDay(today).Single(entry => entry.Title == "抵达").Body == draft + "立即关闭。", "close flush persists");
            Console.WriteLine("PASS WPF composition events, immediate switch, failure rollback, draft retention, retry and normal close");
        }
        finally
        {
            if (window.IsVisible)
            {
                Execute(database, "DROP TRIGGER IF EXISTS fail_stage2;");
                window.Close();
            }
        }
    }

    internal static int RunInputWindow(WritingDatabase database)
    {
        var store = new DiaryStore(database);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var a = store.Save(store.Create(today) with { Title = "甲篇", Body = "" });
        var b = store.Save(store.Create(today) with { Title = "乙篇", Body = "" });
        var window = new MainWindow(database) { Title = "本地写作 · 日记输入验收" };
        window.Closed += (_, _) => window.Dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
        window.Show();
        Click(window, "DiaryCard");
        var page = (DiaryPage)((ContentControl)window.FindName("DiaryHost")).Content;
        var entries = (ListBox)page.FindName("EntryList");
        entries.SelectedItem = entries.Items.Cast<DiaryEntry>().Single(entry => entry.Id == a.Id);
        ((TextBox)page.FindName("EntryBody")).Focus();
        Dispatcher.Run();
        var result = store.ReadDay(today);
        string first = result.Single(entry => entry.Id == a.Id).Body;
        string second = result.Single(entry => entry.Id == b.Id).Body;
        Console.WriteLine($"甲篇：{first}\n乙篇：{second}");
        bool success = first.EndsWith("窗外下雨了") && second.EndsWith("屋里灯亮了");
        Console.WriteLine(success ? "PASS live input, switch and immediate close" : "FAIL live input, switch or close");
        return success ? 0 : 1;
    }

    private static void CheckUpgrade(string path)
    {
        var old = new WritingDatabase(path);
        old.Initialize(targetVersion: 1);
        old.WriteSetting("theme", "dark");
        old.Initialize();
        old.Initialize();
        Ensure(old.ReadSetting("theme") == "dark", "migration preserves theme");
        Ensure(new DiaryStore(old).ReadDay(new DateOnly(2026, 2, 1)).Count == 0, "migrated diary starts empty");
        Console.WriteLine("PASS v1 migration, theme preserved and repeated startup");
    }

    private static string MarkName(FrameworkElement page, DateOnly day)
    {
        var grid = (Panel)page.FindName("CalendarCells");
        return AutomationProperties.GetName(grid.Children.OfType<Button>().Single(button => Equals(button.Tag, day)));
    }

    private static void Click(FrameworkElement root, string name) =>
        ((Button)root.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Execute(WritingDatabase database, string sql)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void Ensure(bool passed, string description)
    {
        if (!passed)
            throw new InvalidOperationException(description);
    }
}
