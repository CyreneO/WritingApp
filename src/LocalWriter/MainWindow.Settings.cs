using System.Windows;

namespace LocalWriter;

public partial class MainWindow
{
    private MarkdownEditor EditorFor(string kind) => kind switch
    {
        "diary" => _diary.WorkEditor,
        "blog" => _blog.WorkEditor,
        "chapter" => _novel.WorkEditor,
        "poem" => _poetry.WorkEditor,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    internal bool TrySetMarkdown(string kind, bool enabled)
    {
        if (_dataBusy || _exportRunning || _currentBoard == kind &&
            (!PrepareCurrent() || _database.ReadSavePreference().Automatic && !FlushCurrent()))
            return false;
        _database.SetMarkdownEnabled(kind, enabled);
        EditorFor(kind).SetMarkdownEnabled(enabled);
        return true;
    }

    internal bool TrySetSavePreference(SavePreference preference)
    {
        if (_dataBusy || _exportRunning || !PrepareCurrent())
            return false;
        _database.WriteSavePreference(preference);
        ApplySavePreference(preference);
        return true;
    }

    private void ApplySavePreference(SavePreference preference)
    {
        _diary.ConfigureSaving(preference);
        _blog.ConfigureSaving(preference);
        _novel.ConfigureSaving(preference);
        _poetry.ConfigureSaving(preference);
    }

    internal void SetTextSize(int size)
    {
        _database.WriteTextSize(size);
        foreach (var (kind, _) in EditorSettingsWindow.Boards)
            EditorFor(kind).SetTextSize(size);
    }

    private void ShowSettings(object sender, RoutedEventArgs e)
    {
        if (_dataBusy || _exportRunning || ActivePage is not null || !PrepareCurrent())
            return;
        try
        {
            PushPage("设置", new EditorSettingsWindow(this, _database));
        }
        catch (Exception ex) when (DatabaseBackups.IsDataError(ex))
        {
            MessageBox.Show(this, ex.Message, "设置", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
