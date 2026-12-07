using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;

namespace LocalWriter;

public partial class SearchWindow : UserControl
{
    private readonly Func<string?, string, CancellationToken, IReadOnlyList<SearchResult>> _search;
    private readonly Func<SearchResult, bool> _open;
    private string? _board;
    private CancellationTokenSource? _pending;
    private Task _running = Task.CompletedTask;
    private bool _ready;
    private (Guid Id, double Offset)? _position;

    internal SearchWindow(Func<string?, string, CancellationToken, IReadOnlyList<SearchResult>> search, Func<SearchResult, bool> open)
    {
        _search = search;
        _open = open;
        InitializeComponent();
    }

    internal void ShowFor(string? board)
    {
        _ready = false;
        _board = board;
        AllBoards.IsEnabled = board is not null;
        AllBoards.IsChecked = board is null;
        _ready = true;
        StartSearch();
    }

    internal void SetTerm(string term) => SearchInput.Text = term;
    internal void SelectResults() => Results.Focus();
    internal void OpenCurrent() => OpenSelected(this, new RoutedEventArgs());
    internal void Refresh() => StartSearch(restorePosition: true);
    internal void Resume()
    {
        _ready = true;
        StartSearch();
    }

    private void InputChanged(object sender, TextChangedEventArgs e) => StartSearch();
    private void ScopeChanged(object sender, RoutedEventArgs e) => StartSearch();

    private void StartSearch(bool restorePosition = false)
    {
        if (!_ready)
            return;
        CancelSearch();
        var position = restorePosition ? _position : null;
        _position = null;
        string term = SearchInput.Text;
        string? board = AllBoards.IsChecked == true ? null : _board;
        string scope = WorkAddress.BoardName(board);
        if (term.Length == 0)
        {
            Results.ItemsSource = null;
            QueryStatus.Text = $"{scope} · 输入字词或符号搜索标题和正文";
            return;
        }

        var request = new CancellationTokenSource();
        _pending = request;
        Results.ItemsSource = null;
        QueryStatus.Text = $"{scope} · 正在搜索";
        Task query = CompleteSearch(request, board, term, scope, position);
        _running = _running.IsCompleted ? query : Task.WhenAll(_running, query);
    }

    private async Task CompleteSearch(CancellationTokenSource request, string? board, string term, string scope,
        (Guid Id, double Offset)? position)
    {
        using var disposable = request;
        CancellationToken token = request.Token;
        IReadOnlyList<SearchResult>? results = null;
        string? error = null;
        try
        {
            await Task.Delay(140, token).ConfigureAwait(false);
            results = await Task.Run(() => _search(board, term, token), token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (DatabaseBackups.IsDataError(ex) || ex is FormatException)
        {
            error = ex.Message;
        }

        try
        {
            await Dispatcher.InvokeAsync(() =>
            {
                if (_pending != request)
                    return;
                _pending = null;
                if (results is not null && !token.IsCancellationRequested)
                {
                    Results.ItemsSource = results;
                    Results.SelectedIndex = results.Count > 0 ? 0 : -1;
                    if (position is { } stored && results.FirstOrDefault(item => item.Address.Id == stored.Id) is { } previous)
                    {
                        Results.SelectedItem = previous;
                        Dispatcher.InvokeAsync(() =>
                        {
                            if (ReferenceEquals(Results.ItemsSource, results))
                                FindScroll(Results)?.ScrollToVerticalOffset(stored.Offset);
                        }, DispatcherPriority.Loaded);
                    }
                    QueryStatus.Text = $"{scope} · {results.Count} 篇匹配";
                }
                else if (error is not null)
                {
                    QueryStatus.Text = $"搜索失败。{error}";
                }
            });
        }
        catch (TaskCanceledException) when (Dispatcher.HasShutdownStarted) { }
    }

    internal Task StopAndDrain()
    {
        _ready = false;
        CancelSearch();
        return _running;
    }

    private void CancelSearch()
    {
        try { _pending?.Cancel(); }
        catch (ObjectDisposedException) when (Dispatcher.HasShutdownStarted) { }
        _pending = null;
    }

    private void ResultsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OpenSelected(sender, e);
        }
    }

    private void ResultClicked(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(Results, source) is ListBoxItem)
            OpenSelected(sender, e);
    }

    private void OpenSelected(object sender, RoutedEventArgs e)
    {
        if (Results.SelectedItem is not SearchResult result)
            return;
        _position = (result.Address.Id, FindScroll(Results)?.VerticalOffset ?? 0);
        if (_open(result))
            CancelSearch();
        else
        {
            QueryStatus.Text = "无法打开结果。请查看主窗口中的提示。";
        }
    }

    private static ScrollViewer? FindScroll(DependencyObject view)
    {
        if (view is ScrollViewer scroll)
            return scroll;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(view); i++)
            if (FindScroll(VisualTreeHelper.GetChild(view, i)) is { } found)
                return found;
        return null;
    }
}
