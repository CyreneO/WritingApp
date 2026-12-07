using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LocalWriter;
using static LocalWriter.Stage1Checks.Round2WindowChecks;

namespace LocalWriter.Stage1Checks;

internal static class Round2ThemeChecks
{
    internal static void Run(WritingDatabase database, string scratch, string? evidence)
    {
        var source = new DatabaseBackups(database);
        source.OpenAndUpgrade();
        var store = new ThemeStore(database);
        var diary = new DiaryStore(database);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var entry = diary.Save(diary.Create(today) with { Title = "雨夜记事", Body = "## 灯下\n\n路过**石桥**，最后一句𠮷。" });
        var library = new LibraryStore(database);
        Round2LegacyFixture.SeedTags(database, entry.Id, ["雨夜", "測試"]);
        string original = Path.Combine(scratch, "檐前背景.png");
        CreatePhoto(original);
        var window = new MainWindow(database);
        window.Show();
        try
        {
            var canvas = (FrameworkElement)window.FindName("PageCanvas");
            Check(canvas.Margin == new Thickness(24, 24, 24, 16), "preset margin before editing");
            SaveImage(window, evidence, "01-浅色首页.png");
            OpenNew(window, original, apply: false);
            Check(store.Current().IsPreset && Directory.GetFiles(store.DirectoryPath, "*.json").Length == 0,
                "cancel preview leaves no new external or committed config");
            OpenNew(window, original, apply: true);
            var custom = store.Current();
            Check(custom.Name == "雨夜" && custom.ImageBytes is not null && window.Background is DrawingBrush &&
                canvas.Margin == new Thickness(71, 32, 35, 25), "UI saves picture, selected theme and four edges");
            var externalImage = Path.Combine(store.DirectoryPath, custom.Configuration.Image!);
            Check(File.ReadAllBytes(original).AsSpan().SequenceEqual(File.ReadAllBytes(externalImage)), "managed copy is exact");
            SaveImage(window, evidence, "02-自定义首页.png");
            var hit = library.Search(null, "石桥", default).Single();
            Check(window.OpenFound(hit), "open diary under custom theme");
            var page = (FrameworkElement)((ContentControl)window.FindName("DiaryHost")).Content;
            var markdown = Editor(page);
            WaitFor(() => HasMarkedRun(markdown, "石桥"), "reading highlights with custom theme");
            SaveImage(window, evidence, "03-自定义阅读.png");
            markdown.BeginEdit();
            WaitFor(() => !HasMarkedRun(markdown, "石桥") && Rendered(markdown).Contains("石桥"),
                "custom editing preview refreshes without search marks");
            Check(markdown.Source.ActualWidth >= 155 && markdown.Reader.ActualWidth >= 155, "both panes visible at the default window width");
            var paragraph = markdown.Reader.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().Last();
            Check(Math.Abs(paragraph.ContentEnd.GetCharacterRect(System.Windows.Documents.LogicalDirection.Backward).Top -
                paragraph.ContentStart.GetCharacterRect(System.Windows.Documents.LogicalDirection.Forward).Top) < 3,
                "short Chinese prose uses the arranged preview width");
            SaveImage(window, evidence, "04-自定义双栏.png");

            File.Move(original, original + ".moved");
            window.Close();
            window = new MainWindow(database);
            window.Show();
            Check(window.ActiveThemeId == custom.Id && window.Background is DrawingBrush, "original photo can be moved");
            string json = Path.Combine(store.DirectoryPath, custom.Id + ".json");
            var edited = custom.Configuration with { Name = "雨夜 · 手工调整", TextColor = "#F4E4D5" };
            File.WriteAllText(json, edited.ToJson());
            ReadLibraryAndClose(window, expectedError: null);
            Check(store.Current().Configuration == edited, "opening theme library commits valid hand edits");
            var unused = ThemeStore.Preset("light").Configuration with { Id = "test-extra", Name = "手工新增" };
            File.WriteAllText(Path.Combine(store.DirectoryPath, unused.Id + ".json"), unused.ToJson());
            File.WriteAllText(json, (edited with { TextColor = "#NOTHEX" }).ToJson());
            ReadLibraryAndClose(window, "textColor");
            Check(store.Current().Configuration == edited, "invalid JSON retains last valid active theme");
            string badDestination = Path.Combine(scratch, "invalid-theme-backup.db");
            try
            {
                source.Backup(badDestination, overwrite: false);
                throw new InvalidOperationException("Backup accepted invalid external theme");
            }
            catch (InvalidDataException ex)
            {
                Check(ex.Message.Contains("textColor") && !File.Exists(badDestination), "backup reports invalid field without writing");
            }
            File.WriteAllText(json, (edited with { Margins = new(-1, 35, 25, 71) }).ToJson());
            ReadLibraryAndClose(window, "margins.top");
            File.WriteAllText(json, edited.ToJson());
            File.Move(externalImage, externalImage + ".moved");
            ReadLibraryAndClose(window, "image");
            Check(store.VisibleCurrent() is { ImageBytes: null, Warning: not null }, "missing managed file falls back to solid color");
            File.Move(externalImage + ".moved", externalImage);

            string snapshot = Path.Combine(scratch, "主题和作品.db");
            var snapshotTask = window.Dispatcher.InvokeAsync(() => window.BackupTo(snapshot)).Task.Unwrap();
            WaitFor(() => snapshotTask.IsCompleted, "single backup");
            Check(snapshotTask.GetAwaiter().GetResult()?.Theme == edited.Name &&
                !File.Exists(snapshot + "-wal"), "backup syncs latest valid JSON and reports the actual theme name");

            var other = new WritingDatabase(Path.Combine(scratch, "另一台电脑 曾𠮷", "writing.db"));
            var otherBackups = new DatabaseBackups(other);
            otherBackups.OpenAndUpgrade();
            var otherThemes = new ThemeStore(other);
            var otherDiary = new DiaryStore(other);
            var originalEntry = otherDiary.Save(otherDiary.Create(today) with { Title = "恢复前原稿", Body = "原有内容。" });
            var previousConfig = ThemeStore.Preset("dark").Configuration with { Id = "test-previous", Name = "原有主题" };
            otherThemes.Save(new(previousConfig, null));
            var otherWindow = new MainWindow(other);
            otherWindow.Show();
            try
            {
                RestoreWindow(otherWindow, snapshot, confirm: false);
                Check(otherThemes.Current().Id == previousConfig.Id && otherDiary.ReadDay(today).Single() == originalEntry,
                    "cancel restore keeps prior theme, files and works");
                RestoreWindow(otherWindow, snapshot, confirm: true);
                Check(otherWindow.ActiveThemeId == custom.Id && otherWindow.Background is DrawingBrush &&
                    otherDiary.ReadDay(today).Single().Body == entry.Body && new LibraryStore(other).ReadTags(entry.Id).Length == 2 &&
                    otherThemes.Refresh().Themes.Any(theme => theme.Id == unused.Id) &&
                    File.ReadAllBytes(Path.Combine(otherThemes.DirectoryPath, edited.Image!)).AsSpan().SequenceEqual(custom.ImageBytes),
                    "backing up one file transfers works, tags, images and other themes to new directory");
            }
            finally { otherWindow.Close(); }

            using (var prepared = otherBackups.PrepareRestore(otherBackups.PreviousSnapshot))
            {
                var fail = new DatabaseBackups(other, (_, _) => throw new IOException("verification forced a replacement failure"));
                try { fail.Restore(prepared, () => { }); throw new InvalidOperationException("Replacement did not fail"); }
                catch (RestoreFailure ex) { Check(ex.OriginalRecovered, "replacement failure preserves coherent previous state"); }
                Check(otherThemes.Current().Id == custom.Id && otherDiary.ReadDay(today).Single().Id == entry.Id,
                    "replacement failure keeps prior custom theme and works");
            }

            string damaged = Path.Combine(scratch, "损坏配置.db");
            File.Copy(snapshot, damaged);
            using (var broken = new WritingDatabase(damaged).OpenConnection())
            using (var command = broken.CreateCommand())
            {
                command.CommandText = "UPDATE custom_themes SET configuration = '{}' WHERE id = $id;";
                command.Parameters.AddWithValue("$id", custom.Id);
                command.ExecuteNonQuery();
            }
            try { using var bad = otherBackups.PrepareRestore(damaged); throw new InvalidOperationException("Invalid JSON restored"); }
            catch (InvalidDataException) { }
            Check(otherThemes.Current().Id == custom.Id, "damaged configuration cannot replace current theme");

            string alternate = Path.Combine(scratch, "恢复中断目标.db");
            store.Select(ThemeStore.Preset("dark"));
            source.Backup(alternate, overwrite: false);
            using var child = Process.Start(Child(other.DatabasePath, alternate))!;
            Check(child.WaitForExit(12000) && child.ExitCode == 64, "child stops after database and directory swap");
            Check(otherBackups.RecoverPendingOrMissing() && otherThemes.Current().Id == custom.Id &&
                File.Exists(Path.Combine(otherThemes.DirectoryPath, edited.Image!)) &&
                otherDiary.ReadDay(today).Single().Id == entry.Id, "interruption rolls database and directory back together");
            Console.WriteLine("PASS visual theme cancel/save, 4400x2500 PNG, four margins, JSON reload/validation, missing-image fallback, single-file transfer, damaged restore, disk failure and process interruption.");
        }
        finally { window.Close(); }
    }

    internal static int Interrupt(string databasePath, string source)
    {
        var database = new WritingDatabase(databasePath);
        using var lease = DatabaseLease.Acquire(databasePath);
        var backups = new DatabaseBackups(database);
        backups.OpenAndUpgrade();
        using var prepared = backups.PrepareRestore(source);
        backups.Restore(prepared, () => Environment.Exit(64));
        return 1;
    }

    private static ProcessStartInfo Child(string database, string snapshot)
    {
        string executable = Environment.ProcessPath ?? throw new InvalidOperationException("Test executable path is unavailable.");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(Round2ThemeChecks).Assembly.Location);
        start.ArgumentList.Add("--round2-theme-interrupt");
        start.ArgumentList.Add(database);
        start.ArgumentList.Add(snapshot);
        return start;
    }

    private static void RestoreWindow(MainWindow window, string snapshot, bool confirm)
    {
        var task = window.Dispatcher.InvokeAsync(() => window.RestoreFrom(snapshot, (_, _) => confirm)).Task.Unwrap();
        WaitFor(() => task.IsCompleted, "restore operation completes");
        Check(task.GetAwaiter().GetResult() == confirm, "restore follows confirmation");
    }

    private static void OpenNew(MainWindow window, string photo, bool apply)
    {
        Click(window, "ThemeButton");
        var library = (ThemeLibraryWindow)window.ActivePage!;
        Click(library, "NewButton");
        var editor = (ThemeEditorWindow)window.ActivePage!;
        Set(editor, "ThemeName", "雨夜");
        Set(editor, "LeftEdge", "71");
        Set(editor, "TopEdge", "32");
        Set(editor, "BottomEdge", "25");
        Set(editor, "RightEdge", "35");
        Set(editor, "BackgroundColor", "#2B3543");
        Set(editor, "PanelColor", "#233140");
        Set(editor, "TextColor", "#FFF3E4");
        Set(editor, "MutedColor", "#E3D3C4");
        Set(editor, "AccentColor", "#F3B376");
        editor.ImportImage(photo);
        if (apply)
        {
            Click(editor, "SaveButton");
            Check(ReferenceEquals(window.ActivePage, library), "theme editor returned: " + ((TextBlock)editor.FindName("Validation")).Text);
        }
        else
            window.PopPage();
        window.PopPage();
    }

    private static void ReadLibraryAndClose(MainWindow window, string? expectedError)
    {
        Click(window, "ThemeButton");
        var library = (ThemeLibraryWindow)window.ActivePage!;
        string message = ((TextBlock)library.FindName("Errors")).Text;
        window.PopPage();
        Check(expectedError is null ? message.Length == 0 : message.Contains(expectedError, StringComparison.Ordinal),
            "theme library field diagnostic: " + message);
    }

    private static void Set(FrameworkElement host, string name, string value) =>
        ((TextBox)host.FindName(name)).Text = value;

    internal static void CreatePhoto(string path)
    {
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle(new LinearGradientBrush(Colors.SteelBlue, Colors.MidnightBlue, 53), null, new(0, 0, 4400, 2500));
            context.DrawEllipse(new SolidColorBrush(Color.FromRgb(246, 219, 169)), null, new(3400, 510), 325, 325);
        }
        var bitmap = new RenderTargetBitmap(4400, 2500, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        WritePng(bitmap, path);
    }

    internal static void SaveImage(Window window, string? evidence, string name)
    {
        if (evidence is null)
            return;
        Directory.CreateDirectory(evidence);
        var root = (FrameworkElement)window.Content;
        window.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var area = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            dc.DrawRectangle(window.Background, null, area);
            dc.DrawRectangle(new VisualBrush(root)
            {
                ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area,
                Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top
            }, null, area);
        }
        bitmap.Render(visual);
        WritePng(bitmap, Path.Combine(evidence, name));
    }

    private static void WritePng(BitmapSource bitmap, string path)
    {
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        png.Save(stream);
    }
}
