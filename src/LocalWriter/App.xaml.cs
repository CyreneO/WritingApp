using System.IO;
using System.Windows;

namespace LocalWriter;

public partial class App : Application
{
    private FileStream? _lease;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        string dataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "本地写作");
        try
        {
            if (e.Args is ["--data-directory", var path] && Path.IsPathFullyQualified(path))
                dataFolder = Path.GetFullPath(path);
            else if (e.Args.Length > 0)
                throw new ArgumentException("如需使用独立数据目录，请用 --data-directory 后接本机绝对路径。");

            var database = new WritingDatabase(Path.Combine(dataFolder, "writing.db"));
            _lease = DatabaseLease.Acquire(database.DatabasePath);
            var backups = new DatabaseBackups(database);
            bool recovered = backups.RecoverPendingOrMissing();
            backups.OpenAndUpgrade();
            MainWindow = new MainWindow(database);
            MainWindow.Show();
            if (recovered)
                MessageBox.Show(MainWindow, "上次恢复中断，已重新打开恢复前的写作库。", "本地写作", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) when (DatabaseBackups.IsDataError(ex))
        {
            MessageBox.Show($"无法打开写作数据库。\n\n{dataFolder}\n\n{ex.Message}",
                "本地写作", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(ex is DatabaseInUseException ? 2 : 1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _lease?.Dispose();
        base.OnExit(e);
    }
}
