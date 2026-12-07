using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Data.Sqlite;

namespace LocalWriter;

public partial class BlogPage : UserControl
{
    private static readonly BlogCategory All = new(null, "全部");
    private static readonly BlogCategory Uncategorized = new(null, "未归类");
    private readonly BlogStore _store;
    private readonly Autosave<BlogArticle> _autosave;
    private readonly EditorComposition _composition;
    private readonly Func<string, string, bool> _confirm;
    private IReadOnlyList<BlogCategory> _categories = [];
    private BlogCategory _filter = All;
    private BlogArticle? _active;
    private int _priority;
    private string[]? _tagDraft;
    private string? _tag;
    private bool _updating;

    private TextBox ArticleBody => WorkEditor.Source;

    internal BlogPage(BlogStore store, Func<string, string, bool>? confirm = null)
    {
        _store = store;
        _confirm = confirm ?? Confirm;
        _autosave = new Autosave<BlogArticle>(store.Save);
        _autosave.Saved += OnSaved;
        _autosave.Failed += ex => ShowStatus($"保存失败，文字仍在编辑区。{ex.Message}", true);

        InitializeComponent();
        PriorityError.Text = BlogStore.InvalidPriorityMessage;
        PriorityInput.TextChanged += (_, _) => PriorityError.Visibility = Visibility.Collapsed;
        _composition = new EditorComposition(() => _active?.Id, CaptureEdits, ArticleTitle, ArticleBody);
        ArticleBody.TextChanged += TextEdited;
        RegisterName(nameof(ArticleBody), ArticleBody);
        WorkEditor.Wire(ArticleTitle, TryKeep, TryLeave);
    }

    internal void Open() => Run("无法读取博客", () => LoadCategories(null));

    internal Guid? CurrentWork => _active?.Id;
    internal void RefreshAfterSearch() => Run("无法刷新博客", () =>
    {
        var active = _active;
        var categories = _store.ReadCategories();
        if (!categories.SequenceEqual(_categories))
            LoadCategories(_filter.Id);
        else
            RefreshRows();
        if (active is null)
            return;
        var current = _store.FindArticle(active.Id);
        if (current != _active)
            SetArticle(current);
    });
    internal void Highlight(string term) => WorkEditor.Highlight(term);
    internal string[]? DraftTags => _tagDraft;
    internal void EditDraftTags(string[]? tags)
    {
        _tagDraft = tags;
        if (_active is { } article)
            WorkEditor.ShowTags(tags ?? (article.Revision >= 0 ? _store.ReadTags(article.Id) : []));
        CaptureEdits();
        _autosave.FlushWhenAutomatic();
    }
    internal bool OpenFound(WorkAddress work) => Run("无法打开文章", () =>
    {
        var article = _store.ReadArticle(work.Id);
        LoadCategories(article.CategoryId);
        SetArticle(article);
    });

    internal bool TryPrepare()
    {
        if (!FinishInput())
            return false;
        ReadPriorityInput();
        CaptureEdits();
        return true;
    }

    internal bool TryFlush() => TryPrepare() && _autosave.Flush();
    private bool TryKeep() => TryPrepare() && _autosave.FlushWhenAutomatic();
    internal bool HasUnsaved => _autosave.HasPending;

    internal void ConfigureSaving(SavePreference preference)
    {
        _autosave.Configure(preference);
        ShowStatus(_autosave.HasPending ? "未保存" : SaveStatus.Text);
    }

    internal bool TryLeave()
    {
        if (!TryPrepare())
            return false;
        bool temporary = _active is not null && (_active?.Revision < 0);
        bool discardEmpty = temporary && !_autosave.HasPending;
        if (!_autosave.Leave(Window.GetWindow(this), () => SetArticle(temporary ? null : _active)))
            return false;
        if (discardEmpty)
            SetArticle(null);
        return true;
    }

    private bool FinishInput()
    {
        if (!_composition.IsComposing)
            return true;
        ShowStatus(EditorComposition.FinishInputMessage, _autosave.HasPending);
        return false;
    }

    private void TextEdited(object sender, TextChangedEventArgs e)
    {
        if (!_updating && _active is not null && !_composition.IsComposing)
            CaptureEdits();
    }

    private void CategoryAssignmentChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating && _active is not null)
            TryKeep();
    }

    private void PriorityKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        CommitPriority();
    }

    private void PriorityLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => CommitPriority();

    private void CommitPriority()
    {
        if (_updating || _active is null || !FinishInput() || !ReadPriorityInput())
            return;
        CaptureEdits();
        _autosave.FlushWhenAutomatic();
    }

    // The value in the field becomes part of the draft only on commit.
    private bool ReadPriorityInput()
    {
        string current = _priority.ToString(CultureInfo.InvariantCulture);
        if (_active is null || PriorityInput.Text == current)
            return false;
        if (!int.TryParse(PriorityInput.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int entered)
            || !BlogStore.IsValidPriority(entered))
        {
            PriorityInput.Text = current;
            PriorityError.Visibility = Visibility.Visible;
            return false;
        }

        bool changed = entered != _priority;
        _priority = entered;
        PriorityInput.Text = entered.ToString(CultureInfo.InvariantCulture);
        return changed;
    }

    private void CaptureEdits()
    {
        WorkEditor.UpdatePreview();
        if (_active is not { } article)
            return;
        var draft = article with
        {
            Title = ArticleTitle.Text,
            Body = ArticleBody.Text,
            Format = WorkEditor.Format,
            Priority = _priority,
            CategoryId = (CategoryChoice.SelectedItem as BlogCategory)?.Id,
            PendingTags = _tagDraft
        };
        if (draft == article)
        {
            if (_autosave.HasPending)
            {
                _autosave.Discard(article.Id);
                ShowStatus("已保存");
            }
            return;
        }

        _autosave.Queue(article.Id, draft);
        if (!_autosave.Automatic || RetryArticleButton.Visibility != Visibility.Visible)
            ShowStatus(_autosave.Automatic ? "待保存…" : "未保存");
    }

    private void OnSaved(Guid id, BlogArticle saved)
    {
        if (_active is not { } previous || previous.Id != id)
            return;
        bool tagsChanged = _tagDraft is not null;
        _active = saved;
        _tagDraft = null;
        ShowStatus("已保存");
        if (previous.Revision < 0 || saved.Title != previous.Title || saved.Priority != previous.Priority ||
            saved.CategoryId != previous.CategoryId || tagsChanged)
            Run("文章已保存，无法刷新列表", RefreshRows);
    }

    private void ShowStatus(string message, bool retry = false)
    {
        SaveStatus.Text = message;
        bool manual = !_autosave.Automatic && _active is not null;
        RetryArticleButton.Content = retry ? "重试保存" : "保存";
        RetryArticleButton.Visibility = retry || manual ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool Run(string action, Action operation)
    {
        try
        {
            operation();
            return true;
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException)
        {
            ShowStatus($"{action}。{ex.Message}", _autosave.HasPending);
            return false;
        }
    }

    private void LoadCategories(Guid? selected)
    {
        _categories = _store.ReadCategories();
        var category = _categories.FirstOrDefault(item => item.Id == selected) ?? All;
        ShowCategory(category);
    }

    private void ShowCategory(BlogCategory category)
    {
        _filter = category;
        SetArticle(null);
        UpdateControls(() =>
        {
            CategoryList.ItemsSource = _categories.Prepend(All).ToArray();
            CategoryList.SelectedItem = _filter;
            CategoryChoice.ItemsSource = _categories.Prepend(Uncategorized).ToArray();
        });
        CategoryHeading.Text = category.Name;
        RenameCategoryButton.IsEnabled = category.Id is not null;
        RemoveCategoryButton.IsEnabled = category.Id is not null;
        RefreshRows();
    }

    private void RefreshRows()
    {
        UpdateControls(() => _tag = TagChoices.Bind(TagFilter, _store.ReadTags(), _tag));
        BindRows(_store.ReadRows(_filter.Id, _tag));
    }

    private void TagFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating && TagFilter.SelectedItem is TagChoices choice)
        {
            _tag = choice.Name;
            Run("无法筛选文章", RefreshRows);
        }
    }

    private void BindRows(IReadOnlyList<BlogRow> rows)
    {
        var selected = rows.FirstOrDefault(row => row.Id == _active?.Id);
        UpdateControls(() =>
        {
            ArticleList.ItemsSource = rows;
            ArticleList.SelectedItem = selected;
        });
        EmptyRows.Text = _filter.Id is null ? "还没有文章" : "这个类别还没有文章";
        EmptyRows.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (selected is not null)
            ArticleList.ScrollIntoView(selected);
    }

    private void RestoreRowSelection()
    {
        UpdateControls(() =>
            ArticleList.SelectedItem = ArticleList.Items.OfType<BlogRow>().FirstOrDefault(row => row.Id == _active?.Id));
    }

    private void CategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || CategoryList.SelectedItem is not BlogCategory wanted || wanted.Id == _filter.Id)
            return;
        if (!TryLeave() || !Run("无法打开类别", () => ShowCategory(wanted)))
            UpdateControls(() => CategoryList.SelectedItem = _filter);
    }

    private void ArticleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || ArticleList.SelectedItem is not BlogRow wanted || wanted.Id == _active?.Id)
            return;
        if (!TryLeave() || !Run("无法打开文章", () => SetArticle(_store.ReadArticle(wanted.Id))))
            RestoreRowSelection();
    }

    private void SetArticle(BlogArticle? article)
    {
        _active = article;
        _tagDraft = null;
        _priority = article?.Priority ?? BlogStore.DefaultPriority;
        UpdateControls(() =>
        {
            EditorComposition.LoadText(ArticleTitle, article?.Title ?? "");
            WorkEditor.Open(article?.Body, article?.Format ?? WorkBodyFormat.Markdown);
            WorkEditor.ShowTags(article is { Revision: >= 0 } ? _store.ReadTags(article.Id) : []);
            PriorityInput.Text = article?.Priority.ToString(CultureInfo.InvariantCulture) ?? "";
            PriorityError.Visibility = Visibility.Collapsed;
            CategoryChoice.SelectedItem = CategoryChoice.Items.OfType<BlogCategory>()
                .FirstOrDefault(choice => choice.Id == article?.CategoryId);
        });
        ArticleEditor.Visibility = article is null ? Visibility.Collapsed : Visibility.Visible;
        EditorRow.Height = article is null ? new GridLength(0) : new GridLength(1.4, GridUnitType.Star);
        ShowStatus(article is null ? "" : article.Revision < 0 ? "新稿尚未保存" : "已保存");
        RestoreRowSelection();
    }

    private void UpdateControls(Action update)
    {
        _updating = true;
        try
        {
            update();
        }
        finally
        {
            _updating = false;
        }
    }

    private void NewArticle(object sender, RoutedEventArgs e)
    {
        if (TryLeave() && Run("无法新建文章", () =>
        {
            SetArticle(_autosave.Automatic ? _store.Create(_filter.Id) : _store.CreateDraft(_filter.Id));
            RefreshRows();
        }))
        {
            WorkEditor.BeginEdit();
            ArticleTitle.Focus();
        }
    }

    private void CloseArticle(object sender, RoutedEventArgs e)
    {
        if (TryLeave())
            SetArticle(null);
    }

    private void RetrySave(object sender, RoutedEventArgs e) => TryFlush();

    private void DeleteArticle(object sender, RoutedEventArgs e)
    {
        if (!FinishInput() || !_autosave.Automatic && !TryLeave() || _active is not { } article)
            return;
        CaptureEdits();
        string title = string.IsNullOrWhiteSpace(ArticleTitle.Text) ? article.DisplayTitle : ArticleTitle.Text;
        _autosave.SetPaused(true);
        try
        {
            if (_confirm($"删除文章《{title}》？", "删除文章"))
            {
                Run("无法删除文章", () =>
                {
                    if (article.Revision >= 0)
                        _store.Delete(article);
                    _autosave.Discard(article.Id);
                    SetArticle(null);
                    RefreshRows();
                });
            }
        }
        finally
        {
            _autosave.SetPaused(false);
        }
    }

    private void AddCategory(object sender, RoutedEventArgs e) => ModifyCategory(null);

    private void RenameCategory(object sender, RoutedEventArgs e)
    {
        if (_filter.Id is not null)
            ModifyCategory(_filter);
    }

    private async void ModifyCategory(BlogCategory? category)
    {
        if (!TryPrepare())
            return;
        string? name = await EditorDialog.ReadName(Window.GetWindow(this),
            category is null ? "添加类别" : "修改类别", "类别名称", category?.Name);
        if (name is not null && name != category?.Name)
            SaveCategory(category?.Id, name);
    }

    internal void SaveCategory(Guid? id, string name)
    {
        if (TryLeave())
            Run("无法保存类别", () => LoadCategories(_store.SaveCategory(id, name).Id));
    }

    private void RemoveCategory(object sender, RoutedEventArgs e)
    {
        if (_filter.Id is not Guid id || !TryLeave() ||
            !_confirm($"删除“{_filter.Name}”类别？该类别的文章将保留并转为未归类。", "删除类别"))
            return;
        Run("无法删除类别", () =>
        {
            _store.DeleteCategory(id);
            LoadCategories(null);
        });
    }

    private bool Confirm(string question, string caption) =>
        MessageBox.Show(Window.GetWindow(this), question, caption, MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
}
