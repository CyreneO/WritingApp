using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LocalWriter;

public partial class ThemeLibraryWindow : UserControl
{
    internal sealed record Item(WritingTheme Theme, Brush Background, string Detail);
    private readonly ThemeStore _store;
    private readonly Action<WritingTheme> _apply;

    internal ThemeLibraryWindow(ThemeStore store, Action<WritingTheme> apply)
    {
        _store = store;
        _apply = apply;
        InitializeComponent();
        Reload();
    }

    private void Reload()
    {
        var catalog = _store.Refresh();
        var active = _store.VisibleCurrent();
        CurrentLabel.Text = $"当前主题 · {active.Name}";
        Errors.Text = string.Join("\n", catalog.Errors);
        var items = catalog.Themes.Select(theme => new Item(theme,
            (Brush)new BrushConverter().ConvertFromString(theme.Configuration.BackgroundColor)!,
            theme.SelectionId == active.SelectionId ? "当前" : theme.IsPreset ? "系统预设" : "")).ToArray();
        ThemeList.ItemsSource = items;
        ThemeList.SelectedItem = items.SingleOrDefault(item => item.Theme.SelectionId == active.SelectionId) ?? items[0];
        if (catalog.Errors.Count == 0 || active.Warning is not null)
            _apply(active);
    }

    private WritingTheme? Selected => (ThemeList.SelectedItem as Item)?.Theme;
    private void CloseLibrary(object sender, RoutedEventArgs e) => ((MainWindow)Window.GetWindow(this)).PopPage();

    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EditButton is null)
            return;
        EditButton.IsEnabled = Selected is { IsPreset: false };
        ApplyButton.IsEnabled = Selected is not null;
        if (Attribution is not null)
            Attribution.Visibility = Selected?.PresetKey == ThemeStore.CyrenePreset ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyTheme(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } theme)
            return;
        Run(() =>
        {
            _apply(_store.Select(theme));
            ((MainWindow)Window.GetWindow(this)).PopPage();
        });
    }

    private void NewTheme(object sender, RoutedEventArgs e)
    {
        var template = Selected ?? ThemeStore.Preset("light");
        var icon = template.Configuration with { Id = "theme-" + Guid.NewGuid().ToString("N"), Name = "" };
        OpenEditor(template with { Configuration = icon, PresetKey = null }, isNew: true);
    }

    private void EditTheme(object sender, RoutedEventArgs e)
    {
        if (Selected is { IsPreset: false } theme)
            OpenEditor(theme, isNew: false);
    }

    private void OpenEditor(WritingTheme theme, bool isNew)
    {
        var editor = new ThemeEditorWindow(theme, candidate =>
        {
            _apply(_store.Save(candidate));
            Reload();
        });
        ((MainWindow)Window.GetWindow(this)).PushPage(isNew ? "新建主题" : "编辑主题", editor);
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception ex) when (DatabaseBackups.IsDataError(ex)) { Errors.Text = ex.Message; }
    }
}
