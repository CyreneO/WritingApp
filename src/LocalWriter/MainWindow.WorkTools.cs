using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace LocalWriter;

public partial class MainWindow
{
    private readonly LibraryStore _library;
    private readonly MarkdownExporter _exporter;
    private SearchWindow? _search;
    private Task _searchDrain = Task.CompletedTask;
    private string? _currentBoard;
    private bool _exportRunning;
    private long _openRequest;
    private Action? _restoreSearchOrigin;
    private bool _searchScopeOpen;

    private void DisplayBoard(string? board)
    {
        _currentBoard = board;
        HomePanel.Visibility = board is null ? Visibility.Visible : Visibility.Collapsed;
        PageCanvas.Visibility = board is null ? Visibility.Collapsed : Visibility.Visible;
        DiaryShell.Visibility = board == "diary" ? Visibility.Visible : Visibility.Collapsed;
        BlogShell.Visibility = board == "blog" ? Visibility.Visible : Visibility.Collapsed;
        NovelShell.Visibility = board == "chapter" ? Visibility.Visible : Visibility.Collapsed;
        PoetryShell.Visibility = board == "poem" ? Visibility.Visible : Visibility.Collapsed;
        TagsButton.Visibility = LibraryStore.SupportsTags(board) ? Visibility.Visible : Visibility.Collapsed;
        foreach (var button in new[] { BackFromDiary, BackFromBlog, BackFromNovel, BackFromPoetry })
            button.Content = _restoreSearchOrigin is null ? "返回首页" : "返回搜索结果";
    }

    private bool FlushCurrent() => _currentBoard switch
    {
        "diary" => _diary.TryFlush(),
        "blog" => _blog.TryFlush(),
        "chapter" => _novel.TryFlush(),
        "poem" => _poetry.TryFlush(),
        _ => true
    };

    private bool PrepareCurrent() => _currentBoard switch
    {
        "diary" => _diary.TryPrepare(),
        "blog" => _blog.TryPrepare(),
        "chapter" => _novel.TryPrepare(),
        "poem" => _poetry.TryPrepare(),
        _ => true
    };

    private bool LeaveCurrent() => _currentBoard switch
    {
        "diary" => _diary.TryLeave(),
        "blog" => _blog.TryLeave(),
        "chapter" => _novel.TryLeave(),
        "poem" => _poetry.TryLeave(),
        _ => true
    };

    private bool HasUnsaved() => _currentBoard switch
    {
        "diary" => _diary.HasUnsaved,
        "blog" => _blog.HasUnsaved,
        "chapter" => _novel.HasUnsaved,
        "poem" => _poetry.HasUnsaved,
        _ => false
    };

    private Guid? CurrentWork() => _currentBoard switch
    {
        "diary" => _diary.CurrentWork,
        "blog" => _blog.CurrentWork,
        "chapter" => _novel.CurrentWork,
        "poem" => _poetry.CurrentWork,
        _ => null
    };

    private void SearchTextChanged(object sender, TextChangedEventArgs e)
    {
        if (SearchHost is null || _dataBusy)
            return;
        string term = TopSearchInput.Text;
        if (term.Length == 0)
        {
            _search?.SetTerm("");
            SetSearchVisible(false);
            _searchScopeOpen = false;
            return;
        }
        _search ??= new SearchWindow(_library.Search, OpenCandidate);
        SearchHost.Content = _search;
        if (!_searchScopeOpen)
        {
            _search.ShowFor(_currentBoard);
            _searchScopeOpen = true;
        }
        _search.SetTerm(term);
        SetSearchVisible(true);
    }

    internal bool OpenFound(SearchResult result)
    {
        if (_exportRunning || _dataBusy || !LeaveCurrent())
            return false;
        return OpenResult(result);
    }

    private void SearchFieldKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
            TopSearchInput.Clear();
        else if (SearchCanvas.Visibility == Visibility.Visible && e.Key == System.Windows.Input.Key.Down)
            _search?.SelectResults();
        else if (SearchCanvas.Visibility == Visibility.Visible && e.Key == System.Windows.Input.Key.Enter)
            _search?.OpenCurrent();
        else
            return;
        e.Handled = true;
    }

    private void DismissSearch(object sender, RoutedEventArgs e) => TopSearchInput.Clear();

    private void SetSearchVisible(bool visible)
    {
        SearchCanvas.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        UpdatePageAccess();
    }

    private bool OpenCandidate(SearchResult result)
    {
        if (_dataBusy || _exportRunning || !LeaveCurrent())
            return false;
        _restoreSearchOrigin?.Invoke();
        string? origin = _currentBoard;
        string kind = result.Address.Kind;
        var originalPage = BoardHost(kind).Content;
        var scroll = BoardScroll(kind);
        double offset = scroll.VerticalOffset;
        AttachBoard(kind);
        _restoreSearchOrigin = () =>
        {
            _restoreSearchOrigin = null;
            ++_openRequest;
            AttachBoard(kind, (UserControl)originalPage);
            DisplayBoard(origin);
            if (origin == kind)
            {
                switch (kind)
                {
                    case "diary": _diary.RefreshAfterSearch(); break;
                    case "blog": _blog.RefreshAfterSearch(); break;
                    case "chapter": _novel.RefreshAfterSearch(); break;
                    case "poem": _poetry.RefreshAfterSearch(); break;
                }
            }
            Dispatcher.InvokeAsync(() => scroll.ScrollToVerticalOffset(offset), DispatcherPriority.Loaded);
        };
        SetSearchVisible(false);
        if (OpenResult(result))
            return true;
        _restoreSearchOrigin.Invoke();
        SetSearchVisible(true);
        return false;
    }

    private bool BackToCandidates()
    {
        if (_restoreSearchOrigin is not { } restore)
            return false;
        if (LeaveCurrent())
        {
            restore();
            if (TopSearchInput.Text.Length != 0)
            {
                SetSearchVisible(true);
                _search?.Refresh();
            }
        }
        return true;
    }

    private void ResetSearch()
    {
        _restoreSearchOrigin = null;
        _searchScopeOpen = false;
        StopSearch();
        _search = null;
        SearchHost.Content = null;
        TopSearchInput.Clear();
        SetSearchVisible(false);
    }

    private void StopSearch()
    {
        if (_search is not null)
            _searchDrain = Task.WhenAll(_searchDrain, _search.StopAndDrain());
        _searchScopeOpen = false;
    }

    private bool OpenResult(SearchResult result)
    {
        var address = result.Address;
        long request = ++_openRequest;
        DisplayBoard(address.Kind);
        bool opened = address.Kind switch
        {
            "diary" => _diary.OpenFound(address),
            "blog" => _blog.OpenFound(address),
            "chapter" => _novel.OpenFound(address),
            "poem" => _poetry.OpenFound(address),
            _ => false
        };
        if (opened)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (request != _openRequest || CurrentWork() != address.Id)
                    return;
                var editor = EditorFor(address.Kind);
                if (!editor.IsReading)
                    return;
                if (LibraryStore.SupportsTags(address.Kind))
                    editor.ShowTags(result.Tags, result.Term);
                if (!result.OnlyTag)
                    editor.Highlight(result.Term);
            }, DispatcherPriority.Loaded);
        }
        return opened;
    }

    private Guid? ReadyWork(string action)
    {
        if (!PrepareSnapshot(action))
            return null;
        var id = CurrentWork();
        if (id is null)
            MessageBox.Show(this, "请先打开一篇已保存的作品。", action, MessageBoxButton.OK, MessageBoxImage.Information);
        return id;
    }

    private async void EditTags(object sender, RoutedEventArgs e)
    {
        string? kind = _currentBoard;
        if (!LibraryStore.SupportsTags(kind) || ActivePage is not null || SearchCanvas.Visibility == Visibility.Visible || !PrepareCurrent())
            return;
        if (CurrentWork() is not Guid id)
        {
            MessageBox.Show(this, "请先打开一篇作品。", "作品标签", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            var saved = _library.ReadTags(id);
            var pending = kind == "blog" ? _blog.DraftTags : _poetry.DraftTags;
            if (await EditorDialog.ReadTags(this, pending ?? saved) is not { } tags || CurrentWork() != id)
                return;
            var normalized = LibraryStore.NormalizeTags(tags);
            if (normalized.SequenceEqual(pending ?? saved))
                return;
            var change = normalized.SequenceEqual(saved) ? null : normalized;
            if (kind == "blog")
                _blog.EditDraftTags(change);
            else
                _poetry.EditDraftTags(change);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException)
        {
            MessageBox.Show(this, ex.Message, "作品标签", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private bool PrepareSnapshot(string action)
    {
        if (!PrepareCurrent())
            return false;
        if (_database.ReadSavePreference().Automatic)
            return FlushCurrent();
        if (!HasUnsaved())
            return true;
        var decision = DecideSnapshot?.Invoke() ?? (MessageBox.Show(this, "当前有未保存的稿件。\n\n是：先保存再继续\n否：使用上次保存的版本\n取消：返回",
            action, MessageBoxButton.YesNoCancel, MessageBoxImage.Information, MessageBoxResult.No) switch
        {
            MessageBoxResult.Yes => DraftDecision.Save,
            MessageBoxResult.No => DraftDecision.Discard,
            _ => DraftDecision.Cancel
        });
        return decision == DraftDecision.Discard || decision == DraftDecision.Save && FlushCurrent();
    }

    internal Func<DraftDecision>? DecideSnapshot { get; set; }

    private void ShowDataMenu(object sender, RoutedEventArgs e)
    {
        DataButton.ContextMenu.PlacementTarget = DataButton;
        DataButton.ContextMenu.IsOpen = true;
    }

    private void ExportOne(object sender, RoutedEventArgs e)
    {
        if (ReadyWork("导出单篇") is not Guid id)
            return;
        try
        {
            var work = _library.ReadExport(id);
            var choice = new SaveFileDialog
            {
                Title = "导出单篇 Markdown", Filter = "Markdown (*.md)|*.md",
                FileName = MarkdownExporter.FileName(work), DefaultExt = ".md", AddExtension = true, OverwritePrompt = true
            };
            choice.InitialDirectory = ExportInitialDirectory();
            if (choice.ShowDialog(this) != true)
                return;
            _exporter.WriteOne(work, choice.FileName, overwrite: System.IO.File.Exists(choice.FileName));
            MessageBox.Show(this, $"已导出 1 篇作品。\n{choice.FileName}", "导出完成");
        }
        catch (Exception ex) when (ex is ExportFailure or SqliteException or InvalidOperationException)
        {
            MessageBox.Show(this, ex.Message, "导出单篇失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void ExportAll(object sender, RoutedEventArgs e)
    {
        if (_exportRunning || !PrepareSnapshot("全部导出"))
            return;
        var choice = new OpenFolderDialog { Title = "选择全部导出的上级文件夹" };
        choice.InitialDirectory = ExportInitialDirectory();
        if (choice.ShowDialog(this) != true)
            return;

        _exportRunning = true;
        IsEnabled = false;
        string message;
        bool succeeded;
        try
        {
            var report = await Task.Run(() => _exporter.WriteAll(choice.FolderName));
            message = $"{report.Summary}\n{report.Root}";
            succeeded = true;
        }
        catch (ExportFailure ex)
        {
            message = ex.Message;
            succeeded = false;
        }
        finally
        {
            IsEnabled = true;
            _exportRunning = false;
        }
        MessageBox.Show(this, message, succeeded ? "全部导出完成" : "全部导出失败", MessageBoxButton.OK,
            succeeded ? MessageBoxImage.Information : MessageBoxImage.Error);
    }

    internal string ExportInitialDirectory(Action? unavailable = null)
    {
        string? choice = _database.ReadExportDirectory();
        if (choice is null)
            return "";
        if (ExportDirectory.Resolve(choice) is { } path)
            return path;

        if (unavailable is not null)
            unavailable();
        else
            MessageBox.Show(this, "设置中的导出目录已移动、删除或无法写入。请在接下来的选择器中重新选择。",
                "Markdown 导出", MessageBoxButton.OK, MessageBoxImage.Information);
        return "";
    }
}
