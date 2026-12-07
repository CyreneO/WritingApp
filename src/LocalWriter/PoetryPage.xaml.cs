using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.Sqlite;

namespace LocalWriter;

public partial class PoetryPage : UserControl
{
    private sealed record GenreOption(PoemGenre? Genre, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record LayoutOption(PoemLayout Layout, string Label)
    {
        public override string ToString() => Label;
    }

    private static readonly GenreOption AllGenres = new(null, "全部体裁");
    private static readonly PoemCollection Favorites = new(Guid.Empty, "收藏");
    private readonly PoetryStore _store;
    private readonly Autosave<Poem> _autosave;
    private readonly EditorComposition _composition;
    private readonly Func<string, string, bool> _confirm;
    private IReadOnlyList<PoemCollection> _collections = [];
    private PoemCollection _scope = new(PoetryStore.DefaultCollectionId, "未归类");
    private GenreOption _filter = AllGenres;
    private Poem? _active;
    private string[]? _tagDraft;
    private string? _tag;
    private bool _wantsFavorite;
    private bool _updating;

    private TextBox PoemBody => WorkEditor.Source;

    internal PoetryPage(PoetryStore store, Func<string, string, bool>? confirm = null)
    {
        _store = store;
        _confirm = confirm ?? Confirm;
        _autosave = new Autosave<Poem>(store.Save);
        _autosave.Saved += OnSaved;
        _autosave.Failed += ex => ShowStatus($"保存失败，文字仍在编辑区。{ex.Message}", true);
        InitializeComponent();

        var genres = Enum.GetValues<PoemGenre>().Select(genre => new GenreOption(genre, PoetryStore.GenreName(genre)))
            .Prepend(new GenreOption(null, PoetryStore.GenreName(null))).ToArray();
        GenreChoice.ItemsSource = genres;
        GenreFilter.ItemsSource = genres.Prepend(AllGenres).ToArray();
        LayoutChoice.ItemsSource = new LayoutOption[]
        {
            new(PoemLayout.Center, "居中"),
            new(PoemLayout.Indented, "左侧缩进")
        };
        _composition = new EditorComposition(() => _active?.Id, CaptureEdits, PoemTitle, PoemBody);
        PoemBody.TextChanged += TextEdited;
        RegisterName(nameof(PoemBody), PoemBody);
        WorkEditor.Wire(PoemTitle, TryKeep, TryLeave, UpdateMetadataAvailability);
    }

    internal void Open() => Run("无法打开诗歌", () => LoadCollections(PoetryStore.DefaultCollectionId));

    internal Guid? CurrentWork => _active?.Id;
    internal void RefreshAfterSearch() => Run("无法刷新诗歌", () =>
    {
        var active = _active;
        var collections = _store.ReadCollections();
        if (!collections.SequenceEqual(_collections))
        {
            var filter = _filter;
            LoadCollections(_scope.Id);
            SetFilter(filter);
        }
        else
            RefreshRows();
        if (active is null)
            return;
        var current = _store.FindPoem(active.Id);
        if (current != _active)
            ShowPoem(current, true);
    });
    internal void Highlight(string term) => WorkEditor.Highlight(term);
    internal string[]? DraftTags => _tagDraft;
    internal void EditDraftTags(string[]? tags)
    {
        _tagDraft = tags;
        if (_active is { } poem)
            WorkEditor.ShowTags(tags ?? (poem.Revision is not null ? _store.ReadTags(poem.Id) : []));
        CaptureEdits();
        _autosave.FlushWhenAutomatic();
    }
    internal bool OpenFound(WorkAddress work) => Run("无法打开诗作", () =>
    {
        var poem = _store.ReadPoem(work.Id);
        LoadCollections(poem.CollectionId);
        ShowPoem(poem, true);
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
        ShowStatus(_autosave.HasPending ? "未保存" : PoetryStatus.Text);
    }

    internal bool TryLeave()
    {
        if (!TryPrepare())
            return false;
        bool temporary = _active is not null && (_active?.Revision is null);
        bool discardEmpty = temporary && !_autosave.HasPending;
        if (!_autosave.Leave(Window.GetWindow(this), () => ShowPoem(temporary ? null : _active, true)))
            return false;
        if (discardEmpty)
            ShowPoem(null, true);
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

    private void MetadataChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || _active is null)
            return;
        WorkEditor.SetLayout(SelectedLayout, (GenreChoice.SelectedItem as GenreOption)?.Genre);
        TryKeep();
    }

    private PoemLayout SelectedLayout => (LayoutChoice.SelectedItem as LayoutOption)?.Layout ?? PoemLayout.Center;

    private void CaptureEdits()
    {
        WorkEditor.UpdatePreview();
        if (_active is not { } saved)
            return;
        var draft = saved with
        {
            Title = PoemTitle.Text,
            Body = PoemBody.Text,
            Format = WorkEditor.Format,
            CollectionId = (CollectionChoice.SelectedItem as PoemCollection)?.Id ?? saved.CollectionId,
            Genre = (GenreChoice.SelectedItem as GenreOption)?.Genre,
            Layout = SelectedLayout,
            IsFavorite = _wantsFavorite,
            PendingTags = _tagDraft
        };
        if (_autosave.Automatic && saved.Revision is null && draft.Title.Length == 0 &&
            draft.Body.Length == 0 && _tagDraft is null)
        {
            _autosave.Discard(saved.Id);
            ShowStatus("输入后自动保存");
            return;
        }
        if (draft == saved)
        {
            if (_autosave.HasPending)
            {
                _autosave.Discard(saved.Id);
                ShowStatus("已保存");
            }
            return;
        }
        _autosave.Queue(saved.Id, draft);
        if (!_autosave.Automatic || RetryPoemButton.Visibility != Visibility.Visible)
            ShowStatus(_autosave.Automatic ? "待保存…" : "未保存");
    }

    private void OnSaved(Guid id, Poem saved)
    {
        if (_active is not { } previous || previous.Id != id)
            return;
        bool tagsChanged = _tagDraft is not null;
        _active = saved;
        _tagDraft = null;
        UpdateFavoriteButton();
        ShowStatus("已保存");
        if (previous.Revision is null || saved.Title != previous.Title || saved.Genre != previous.Genre ||
            saved.CollectionId != previous.CollectionId || saved.IsFavorite != previous.IsFavorite || tagsChanged)
            Run("诗作已保存，无法刷新列表", RefreshRows);
    }

    private void RetrySave(object sender, RoutedEventArgs e) => TryFlush();

    private void ShowStatus(string message, bool retry = false)
    {
        PoetryStatus.Text = message;
        bool manual = !_autosave.Automatic && _active is not null;
        RetryPoemButton.Content = retry ? "重试保存" : "保存";
        RetryPoemButton.Visibility = retry || manual ? Visibility.Visible : Visibility.Collapsed;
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

    private void LoadCollections(Guid scope)
    {
        _collections = _store.ReadCollections();
        var selected = _collections.SingleOrDefault(collection => collection.Id == scope)
            ?? _collections.Single(collection => collection.Id == PoetryStore.DefaultCollectionId);
        UpdateControls(() =>
        {
            Collections.ItemsSource = _collections.Append(Favorites).ToArray();
            CollectionChoice.ItemsSource = _collections;
        });
        ShowScope(selected);
    }

    private void ShowScope(PoemCollection scope)
    {
        _scope = scope;
        _filter = AllGenres;
        ShowPoem(null, true);
        UpdateControls(() =>
        {
            Collections.SelectedItem = scope;
            GenreFilter.SelectedItem = _filter;
        });
        CollectionHeading.Text = scope.Name;
        CollectionHeading.ToolTip = scope.Name;
        bool editable = scope.Id != PoetryStore.DefaultCollectionId && scope.Id != Favorites.Id;
        RenameCollectionButton.IsEnabled = editable;
        DeleteCollectionButton.IsEnabled = editable;
        RefreshRows();
    }

    private void CollectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || Collections.SelectedItem is not PoemCollection wanted || wanted.Id == _scope.Id)
            return;
        if (!TryLeave() || !Run("无法打开列表", () => ShowScope(wanted)))
            UpdateControls(() => Collections.SelectedItem = _scope);
    }

    private void FilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || GenreFilter.SelectedItem is not GenreOption wanted || wanted == _filter)
            return;
        if (!Run("无法筛选诗作", () => SetFilter(wanted)))
            UpdateControls(() => GenreFilter.SelectedItem = _filter);
    }

    private void SetFilter(GenreOption wanted)
    {
        var rows = ReadRows(_scope, wanted);
        _filter = wanted;
        UpdateControls(() => GenreFilter.SelectedItem = wanted);
        BindRows(rows);
    }

    private IReadOnlyList<PoemRow> ReadRows(PoemCollection scope, GenreOption filter) =>
        _store.ReadRows(scope.Id == Favorites.Id ? null : scope.Id, filter != AllGenres, filter.Genre, _tag);

    private void RefreshRows()
    {
        UpdateControls(() => _tag = TagChoices.Bind(TagFilter, _store.ReadTags(), _tag));
        BindRows(ReadRows(_scope, _filter));
    }

    private void TagFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating && TagFilter.SelectedItem is TagChoices choice)
        {
            _tag = choice.Name;
            Run("无法筛选诗作", RefreshRows);
        }
    }

    private void BindRows(IReadOnlyList<PoemRow> rows)
    {
        var row = rows.FirstOrDefault(item => item.Id == _active?.Id);
        UpdateControls(() =>
        {
            PoemList.ItemsSource = rows;
            PoemList.SelectedItem = row;
        });
        EmptyPoems.Text = _filter != AllGenres ? "没有符合此体裁的诗作" :
            _scope.Id == Favorites.Id ? "还没有收藏的诗作" : "此诗集还没有诗作";
        EmptyPoems.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (row is not null)
            PoemList.ScrollIntoView(row);
    }

    private void RestorePoemSelection() => UpdateControls(() =>
        PoemList.SelectedItem = PoemList.Items.OfType<PoemRow>().FirstOrDefault(row => row.Id == _active?.Id));

    private void PoemChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || PoemList.SelectedItem is not PoemRow wanted || wanted.Id == _active?.Id)
            return;
        if (!TryLeave() || !Run("无法打开诗作", () => ShowPoem(_store.ReadPoem(wanted.Id), true)))
            RestorePoemSelection();
    }

    private void ShowPoem(Poem? poem, bool readOnly)
    {
        _active = poem;
        _tagDraft = null;
        _wantsFavorite = poem?.IsFavorite == true;
        UpdateControls(() =>
        {
            EditorComposition.LoadText(PoemTitle, poem?.Title ?? "");
            CollectionChoice.SelectedItem = _collections.FirstOrDefault(collection => collection.Id == poem?.CollectionId);
            GenreChoice.SelectedItem = GenreChoice.Items.OfType<GenreOption>().First(item => item.Genre == poem?.Genre);
            LayoutChoice.SelectedItem = LayoutChoice.Items.OfType<LayoutOption>()
                .First(item => item.Layout == (poem?.Layout ?? PoemLayout.Center));
            WorkEditor.Open(poem?.Body, poem?.Format ?? WorkBodyFormat.Markdown, !readOnly, SelectedLayout, poem?.Genre);
            WorkEditor.ShowTags(poem is { Revision: not null } ? _store.ReadTags(poem.Id) : []);
        });
        UpdateFavoriteButton();
        PoemPane.Visibility = poem is null ? Visibility.Collapsed : Visibility.Visible;
        EmptyReader.Visibility = poem is null ? Visibility.Visible : Visibility.Collapsed;
        ShowStatus(poem is null ? "" : poem.Revision is null ? "新稿尚未保存" : "已保存");
        RestorePoemSelection();
    }

    private void UpdateMetadataAvailability() =>
        GenreChoice.IsEnabled = LayoutChoice.IsEnabled = CollectionChoice.IsEnabled = WorkEditor.IsEditing;

    private void UpdateFavoriteButton()
    {
        FavoriteButton.IsEnabled = _active is not null && (_active.Revision is not null || !_autosave.Automatic);
        FavoriteButton.Content = _wantsFavorite ? "取消收藏" : "收藏";
    }

    private void ToggleFavorite(object sender, RoutedEventArgs e)
    {
        if (_active is null || _autosave.Automatic && _active.Revision is null || !FinishInput())
            return;
        _wantsFavorite = !_wantsFavorite;
        UpdateFavoriteButton();
        TryKeep();
    }

    private void NewPoem(object sender, RoutedEventArgs e)
    {
        if (TryLeave() && Run("无法新建诗作", () =>
        {
            if (_scope.Id == Favorites.Id)
                ShowScope(_collections.Single(collection => collection.Id == PoetryStore.DefaultCollectionId));
            else if (_filter != AllGenres)
                SetFilter(AllGenres);
            ShowPoem(_store.CreateDraft(_scope.Id), false);
        }))
            PoemTitle.Focus();
    }

    private void RandomPoem(object sender, RoutedEventArgs e)
    {
        if (!TryPrepare())
            return;
        Run("无法打开随机诗作", () =>
        {
            if (_store.ReadRandom() is { } poem)
            {
                if (TryLeave())
                    ShowPoem(poem, true);
            }
            else
                ShowStatus("没有可读诗作。");
        });
    }

    private void DeletePoem(object sender, RoutedEventArgs e)
    {
        if (!FinishInput() || !_autosave.Automatic && !TryLeave() || _active is not { } poem)
            return;
        CaptureEdits();
        string title = string.IsNullOrWhiteSpace(PoemTitle.Text) ? poem.DisplayTitle : PoemTitle.Text;
        _autosave.SetPaused(true);
        try
        {
            if (_confirm($"删除诗作《{title}》？", "删除诗作"))
            {
                Run("无法删除诗作", () =>
                {
                    _store.DeletePoem(poem);
                    _autosave.Discard(poem.Id);
                    ShowPoem(null, true);
                    RefreshRows();
                });
            }
        }
        finally
        {
            _autosave.SetPaused(false);
        }
    }

    private void NewCollection(object sender, RoutedEventArgs e) => EditCollection(null);
    private void RenameCollection(object sender, RoutedEventArgs e) => EditCollection(_scope);

    private async void EditCollection(PoemCollection? existing)
    {
        if (!TryPrepare())
            return;
        string? name = await EditorDialog.ReadName(Window.GetWindow(this), existing is null ? "新建诗集" : "修改诗集名",
            "诗集名称", existing?.Name);
        if (name is not null && name != existing?.Name)
            SaveCollection(existing, name);
    }

    internal void SaveCollection(PoemCollection? existing, string name)
    {
        if (TryLeave())
            Run("无法保存诗集", () => LoadCollections(_store.SaveCollection(existing, name).Id));
    }

    private void DeleteCollection(object sender, RoutedEventArgs e)
    {
        var collection = _scope;
        if (collection.Id == Favorites.Id || collection.Id == PoetryStore.DefaultCollectionId || !TryLeave() ||
            !_confirm($"删除《{collection.Name}》诗集？诗作将移入“未归类”。", "删除诗集"))
            return;
        Run("无法删除诗集", () =>
        {
            _store.DeleteCollection(collection);
            LoadCollections(PoetryStore.DefaultCollectionId);
        });
    }

    private void BackToPoems(object sender, RoutedEventArgs e)
    {
        if (TryLeave())
            ShowPoem(null, true);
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

    private bool Confirm(string question, string caption) =>
        MessageBox.Show(Window.GetWindow(this), question, caption, MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
}
