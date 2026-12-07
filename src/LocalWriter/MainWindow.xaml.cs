using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace LocalWriter;

public partial class MainWindow : Window
{
    private readonly WritingDatabase _database;
    private readonly ThemeStore _themes;
    private readonly Func<string, string, bool>? _confirmDeletion;
    private DiaryPage _diary = null!;
    private BlogPage _blog = null!;
    private NovelPage _novel = null!;
    private PoetryPage _poetry = null!;
    private bool _darkTheme;
    internal Func<DraftDecision>? DecideDraft { get; set; }
    internal string ActiveThemeId { get; private set; } = "light";

    internal MainWindow(WritingDatabase database, Func<string, string, bool>? confirmDeletion = null)
    {
        _database = database;
        _themes = new ThemeStore(database);
        _confirmDeletion = confirmDeletion;
        _library = new LibraryStore(database);
        _exporter = new MarkdownExporter(_library);
        _backups = new DatabaseBackups(database);
        InitializeComponent();
        ReloadLibrary();
        if (_database.ReadStartPage() is { } board)
            OpenBoard(board);
    }

    private void ReloadLibrary()
    {
        ClearRoutes();
        ResetSearch();
        foreach (var (kind, _) in EditorSettingsWindow.Boards)
            AttachBoard(kind);
        ApplyTheme(_themes.VisibleCurrent());
        DisplayBoard(null);
    }

    private ContentControl BoardHost(string kind) => kind switch
    {
        "diary" => DiaryHost, "blog" => BlogHost, "chapter" => NovelHost, "poem" => PoetryHost,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private ScrollViewer BoardScroll(string kind) => kind switch
    {
        "diary" => DiaryScroll, "blog" => BlogScroll, "chapter" => NovelScroll, "poem" => PoetryScroll,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private void AttachBoard(string kind, UserControl? existing = null)
    {
        var preference = _database.ReadSavePreference();
        UserControl page;
        switch (kind)
        {
            case "diary":
                _diary = (DiaryPage?)existing ?? new DiaryPage(new DiaryStore(_database), _confirmDeletion);
                _diary.ConfigureSaving(preference);
                page = _diary;
                break;
            case "blog":
                _blog = (BlogPage?)existing ?? new BlogPage(new BlogStore(_database), _confirmDeletion);
                _blog.ConfigureSaving(preference);
                page = _blog;
                break;
            case "chapter":
                _novel = (NovelPage?)existing ?? new NovelPage(new NovelStore(_database), _confirmDeletion);
                _novel.ConfigureSaving(preference);
                page = _novel;
                break;
            case "poem":
                _poetry = (PoetryPage?)existing ?? new PoetryPage(new PoetryStore(_database), _confirmDeletion);
                _poetry.ConfigureSaving(preference);
                page = _poetry;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
        EditorFor(kind).SetMarkdownEnabled(_database.MarkdownEnabled(kind));
        EditorFor(kind).SetTextSize(_database.ReadTextSize());
        BoardHost(kind).Content = page;
    }

    private void OpenSection(object sender, RoutedEventArgs e)
    {
        OpenBoard(sender == DiaryCard ? "diary" : sender == BlogCard ? "blog" : sender == NovelCard ? "chapter" : "poem");
    }

    private void OpenBoard(string kind)
    {
        DisplayBoard(kind);
        switch (kind)
        {
            case "diary": _diary.OpenToday(); BackFromDiary.Focus(); break;
            case "blog": _blog.Open(); BackFromBlog.Focus(); break;
            case "chapter": _novel.Open(); BackFromNovel.Focus(); break;
            case "poem": _poetry.Open(); BackFromPoetry.Focus(); break;
        }
    }

    private void ReturnFromPoetry(object sender, RoutedEventArgs e)
    {
        if (BackToCandidates() || !_poetry.TryLeave())
            return;
        DisplayBoard(null);
        PoemCard.Focus();
    }

    private void ReturnFromNovel(object sender, RoutedEventArgs e)
    {
        if (BackToCandidates() || !_novel.TryLeave())
            return;
        DisplayBoard(null);
        NovelCard.Focus();
    }

    private void ReturnFromBlog(object sender, RoutedEventArgs e)
    {
        if (BackToCandidates() || !_blog.TryLeave())
            return;
        DisplayBoard(null);
        BlogCard.Focus();
    }

    private void ReturnFromDiary(object sender, RoutedEventArgs e)
    {
        if (BackToCandidates() || !_diary.TryLeave())
            return;
        DisplayBoard(null);
        DiaryCard.Focus();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel && !_libraryUnavailable && (_exportRunning || _dataBusy || !LeaveCurrent()))
            e.Cancel = true;
        if (!e.Cancel)
            _search?.StopAndDrain();
    }

    private void ShowThemeLibrary(object sender, RoutedEventArgs e)
    {
        if (ActivePage is not null || _dataBusy || !PrepareCurrent())
            return;
        try
        {
            PushPage("主题库", new ThemeLibraryWindow(_themes, ApplyTheme));
        }
        catch (Exception ex) when (DatabaseBackups.IsDataError(ex))
        {
            MessageBox.Show(this, ex.Message, "主题库", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    internal DraftDecision ChooseDraft() => DecideDraft?.Invoke() ??
        (MessageBox.Show(this, "这篇稿件有未保存的修改。\n\n是：保存\n否：放弃修改\n取消：留在编辑区",
            "未保存的稿件", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) switch
        {
            MessageBoxResult.Yes => DraftDecision.Save,
            MessageBoxResult.No => DraftDecision.Discard,
            _ => DraftDecision.Cancel
        });

    private void ApplyTheme(WritingTheme theme)
    {
        Application.Current.Resources.MergedDictionaries[0] = ThemePalette.Create(theme);
        _darkTheme = ThemePalette.IsDark(theme.Configuration);
        ActiveThemeId = theme.SelectionId;
        ThemeButton.ToolTip = theme.Warning ?? $"当前主题 · {theme.Name}";
        SetTitleBarTheme();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        SetTitleBarTheme();
    }

    private void SetTitleBarTheme()
    {
        const int UseImmersiveDarkMode = 20;
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            int enabled = _darkTheme ? 1 : 0;
            DwmSetWindowAttribute(handle, UseImmersiveDarkMode, ref enabled, sizeof(int));
        }
    }

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
