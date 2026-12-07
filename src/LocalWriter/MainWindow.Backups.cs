using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace LocalWriter;

public partial class MainWindow
{
    private readonly DatabaseBackups _backups;
    private bool _dataBusy;
    private bool _libraryUnavailable;

    private async void BackupDatabase(object sender, RoutedEventArgs e)
    {
        if (_dataBusy || _exportRunning)
            return;
        var choice = new SaveFileDialog
        {
            Title = "备份写作数据库", Filter = "写作数据库 (*.db)|*.db",
            FileName = $"本地写作备份-{DateTime.Now:yyyyMMdd-HHmmss}.db",
            DefaultExt = ".db", OverwritePrompt = true
        };
        if (choice.ShowDialog(this) != true)
            return;
        try
        {
            if (await BackupTo(choice.FileName, File.Exists(choice.FileName)) is { } info)
                MessageBox.Show(this, $"备份已校验。\n{choice.FileName}\n\n{info.Summary}", "数据库备份", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) when (DatabaseBackups.IsDataError(ex))
        {
            MessageBox.Show(this, $"备份失败。\n{choice.FileName}\n\n{ex.Message}", "数据库备份", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    internal async Task<LibraryInfo?> BackupTo(string destination, bool overwrite = false)
    {
        if (_dataBusy || _exportRunning || !PrepareSnapshot("备份数据库"))
            return null;
        BeginDataOperation();
        try
        {
            await _searchDrain;
            return await Task.Run(() => _backups.Backup(destination, overwrite));
        }
        finally
        {
            EndDataOperation();
        }
    }

    private async void RestoreDatabase(object sender, RoutedEventArgs e)
    {
        if (_dataBusy || _exportRunning)
            return;
        var choice = new OpenFileDialog
        {
            Title = "选择写作备份", Filter = "写作数据库 (*.db;*.sqlite;*.sqlite3)|*.db;*.sqlite;*.sqlite3|所有文件|*.*",
            CheckFileExists = true
        };
        if (choice.ShowDialog(this) != true)
            return;

        try
        {
            if (await RestoreFrom(choice.FileName, ConfirmRestore))
                MessageBox.Show(this, $"已恢复写作库并重新加载首页。\n恢复前的快照：\n{_backups.PreviousSnapshot}",
                    "从备份恢复", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (RestoreFailure ex) when (!ex.OriginalRecovered)
        {
            MessageBox.Show(this, ex.Message, "恢复需要处理", MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
        catch (Exception ex) when (DatabaseBackups.IsDataError(ex))
        {
            MessageBox.Show(this, ex.Message, "从备份恢复", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    internal async Task<bool> RestoreFrom(string source, Func<PreparedRestore, LibraryInfo, bool> confirm)
    {
        if (_dataBusy || _exportRunning)
            return false;
        BeginDataOperation();
        try
        {
            await _searchDrain;
            using var prepared = await Task.Run(() => _backups.PrepareRestore(source));
            var current = await Task.Run(_backups.InspectCurrent);
            if (!confirm(prepared, current) || !LeaveCurrent())
                return false;
            await Task.Run(() => _backups.Restore(prepared, () => Dispatcher.Invoke(ReloadLibrary)));
            return true;
        }
        catch (RestoreFailure ex) when (!ex.OriginalRecovered)
        {
            _libraryUnavailable = true;
            throw;
        }
        finally
        {
            EndDataOperation();
        }
    }

    private bool ConfirmRestore(PreparedRestore prepared, LibraryInfo current)
    {
        string details = $"来源：{prepared.Source}\n原结构版本 {prepared.SourceVersion}，{prepared.Info.Summary}\n\n"
            + $"将被替换：{_database.DatabasePath}\n{current.Summary}\n\n"
            + "确认后处理未保存稿件并保存恢复前的快照，然后替换整个写作库。继续恢复？";
        return MessageBox.Show(this, details, "确认恢复写作库", MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    private void BeginDataOperation()
    {
        _dataBusy = true;
        IsEnabled = false;
        StopSearch();
    }

    private void EndDataOperation()
    {
        _dataBusy = false;
        IsEnabled = !_libraryUnavailable;
        if (!_libraryUnavailable && SearchCanvas.Visibility == Visibility.Visible && TopSearchInput.Text.Length > 0)
        {
            _search?.Resume();
            _searchScopeOpen = true;
        }
    }
}
