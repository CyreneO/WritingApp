using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.Sqlite;

namespace LocalWriter;

public partial class NovelPage : UserControl
{
    private readonly NovelStore _store;
    private readonly Autosave<NovelChapter> _autosave;
    private readonly EditorComposition _composition;
    private readonly Func<string, string, bool> _confirm;
    private NovelColumn _column = NovelColumn.Ai;
    private NovelBook? _book;
    private NovelChapter? _active;
    private IReadOnlyList<NovelChapterRow> _rows = [];
    private bool _updating;

    private TextBox ChapterBody => WorkEditor.Source;

    internal NovelPage(NovelStore store, Func<string, string, bool>? confirm = null)
    {
        _store = store;
        _confirm = confirm ?? Confirm;
        _autosave = new Autosave<NovelChapter>(store.Save);
        _autosave.Saved += OnSaved;
        _autosave.Failed += ex => ShowStatus($"保存失败，文字仍在编辑区。{ex.Message}", true);
        InitializeComponent();
        _composition = new EditorComposition(() => _active?.Id, CaptureEdits, ChapterTitle, ChapterBody);
        ChapterBody.TextChanged += ChapterEdited;
        RegisterName(nameof(ChapterBody), ChapterBody);
        WorkEditor.ReadingLayout = ReadingLayout.IndentedParagraphs;
        WorkEditor.Wire(ChapterTitle, TryKeep, TryLeave);
    }

    internal void Open() => Run("无法打开书架", () => ShowShelf(_column));

    internal Guid? CurrentWork => _active?.Id;
    internal void RefreshAfterSearch() => Run("无法刷新小说", () =>
    {
        var books = _store.ReadBooks(_column);
        if (_book is not { } book)
        {
            BookCards.ItemsSource = books;
            return;
        }
        if (books.FirstOrDefault(item => item.Id == book.Id) is not { } present)
        {
            ShowShelf(_column);
            return;
        }
        _book = present;
        BookTitle.Text = present.Title;
        BookTitle.ToolTip = present.Title;
        _rows = _store.ReadChapters(present.Id);
        var current = _rows.Any(row => row.Id == _active?.Id)
            ? _store.ReadChapter(present.Id, _active!.Id) : null;
        if (current != _active)
            SetChapter(current);
        else
            BindChapters();
    });
    internal void Highlight(string term) => WorkEditor.Highlight(term);
    internal bool OpenFound(WorkAddress work) => Run("无法打开章节", () =>
    {
        var chapter = _store.ReadChapter(work.BookId!.Value, work.Id);
        var column = work.Column!.Value;
        var book = _store.ReadBooks(column).FirstOrDefault(item => item.Id == chapter.BookId)
            ?? throw new InvalidOperationException("这本书已经删除。");
        _column = column;
        SetColumnButtons();
        ShowBook(book, chapter);
    });

    internal bool TryPrepare()
    {
        if (!FinishInput())
            return false;
        CaptureEdits();
        return true;
    }

    internal bool TryFlush() => TryPrepare() && _autosave.Flush();
    private bool TryKeep() => TryPrepare() && _autosave.FlushWhenAutomatic();
    internal bool HasUnsaved => _autosave.HasPending;

    internal void ConfigureSaving(SavePreference preference)
    {
        _autosave.Configure(preference);
        ShowStatus(_autosave.HasPending ? "未保存" : NovelStatus.Text);
    }

    internal bool TryLeave()
    {
        if (!TryPrepare())
            return false;
        bool temporary = _active is not null && (_active?.Revision < 0);
        bool discardEmpty = temporary && !_autosave.HasPending;
        if (!_autosave.Leave(Window.GetWindow(this), () => SetChapter(temporary ? null : _active)))
            return false;
        if (discardEmpty)
            SetChapter(null);
        return true;
    }

    private bool FinishInput()
    {
        if (!_composition.IsComposing)
            return true;
        ShowStatus(EditorComposition.FinishInputMessage, _autosave.HasPending);
        return false;
    }

    private void ChapterEdited(object sender, TextChangedEventArgs e)
    {
        if (!_updating && _active is not null && !_composition.IsComposing)
            CaptureEdits();
    }

    private void CaptureEdits()
    {
        WorkEditor.UpdatePreview();
        if (_active is not { } chapter)
            return;
        var draft = chapter with { Title = ChapterTitle.Text, Body = ChapterBody.Text, Format = WorkEditor.Format };
        if (draft == chapter)
        {
            if (_autosave.HasPending)
            {
                _autosave.Discard(chapter.Id);
                ShowStatus("已保存");
            }
            return;
        }

        _autosave.Queue(chapter.Id, draft);
        if (!_autosave.Automatic || RetryChapterButton.Visibility != Visibility.Visible)
            ShowStatus(_autosave.Automatic ? "待保存…" : "未保存");
    }

    private void OnSaved(Guid id, NovelChapter saved)
    {
        if (_active is not { } previous || previous.Id != id)
            return;

        _active = saved;
        if (previous.Revision < 0)
        {
            _rows = _store.ReadChapters(saved.BookId);
            BindChapters();
        }
        else if (saved.Title != previous.Title)
        {
            _rows = _rows.Select(row => row.Id == id ? row with { Title = saved.Title } : row).ToArray();
            BindChapters();
        }
        ShowStatus("已保存");
    }

    private void RetrySave(object sender, RoutedEventArgs e) => TryFlush();

    private void ShowStatus(string message, bool retry = false)
    {
        NovelStatus.Text = message;
        bool manual = !_autosave.Automatic && _active is not null;
        RetryChapterButton.Content = retry ? "重试保存" : "保存";
        RetryChapterButton.Visibility = retry || manual ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool Run(string message, Action operation)
    {
        try
        {
            operation();
            return true;
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException)
        {
            ShowStatus($"{message}。{ex.Message}", _autosave.HasPending);
            return false;
        }
    }

    private void ChooseColumn(object sender, RoutedEventArgs e)
    {
        var wanted = sender == AiColumn ? NovelColumn.Ai : NovelColumn.Personal;
        if (wanted == _column)
            return;
        if (!TryLeave() || !Run("无法切换栏目", () => ShowShelf(wanted)))
            SetColumnButtons();
    }

    private void SetColumnButtons()
    {
        AiColumn.IsChecked = _column == NovelColumn.Ai;
        PersonalColumn.IsChecked = _column == NovelColumn.Personal;
    }

    private void ShowShelf(NovelColumn column)
    {
        var books = _store.ReadBooks(column);
        _column = column;
        SetColumnButtons();
        _book = null;
        _rows = [];
        SetChapter(null);
        BookCards.ItemsSource = books;
        EmptyBooks.Visibility = books.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Bookshelf.Visibility = Visibility.Visible;
        BookView.Visibility = Visibility.Collapsed;
    }

    private void BackToShelf(object sender, RoutedEventArgs e)
    {
        if (TryLeave() && Run("无法返回书架", () => ShowShelf(_column)))
            NewBookButton.Focus();
    }

    private void OpenBook(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is NovelBook book && TryLeave())
            Run("无法打开书", () => ShowBook(book));
    }

    private void ShowBook(NovelBook book, NovelChapter? target = null)
    {
        var rows = _store.ReadChapters(book.Id);
        var first = target ?? (rows.Count > 0 ? _store.ReadChapter(book.Id, rows[0].Id) : null);
        _book = book;
        _rows = rows;
        BookTitle.Text = book.Title;
        BookTitle.ToolTip = book.Title;
        SetChapter(first);
        Bookshelf.Visibility = Visibility.Collapsed;
        BookView.Visibility = Visibility.Visible;
        NewChapterButton.Focus();
    }

    private void NewBook(object sender, RoutedEventArgs e) => EditBookName(null);

    private void RenameBook(object sender, RoutedEventArgs e)
    {
        if (_book is { } book)
            EditBookName(book);
    }

    private async void EditBookName(NovelBook? book)
    {
        if (!TryPrepare())
            return;
        string? name = await EditorDialog.ReadName(Window.GetWindow(this), book is null ? "新建书" : "修改书名", "书名", book?.Title);
        if (name is not null && name != book?.Title)
            SaveBookName(name);
    }

    internal void SaveBookName(string name)
    {
        if (!TryPrepare())
            return;
        if (_book is not { } book)
        {
            Run("无法新建书", () =>
            {
                _store.CreateBook(_column, name);
                ShowShelf(_column);
            });
            return;
        }

        Run("无法修改书名", () =>
        {
            _book = _store.RenameBook(book, name);
            BookTitle.Text = _book.Title;
            BookTitle.ToolTip = _book.Title;
        });
    }

    private void ChapterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || _book is not { } book || ChapterList.SelectedItem is not NovelChapterRow wanted || wanted.Id == _active?.Id)
            return;
        if (!TryLeave() || !Run("无法打开章节", () => SetChapter(_store.ReadChapter(book.Id, wanted.Id))))
            BindChapters();
    }

    private void BindChapters()
    {
        var selected = _rows.FirstOrDefault(row => row.Id == _active?.Id);
        _updating = true;
        try
        {
            ChapterList.ItemsSource = _rows;
            ChapterList.SelectedItem = selected;
        }
        finally
        {
            _updating = false;
        }
        EmptyChapters.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        MoveUpButton.IsEnabled = selected?.Number > 1;
        MoveDownButton.IsEnabled = selected?.Number < _rows.Count;
        if (selected is not null)
            ChapterList.ScrollIntoView(selected);
    }

    private void SetChapter(NovelChapter? chapter)
    {
        _active = chapter;
        _updating = true;
        try
        {
            EditorComposition.LoadText(ChapterTitle, chapter?.Title ?? "");
            WorkEditor.Open(chapter?.Body, chapter?.Format ?? WorkBodyFormat.Markdown);
        }
        finally
        {
            _updating = false;
        }
        ChapterEditor.Visibility = chapter is null ? Visibility.Collapsed : Visibility.Visible;
        EmptyEditor.Visibility = chapter is null ? Visibility.Visible : Visibility.Collapsed;
        ShowStatus(chapter is null ? "" : chapter.Revision < 0 ? "新稿尚未保存" : "已保存");
        BindChapters();
    }

    private void NewChapter(object sender, RoutedEventArgs e)
    {
        if (_book is not { } book || !TryLeave())
            return;
        if (Run("无法新建章节", () =>
        {
            var chapter = _autosave.Automatic ? _store.CreateChapter(book.Id) : _store.CreateDraft(book.Id);
            _rows = _store.ReadChapters(book.Id);
            SetChapter(chapter);
        }))
        {
            WorkEditor.BeginEdit();
            ChapterTitle.Focus();
        }
    }

    private void MoveUp(object sender, RoutedEventArgs e) => MoveChapter(-1);
    private void MoveDown(object sender, RoutedEventArgs e) => MoveChapter(1);

    private void MoveChapter(int step)
    {
        if (_book is not { } book || _active is not { } chapter)
            return;
        int index = ChapterList.SelectedIndex;
        int target = index + step;
        if (index < 0 || target < 0 || target >= _rows.Count || !TryPrepare())
            return;

        Guid neighbor = _rows[target].Id;
        Run("无法调整章节顺序", () =>
        {
            _store.MoveChapter(book.Id, chapter.Id, neighbor, step);
            _rows = _store.ReadChapters(book.Id);
            BindChapters();
        });
    }

    private void DeleteChapter(object sender, RoutedEventArgs e)
    {
        if (_book is not { } book || !FinishInput() || !_autosave.Automatic && !TryLeave() || _active is not { } chapter)
            return;
        CaptureEdits();
        string title = string.IsNullOrWhiteSpace(ChapterTitle.Text) ? chapter.DisplayTitle : ChapterTitle.Text;
        int index = ChapterList.SelectedIndex;
        _autosave.SetPaused(true);
        try
        {
            if (!_confirm($"删除章节《{title}》？", "删除章节"))
                return;
            Run("无法删除章节", () =>
            {
                if (chapter.Revision >= 0)
                    _store.DeleteChapter(chapter);
                _autosave.Discard(chapter.Id);
                _rows = [];
                SetChapter(null);
                _rows = _store.ReadChapters(book.Id);
                if (_rows.Count > 0)
                    SetChapter(_store.ReadChapter(book.Id, _rows[Math.Clamp(index, 0, _rows.Count - 1)].Id));
            });
        }
        finally
        {
            _autosave.SetPaused(false);
        }
    }

    private void DeleteBook(object sender, RoutedEventArgs e)
    {
        if (_book is not { } book || !TryLeave())
            return;
        Run("无法删除整书", () =>
        {
            int count = _store.ReadChapters(book.Id).Count;
            if (_confirm($"删除《{book.Title}》及其 {count} 个章节？", "删除整书"))
            {
                _store.DeleteBook(book, count);
                ShowShelf(_column);
            }
        });
    }

    private void BackToChapters(object sender, RoutedEventArgs e)
    {
        if (TryLeave())
            SetChapter(null);
    }

    private bool Confirm(string question, string caption) =>
        MessageBox.Show(Window.GetWindow(this), question, caption, MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
}
