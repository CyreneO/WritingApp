using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;

namespace LocalWriter;

public partial class MarkdownEditor : UserControl
{
    private enum Mode { Read, Edit, Conversion, SearchSource }
    private sealed record Frame(string Text, WorkBodyFormat Format, PoemLayout? Layout, PoemGenre? Genre,
        ReadingLayout ReadingLayout, string Search, int? Page, int Caret, double Scale);
    private TextBox _title = null!;
    private Func<bool> _flush = null!;
    private Func<bool> _leave = null!;
    private Action? _modeChanged;
    private CancellationTokenSource? _render;
    private Frame? _requested;
    private PoemLayout? _layout;
    private PoemGenre? _genre;
    private bool _hasWork;
    private Mode _mode;
    private string _search = "";
    private int? _page;
    private int _displayedPage;
    private bool _markdownEnabled = true;
    private double _scale = 1;
    internal TextBox Source => SourceBox;
    internal RichTextBox Reader => DocumentBox;
    internal WorkBodyFormat Format { get; private set; }
    internal bool IsEditing => _mode == Mode.Edit;
    internal bool IsReading => _mode == Mode.Read;
    internal bool ShowsPreview => DocumentBox.Visibility == Visibility.Visible;
    internal void ShowTags(IEnumerable<string> names, string term = "") =>
        WorkTags.ItemsSource = names.Select(name => new SearchTag(name, term)).ToArray();
    internal ReadingLayout ReadingLayout { get; set; }

    internal void SetTextSize(int percent)
    {
        _scale = percent / 100d;
        SourceBox.FontSize = 15 * _scale;
        UpdatePreview(immediate: true);
    }

    internal void SetMarkdownEnabled(bool enabled)
    {
        if (_markdownEnabled == enabled)
            return;
        _markdownEnabled = enabled;
        if (_hasWork)
        {
            var mode = _mode switch
            {
                Mode.Conversion when !enabled => Mode.Edit,
                Mode.Edit when enabled && Format == WorkBodyFormat.PlainText => Mode.Conversion,
                _ => _mode
            };
            SetMode(mode);
        }
    }

    public MarkdownEditor()
    {
        InitializeComponent();
        Unloaded += (_, _) => CancelRender();
        Loaded += (_, _) => UpdatePreview();
    }

    internal void Wire(TextBox title, Func<bool> flush, Func<bool> leave, Action? modeChanged = null)
    {
        _title = title;
        _flush = flush;
        _leave = leave;
        _modeChanged = modeChanged;
    }

    internal void Open(string? text, WorkBodyFormat format, bool editing = false, PoemLayout? layout = null, PoemGenre? genre = null)
    {
        CancelRender();
        _search = "";
        _page = null;
        Pagination.Visibility = Visibility.Collapsed;
        _hasWork = text is not null;
        _layout = layout;
        _genre = genre;
        Format = format;
        EditorComposition.LoadText(SourceBox, text ?? "");
        DocumentBox.Document = new FlowDocument();
        SetMode(editing ? Mode.Edit : Mode.Read);
    }

    internal void SetLayout(PoemLayout layout, PoemGenre? genre = null)
    {
        _layout = layout;
        _genre = genre;
        UpdatePreview();
    }

    internal void BeginEdit()
    {
        if (!_hasWork || !_flush())
            return;
        _search = "";
        WorkHighlights.Clear(_title);
        WorkHighlights.Clear(SourceBox);
        SetMode(!_markdownEnabled || Format == WorkBodyFormat.Markdown ? Mode.Edit : Mode.Conversion);
        if (IsEditing)
            SourceBox.Focus();
    }

    internal void Highlight(string term)
    {
        if (!_hasWork || term.Length == 0)
            return;
        _search = term;
        _page = null;
        WorkHighlights.Mark(_title, term);
        SetMode(Mode.Read);
    }

    internal void UpdatePreview(bool immediate = false)
    {
        if (!_hasWork || _title is null || !IsLoaded || !ShowsPreview)
            return;
        WorkBodyFormat format = _mode == Mode.Conversion ? WorkBodyFormat.Markdown : Format;
        string text = SourceBox.Text;
        if (_requested is { } previous && previous.Text != text)
            _page = null;
        var frame = new Frame(text, format, _layout, _genre, ReadingLayout, _mode == Mode.Read ? _search : "", _page,
            IsEditing ? SourceBox.CaretIndex : 0, _scale);
        if (_requested is { } old && frame with { Caret = old.Caret } == old)
            return;
        CancelRender();
        _requested = frame;
        var request = new CancellationTokenSource();
        _render = request;
        _ = DrawAsync(frame, request, immediate);
    }

    private async Task DrawAsync(Frame frame, CancellationTokenSource request, bool immediate)
    {
        CancellationToken token = request.Token;
        try
        {
            await Task.Delay(immediate ? 1 : 160, token).ConfigureAwait(false);
            var content = MarkdownRenderer.Parse(frame.Text, frame.Format, frame.Layout, token, frame.ReadingLayout);
            await Dispatcher.InvokeAsync(() => DrawFrame(frame, content, token), DispatcherPriority.Background, token)
                .Task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (!Dispatcher.HasShutdownStarted)
                _ = Dispatcher.InvokeAsync(() =>
                {
                    if (_render == request)
                        _render = null;
                    request.Dispose();
                });
            else
                request.Dispose();
        }
    }

    private void DrawFrame(Frame frame, MarkdownRenderer.Content content, CancellationToken token)
    {
        if (token.IsCancellationRequested)
            return;
        int hit = LiteralSearch.First(frame.Text, frame.Search);
        int target = hit >= 0 ? hit : frame.Caret;
        _displayedPage = frame.Page is { } chosen ? Math.Clamp(chosen, 0, content.Pages.Length - 1)
            : Math.Max(0, Array.FindLastIndex(content.Pages, page => page.Start <= target));
        var (document, firstHit) = DrawPage(_displayedPage, hit);
        if (firstHit is null && hit >= 0 && frame.Page is null && content.Pages.Length > 1)
        {
            for (int next = _displayedPage + 1; next < content.Pages.Length; next++)
            {
                int start = content.Pages[next].Start;
                int match = frame.Text.IndexOf(frame.Search, start, StringComparison.Ordinal);
                if (match < 0)
                    break;
                int index = Array.FindLastIndex(content.Pages, page => page.Start <= match);
                var candidate = DrawPage(index, match);
                if (candidate.FirstHit is not null)
                {
                    (document, firstHit) = candidate;
                    _displayedPage = index;
                    break;
                }
                next = index;
            }
        }
        DocumentBox.Document = document;
        SetDocumentWidth();
        DocumentBox.ScrollToHome();
        Pagination.Visibility = content.Pages.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        PageNumber.Text = $"{_displayedPage + 1} / {content.Pages.Length}";
        PreviousPage.IsEnabled = _displayedPage > 0;
        NextPage.IsEnabled = _displayedPage + 1 < content.Pages.Length;
        if (firstHit is not null)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (DocumentBox.Document != document || _requested != frame)
                    return;
                var rect = firstHit.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                if (!rect.IsEmpty)
                    DocumentBox.ScrollToVerticalOffset(Math.Max(0, DocumentBox.VerticalOffset + rect.Top - DocumentBox.ActualHeight / 4));
            }, DispatcherPriority.Loaded);
        }
        else if (frame.Search.Length > 0 && frame.Page is null)
        {
            int titleMatch = LiteralSearch.First(_title.Text, frame.Search);
            if (titleMatch >= 0)
            {
                _title.Focus();
                _title.Select(titleMatch, frame.Search.Length);
            }
            else if (LiteralSearch.First(frame.Text, frame.Search) >= 0)
            {
                SetMode(Mode.SearchSource);
                var expected = _requested;
                Dispatcher.InvokeAsync(() =>
                {
                    if (_mode == Mode.SearchSource && _requested == expected && _search == frame.Search)
                        WorkHighlights.Locate(_title, SourceBox, frame.Search);
                }, DispatcherPriority.Loaded);
            }
        }

        (FlowDocument Document, Run? FirstHit) DrawPage(int index, int rawMatch)
        {
            TextMatch page = content.Pages[index];
            if (rawMatch >= page.Start && rawMatch < page.End && rawMatch + frame.Search.Length > page.End)
                page = page with { Length = rawMatch + frame.Search.Length - page.Start };
            return new MarkdownRenderer(frame.Text, frame.Layout, frame.ReadingLayout, frame.Genre, frame.Scale)
                .Draw(content, page, frame.Search);
        }
    }

    private void ReaderViewportChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ViewportWidthChange != 0)
            SetDocumentWidth();
    }

    private void SetDocumentWidth()
    {
        // The reader's scroll viewport already excludes the border and scrollbar.
        // FlowDocument handles its own page padding inside this width.
        double width = DocumentBox.ViewportWidth;
        if (double.IsFinite(width) && width > 0 && DocumentBox.Document.PageWidth != width)
            DocumentBox.Document.PageWidth = width;
    }

    private void PageClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { IsEnabled: true })
            return;
        _page = _displayedPage + (sender == PreviousPage ? -1 : 1);
        UpdatePreview(immediate: true);
    }

    private void CancelRender()
    {
        _requested = null;
        var previous = _render;
        _render = null;
        previous?.Cancel();
    }

    private void SetMode(Mode mode)
    {
        _mode = mode;
        bool showSource = mode != Mode.Read;
        bool conversion = mode == Mode.Conversion;
        var captions = showSource ? Visibility.Visible : Visibility.Collapsed;
        bool split = conversion || mode == Mode.Edit && _markdownEnabled;
        SourceBox.Visibility = SourceCaption.Visibility = captions;
        SourceCaption.Text = split || mode == Mode.SearchSource || Format == WorkBodyFormat.Markdown ? "Markdown 源码" : "正文";
        AutomationProperties.SetName(SourceBox, SourceCaption.Text);
        SourceBox.FontFamily = split || mode == Mode.SearchSource
            ? new System.Windows.Media.FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI")
            : DocumentBox.FontFamily;
        PreviewCaption.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
        DocumentBox.Visibility = mode == Mode.Read || split ? Visibility.Visible : Visibility.Collapsed;
        PreviewColumn.Width = ShowsPreview ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        SourceColumn.Width = showSource ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Gap.Width = new GridLength(split ? 9 : 0);
        if (!ShowsPreview)
        {
            CancelRender();
            Pagination.Visibility = Visibility.Collapsed;
        }
        AcceptButton.Visibility = CancelButton.Visibility = conversion ? Visibility.Visible : Visibility.Collapsed;
        EditButton.IsEnabled = mode is Mode.Read or Mode.SearchSource;
        ReadButton.IsEnabled = mode != Mode.Read;
        ModeHint.Text = mode switch
        {
            Mode.Conversion => "当前稿件是纯文本。请先查看右侧效果，再决定是否采用 Markdown。",
            Mode.SearchSource => "命中位于 Markdown 源码中。",
            _ => ""
        };
        ModeHint.Visibility = ModeHint.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _title.IsReadOnly = SourceBox.IsReadOnly = !IsEditing;
        AutomationProperties.SetItemStatus(ReadButton, mode == Mode.Read ? "当前模式" : "");
        AutomationProperties.SetItemStatus(EditButton, IsEditing ? "当前模式" : "");
        _modeChanged?.Invoke();
        UpdatePreview(immediate: !IsEditing || conversion);
    }

    private void ReadClicked(object sender, RoutedEventArgs e)
    {
        if (_mode is Mode.Edit or Mode.Conversion && !_leave())
            return;
        _search = "";
        WorkHighlights.Clear(_title);
        WorkHighlights.Clear(SourceBox);
        SetMode(Mode.Read);
    }

    private void EditClicked(object sender, RoutedEventArgs e) => BeginEdit();

    private void AcceptClicked(object sender, RoutedEventArgs e)
    {
        if (_mode != Mode.Conversion)
            return;
        Format = WorkBodyFormat.Markdown;
        SetMode(Mode.Edit);
        _flush();
        SourceBox.Focus();
    }

    private void CancelClicked(object sender, RoutedEventArgs e)
    {
        if (_leave())
            SetMode(Mode.Read);
    }
}
