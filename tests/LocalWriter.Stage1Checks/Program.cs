using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LocalWriter;

namespace LocalWriter.Stage1Checks;

internal static class Program
{
    private const string Sample = "雨夜记事𠮷";

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args is ["--home-layout-96"] or ["--home-layout-96", _] or ["--cyrene-artwork-96", _])
            HomeLayoutChecks.Use96DpiThread();
        if (args is ["--stage7-interrupt", var interruptedLibrary, var interruptSource])
            return Stage7Checks.Interrupt(interruptedLibrary, interruptSource);
        if (args is ["--stage7-recover", var recoverLibrary])
            return Stage7Checks.Recover(recoverLibrary);
        if (args is ["--stage7-lease", var leasedLibrary])
            return Stage7Checks.ProbeLease(leasedLibrary);
        if (args is ["--round2-theme-interrupt", var themeDatabase, var themeBackup])
            return Round2ThemeChecks.Interrupt(themeDatabase, themeBackup);
        if (args is ["--fourth-seed", var oldFixture])
        {
            FourthRevisionChecks.Seed(Path.GetFullPath(oldFixture));
            return 0;
        }
        if (args is ["--fifth-seed", var previous, var output])
        {
            FifthRevisionChecks.Seed(Path.GetFullPath(previous), Path.GetFullPath(output));
            return 0;
        }
        if (args is ["--sixth-seed", var original, var baseline])
        {
            SixthRevisionChecks.Seed(Path.GetFullPath(original), Path.GetFullPath(baseline));
            return 0;
        }
        DirectoryInfo folder = Directory.CreateTempSubdirectory("LocalWriter-stage1-");
        try
        {
            string databasePath = Path.Combine(folder.FullName, "data", "writing.db");
            if (args is ["--stage7"])
                databasePath = Path.Combine(folder.FullName, "独立写作库 曾𠮷", "本地写作", "writing.db");
            var database = new WritingDatabase(databasePath);
            // Seed the previous schema before testing its upgrade.
            int fixtureVersion = args switch
            {
                ["--stage3"] => 2,
                ["--stage4"] => 3,
                ["--stage5"] => 4,
                ["--stage6"] => 5,
                _ => WritingDatabase.SchemaVersion
            };
            database.Initialize(fixtureVersion);
            // Use the product's resources without running its startup against the user database.
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string assembly = typeof(App).Assembly.GetName().Name!;
            foreach (string dictionary in new[] { "Light", "Controls" })
            {
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri($"/{assembly};component/Themes/{dictionary}.xaml", UriKind.Relative)
                });
            }

            if (args is ["--round2-step1"] or ["--round2-step1", _])
            {
                Round2UpgradeChecks.Run(folder.FullName, args.Length == 2 ? Path.GetFullPath(args[1]) : null);
                app.Shutdown();
                return 0;
            }
            if (args is ["--round2-markdown"])
            {
                Round2WindowChecks.Run(database, folder.FullName);
                app.Shutdown();
                return 0;
            }
            if (args is ["--fourth-revision", var fixture, var evidence])
            {
                FourthRevisionChecks.Run(database, folder.FullName, Path.GetFullPath(fixture), Path.GetFullPath(evidence));
                app.Shutdown();
                return 0;
            }
            if (args is ["--fifth-revision", var previousFixture, var fifthEvidence])
            {
                FifthRevisionChecks.Run(database, folder.FullName, Path.GetFullPath(previousFixture), Path.GetFullPath(fifthEvidence));
                app.Shutdown();
                return 0;
            }
            if (args is ["--sixth-revision", var oldLibrary, var sixthEvidence])
            {
                SixthRevisionChecks.Run(database, folder.FullName, Path.GetFullPath(oldLibrary), Path.GetFullPath(sixthEvidence));
                app.Shutdown();
                return 0;
            }
            if (args is ["--cyrene-artwork" or "--cyrene-artwork-96", var artworkEvidence])
            {
                CyreneArtworkChecks.Run(database, Path.GetFullPath(artworkEvidence));
                app.Shutdown();
                return 0;
            }
            if (args is ["--editor-width"] or ["--editor-width-before"])
            {
                EditorWidthChecks.Run(database, folder.FullName, args[0] == "--editor-width-before");
                app.Shutdown();
                return 0;
            }
            if (args is ["--blog-priority"] or ["--blog-priority", _])
            {
                BlogPriorityChecks.Run(database, folder.FullName, args.Length == 2 ? Path.GetFullPath(args[1]) : null);
                app.Shutdown();
                return 0;
            }
            if (args is ["--home-layout" or "--home-layout-96"] or ["--home-layout" or "--home-layout-96", _])
            {
                HomeLayoutChecks.Run(database, args.Length == 2 ? Path.GetFullPath(args[1]) : null, args[0] == "--home-layout-96");
                app.Shutdown();
                return 0;
            }
            if (args is ["--round2-themes"] or ["--round2-themes", _])
            {
                Round2ThemeChecks.Run(database, folder.FullName, args.Length == 2 ? Path.GetFullPath(args[1]) : null);
                app.Shutdown();
                return 0;
            }

            if (args.SequenceEqual(new[] { "--input" }))
                return RunInputWindow(database);
            if (args.SequenceEqual(new[] { "--stage2" }))
            {
                Stage2Checks.Run(database, databasePath);
                app.Shutdown();
                return 0;
            }
            if (args.SequenceEqual(new[] { "--diary" }))
                return Stage2Checks.RunInputWindow(database);
            if (args.SequenceEqual(new[] { "--stage3" }))
            {
                Stage3Checks.Run(database, databasePath);
                app.Shutdown();
                return 0;
            }
            if (args.SequenceEqual(new[] { "--stage4" }))
            {
                Stage4Checks.Run(database, databasePath);
                app.Shutdown();
                return 0;
            }
            if (args.SequenceEqual(new[] { "--stage5" }))
            {
                Stage5Checks.Run(database, databasePath);
                app.Shutdown();
                return 0;
            }
            if (args.SequenceEqual(new[] { "--stage6" }))
            {
                Stage6Checks.Run(database, databasePath);
                app.Shutdown();
                return 0;
            }
            if (args is ["--stage7"])
            {
                Stage7Checks.Run(database, databasePath);
                app.Shutdown();
                return 0;
            }

            CheckDatabase(database);
            CheckMainWindow(database);
            CheckText(new TextBox { Text = Sample + "\n第二行" }, database, Sample + "\n第二行");
            Console.WriteLine("PASS UTF-8 text, including a supplementary code point and a line break");
            app.Shutdown();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static void CheckDatabase(WritingDatabase database)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA application_id;";
        Ensure((long)command.ExecuteScalar()! == WritingDatabase.ApplicationId, "application_id");
        command.CommandText = "PRAGMA user_version;";
        Ensure((long)command.ExecuteScalar()! == WritingDatabase.SchemaVersion, "user_version");
        command.CommandText = "PRAGMA encoding;";
        Ensure((string)command.ExecuteScalar()! == "UTF-8", "UTF-8 encoding");
        command.CommandText = "SELECT count(*) FROM settings WHERE name = 'theme';";
        Ensure((long)command.ExecuteScalar()! == 1, "initial settings");
        command.CommandText = "PRAGMA integrity_check;";
        Ensure((string)command.ExecuteScalar()! == "ok", "database integrity");
        command.CommandText = "SELECT sqlite_version();";
        Console.WriteLine($"PASS SQLite {command.ExecuteScalar()} application ID, schema version and integrity");
    }

    private static void CheckMainWindow(WritingDatabase database)
    {
        var window = new MainWindow(database);
        window.Show();
        try
        {
            var home = (FrameworkElement)window.FindName("HomePanel");

            var cards = new[] { "DiaryCard", "BlogCard", "NovelCard", "PoemCard" }
                .Select(name => (Button)window.FindName(name)).ToArray();
            window.UpdateLayout();
            Ensure(cards.All(card => card.ActualWidth > 0 && card.ActualHeight > 0 &&
                card.ActualWidth == cards[0].ActualWidth && card.ActualHeight == cards[0].ActualHeight), "equal card sizes");

            string[] names = ["日记", "博客", "小说", "诗歌"];
            string[] boards = ["Diary", "Blog", "Novel", "Poetry"];
            for (int index = 0; index < cards.Length; index++)
            {
                Ensure(Equals(cards[index].Content, names[index]), names[index]);
                cards[index].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.Dispatcher.Invoke(DispatcherPriority.DataBind, new Action(() => { }));
                string board = boards[index];
                Ensure(((FrameworkElement)window.FindName(board + "Shell")).IsVisible && !home.IsVisible, names[index] + " page");
                ((Button)window.FindName("BackFrom" + board)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Ensure(home.IsVisible, names[index] + " return");
            }
            Console.WriteLine("PASS four equal cards and four section navigation round trips");

            Color initialBackground = ((SolidColorBrush)window.Background).Color;
            Ensure(window.ActiveThemeId == "light" && database.ReadSetting("theme") == "light", "default theme");
            Round2WindowChecks.ApplyTheme(window, "dark");
            Ensure(window.ActiveThemeId == "dark" && database.ReadSetting("theme") == "dark", "dark theme saved");
            Ensure(((SolidColorBrush)window.Background).Color != initialBackground, "dark resources applied immediately");
        }
        finally
        {
            window.Close();
        }

        database.Initialize();
        var reopened = new MainWindow(database);
        reopened.Show();
        try
        {
            Ensure(reopened.ActiveThemeId == "dark", "theme restored after reopen");
            Color darkBackground = ((SolidColorBrush)reopened.Background).Color;
            Round2WindowChecks.ApplyTheme(reopened, "light");
            Ensure(reopened.ActiveThemeId == "light" && database.ReadSetting("theme") == "light", "light theme saved");
            Ensure(((SolidColorBrush)reopened.Background).Color != darkBackground, "light resources applied immediately");
            Console.WriteLine("PASS theme selection, immediate resource updates and database persistence");
        }
        finally
        {
            reopened.Close();
        }
    }

    private static int RunInputWindow(WritingDatabase database)
    {
        var input = new TextBox { Margin = new Thickness(0, 12, 0, 12), MinHeight = 34, FontSize = 20 };
        AutomationProperties.SetName(input, "中文测试文字");
        var save = new Button { Content = "保存并读回", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 5, 12, 5) };
        var result = new TextBlock { Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };
        bool passed = false;
        save.Click += (_, _) =>
        {
            try
            {
                CheckText(input, database, Sample);
                result.Text = "通过 · 雨夜记事𠮷\nU+96E8 U+591C U+8BB0 U+4E8B U+20BB7";
                Console.WriteLine("PASS live WPF TextBox and isolated SQLite: " + Sample);
                passed = true;
            }
            catch (Exception ex)
            {
                result.Text = "未通过 · " + ex.Message;
                passed = false;
            }
        };

        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = "请输入 雨夜记事𠮷", FontSize = 16 });
        panel.Children.Add(input);
        panel.Children.Add(save);
        panel.Children.Add(result);
        var window = new Window
        {
            Title = "本地写作 · 中文输入验收",
            Width = 490,
            Height = 248,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            FontFamily = new FontFamily("Microsoft YaHei UI"),
            Content = panel
        };
        window.Loaded += (_, _) => input.Focus();
        window.Closed += (_, _) => window.Dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
        window.Show();
        Dispatcher.Run();
        return passed ? 0 : 1;
    }

    private static void CheckText(TextBox input, WritingDatabase database, string expected)
    {
        Ensure(input.Text.EnumerateRunes().SequenceEqual(expected.EnumerateRunes()), "输入内容需与指定文字一致。");
        database.WriteSetting("stage1-test-text", input.Text);
        string saved = database.ReadSetting("stage1-test-text") ?? "";
        Ensure(saved.EnumerateRunes().SequenceEqual(expected.EnumerateRunes()), "数据库读回与指定文字不一致。");
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT hex(CAST(value AS BLOB)) FROM settings WHERE name = 'stage1-test-text';";
        Ensure((string)command.ExecuteScalar()! == Convert.ToHexString(Encoding.UTF8.GetBytes(expected)), "UTF-8 bytes");
    }

    private static void Ensure(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
