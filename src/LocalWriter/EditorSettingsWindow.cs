using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using Microsoft.Win32;

namespace LocalWriter;

internal sealed class EditorSettingsWindow : UserControl
{
    internal static readonly (string Kind, string Name)[] Boards =
        [("diary", "日记"), ("blog", "博客"), ("chapter", "小说"), ("poem", "诗歌")];

    internal EditorSettingsWindow(MainWindow owner, WritingDatabase database)
    {
        Content = Page(MenuButton(owner, "通用设置", () => owner.PushPage("通用设置", General(owner, database))),
            MenuButton(owner, "模块设置", () => owner.PushPage("模块设置", Modules(owner, database))));
    }

    private static ScrollViewer Modules(MainWindow owner, WritingDatabase database) =>
        Page(Boards.Select(board => MenuButton(owner, board.Name,
            () => owner.PushPage($"{board.Name}设置", Module(owner, database, board.Kind, board.Name)))).ToArray());

    private static ScrollViewer General(MainWindow owner, WritingDatabase database)
    {
        var status = Status();
        var preference = database.ReadSavePreference();
        var automatic = new CheckBox { Content = "自动保存", IsChecked = preference.Automatic, Margin = new Thickness(0, 0, 0, 8) };
        var interval = new TextBox
        {
            Text = preference.Seconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Width = 96, IsEnabled = preference.Automatic, HorizontalAlignment = HorizontalAlignment.Left,
            Style = (Style)owner.FindResource("EditorTextBox")
        };
        AutomationProperties.SetName(interval, "自动保存间隔（秒）");
        var label = new Label { Content = "自动保存间隔（1～300 秒）", Target = interval };
        label.SetResourceReference(ForegroundProperty, "TextBrush");
        automatic.Click += (_, _) => UpdatePreference(automatic.IsChecked == true, preference.Seconds);
        interval.LostKeyboardFocus += (_, _) => CommitInterval();
        interval.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
                return;
            e.Handled = true;
            CommitInterval();
        };
        void CommitInterval()
        {
            if (!interval.IsEnabled)
                return;
            if (SavePreference.TryInterval(interval.Text, out int seconds))
                UpdatePreference(preference.Automatic, seconds);
            else
            {
                status.Text = "自动保存间隔须为 1～300 秒的整数。已保留上次有效值。";
                interval.Text = preference.Seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        void UpdatePreference(bool automaticMode, int seconds)
        {
            try
            {
                var candidate = new SavePreference(automaticMode, seconds);
                if (candidate != preference)
                {
                    if (owner.TrySetSavePreference(candidate))
                    {
                        preference = candidate;
                        status.Text = "";
                    }
                    else
                        status.Text = "请先在编辑区完成当前输入。";
                }
            }
            catch (Exception ex) when (DatabaseBackups.IsDataError(ex))
            {
                status.Text = $"设置保存失败。{ex.Message}";
            }
            automatic.IsChecked = preference.Automatic;
            interval.IsEnabled = preference.Automatic;
            interval.Text = preference.Seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        var size = Option(owner, "正文显示字号",
            WritingDatabase.TextSizes.Select(value => new Choice<int>(value, $"{value}%")),
            database.ReadTextSize(), owner.SetTextSize, status);
        var start = Option(owner, "启动默认页面",
            Boards.Select(board => new Choice<string>(board.Kind, board.Name)).Prepend(new("", "写作首页")),
            database.ReadStartPage() ?? "", value => database.WriteSetting("startup_board", value), status);
        var pathText = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        pathText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        string? directory = database.ReadExportDirectory();
        var clear = MenuButton(owner, "清除选择");
        var pick = MenuButton(owner, "选择文件夹…", PickDirectory);
        clear.Click += (_, _) => ChangeDirectory("");
        pick.Margin = new Thickness(0, 0, 6, 0);
        clear.Margin = new Thickness(0);
        var folderButtons = new WrapPanel();
        folderButtons.Children.Add(pick);
        folderButtons.Children.Add(clear);
        UpdateDirectory();
        return Page(automatic, label, interval, Heading("正文显示字号"), size, Heading("Markdown 导出默认目录"),
            pathText, folderButtons, Heading("启动默认页面"), start, status);

        void PickDirectory()
        {
            var picker = new OpenFolderDialog { Title = "选择 Markdown 默认导出目录" };
            // The final selection is validated for write access before we save it.
            if (ExportDirectory.Resolve(directory) is { } current)
                picker.InitialDirectory = current;
            if (picker.ShowDialog(owner) != true)
                return;
            if (ExportDirectory.Resolve(picker.FolderName) is { } chosen)
                ChangeDirectory(chosen);
            else
                status.Text = "该目录不可写或不在本机磁盘。请选择其他目录。";
        }

        void ChangeDirectory(string value)
        {
            try
            {
                database.WriteSetting("export_default_directory", value);
                directory = value.Length == 0 ? null : value;
                status.Text = "";
                UpdateDirectory();
            }
            catch (Exception ex) when (DatabaseBackups.IsDataError(ex))
            {
                status.Text = $"设置保存失败。{ex.Message}";
            }
        }

        void UpdateDirectory()
        {
            pathText.Text = directory ?? "每次选择";
            clear.IsEnabled = directory is not null;
        }
    }

    private static ScrollViewer Module(MainWindow owner, WritingDatabase database, string kind, string name)
    {
        var status = Status();
        bool saved = database.MarkdownEnabled(kind);
        var option = new CheckBox { Content = "Markdown 双栏编辑", IsChecked = saved, Padding = new Thickness(5, 0, 0, 0) };
        AutomationProperties.SetName(option, $"{name} Markdown 双栏编辑");
        option.Click += (_, _) =>
        {
            bool enabled = option.IsChecked == true;
            try
            {
                if (owner.TrySetMarkdown(kind, enabled))
                {
                    saved = enabled;
                    status.Text = "";
                    return;
                }
                status.Text = "请返回编辑区，完成输入或重试保存后再切换。";
            }
            catch (Exception ex) when (DatabaseBackups.IsDataError(ex))
            {
                status.Text = $"设置保存失败。{ex.Message}";
            }
            option.IsChecked = saved;
        };
        return Page(option, status);
    }

    private sealed record Choice<T>(T Value, string Label)
    {
        public override string ToString() => Label;
    }

    private static ComboBox Option<T>(MainWindow owner, string label, IEnumerable<Choice<T>> items, T value,
        Action<T> set, TextBlock status)
    {
        var choices = items.ToArray();
        var saved = choices.First(choice => EqualityComparer<T>.Default.Equals(choice.Value, value));
        var picker = new ComboBox { ItemsSource = choices, SelectedItem = saved,
            Style = (Style)owner.FindResource("EditorComboBox"), HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 130 };
        AutomationProperties.SetName(picker, label);
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is not Choice<T> selected || selected == saved)
                return;
            try
            {
                set(selected.Value);
                saved = selected;
                status.Text = "";
            }
            catch (Exception ex) when (DatabaseBackups.IsDataError(ex))
            {
                status.Text = $"设置保存失败。{ex.Message}";
                picker.SelectedItem = saved;
            }
        };
        return picker;
    }

    private static ScrollViewer Page(params UIElement[] controls)
    {
        var panel = new StackPanel { Margin = new Thickness(22), MaxWidth = 580 };
        panel.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
        foreach (var control in controls)
            panel.Children.Add(control);
        var scroll = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        scroll.SetResourceReference(BackgroundProperty, "WindowBrush");
        return scroll;
    }

    private static Button MenuButton(MainWindow owner, string label, Action? action = null)
    {
        var button = new Button { Content = label, Style = (Style)owner.FindResource("EditorButton"),
            HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 8) };
        if (action is not null)
            button.Click += (_, _) => action();
        return button;
    }

    private static TextBlock Status()
    {
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        return status;
    }

    private static TextBlock Heading(string text) => new()
    {
        Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 5)
    };
}
