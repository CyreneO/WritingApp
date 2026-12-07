using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace LocalWriter;

internal static class EditorDialog
{
    internal static async Task<string[]?> ReadTags(Window owner, IReadOnlyList<string> tags)
    {
        var input = new TextBox
        {
            Text = string.Join(Environment.NewLine, tags), AcceptsReturn = true, Height = 122,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(6)
        };
        input.Style = (Style)owner.FindResource("EditorTextBox");
        AutomationProperties.SetName(input, "每行一个标签");
        return await Show(owner, "编辑作品标签", input, () => true)
            ? input.Text.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None) : null;
    }

    internal static async Task<string?> ReadName(Window owner, string title, string label, string? previous)
    {
        var input = new TextBox { Text = previous ?? "", Padding = new Thickness(6), MaxLength = 120 };
        input.SetResourceReference(Control.BackgroundProperty, "CardBrush");
        input.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        AutomationProperties.SetName(input, label);
        string? result = null;
        return await Show(owner, title, input, () =>
        {
            result = input.Text.Trim();
            return result.Length > 0;
        }) ? result : null;
    }

    internal static async Task<(string Name, bool Annual)?> ReadDateEvent(Window owner, DateOnly day, DiaryDateRange range)
    {
        var input = new TextBox { Padding = new Thickness(6), MaxLength = 120,
            Style = (Style)owner.FindResource("EditorTextBox") };
        AutomationProperties.SetName(input, "事件名称");
        var annual = new CheckBox { Content = "每年同月同日", Margin = new Thickness(0, 10, 0, 4) };
        annual.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        var info = new TextBlock
        {
            Text = $"公历 {day.Month} 月 {day.Day} 日 · {range.First.Year} 至 {range.Last.Year} 年",
            TextWrapping = TextWrapping.Wrap
        };
        info.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        string name = "";
        return await Show(owner, "添加事件", input, () =>
        {
            name = input.Text.Trim();
            return name.Length != 0;
        }, annual, info) ? (name, annual.IsChecked == true) : null;
    }

    internal static async Task<DateOnly?> PickDate(Window owner, DateOnly day, DateOnly? last = null, bool create = false,
        DateOnly? first = null)
    {
        var input = new DatePicker
        {
            DisplayDateEnd = last?.ToDateTime(TimeOnly.MinValue),
            DisplayDateStart = first?.ToDateTime(TimeOnly.MinValue),
            SelectedDate = last is { } limit && day > limit ? null : day.ToDateTime(TimeOnly.MinValue)
        };
        AutomationProperties.SetName(input, create ? "补写日期（可输入更早的日期）" : first is null ? "新的所属日期" : "日期");
        DateOnly? result = null;
        return await Show(owner, create ? "补写日记" : first is null ? "修改日记日期" : "跳转日期", input, () =>
        {
            if (input.SelectedDate is not DateTime selected || string.IsNullOrWhiteSpace(input.Text))
                return false;
            result = DateOnly.FromDateTime(selected);
            return (last is null || result <= last) && (first is null || result >= first);
        }) ? result : null;
    }

    private static Task<bool> Show(Window owner, string title, Control input, Func<bool> accept, params UIElement[] options)
    {
        var main = (MainWindow)owner;
        var completion = new TaskCompletionSource<bool>();
        bool accepted = false;
        var panel = new StackPanel { Margin = new Thickness(20), MaxWidth = 470 };
        var label = new Label { Content = AutomationProperties.GetName(input), Target = input, Padding = new Thickness(0, 0, 0, 5) };
        label.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        panel.Children.Add(label);
        panel.Children.Add(input);
        foreach (var option in options)
            panel.Children.Add(option);

        var error = new TextBlock { Text = "请输入有效内容。", Visibility = Visibility.Collapsed, Margin = new Thickness(0, 5, 0, 0) };
        panel.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0) };
        var cancel = new Button { Content = "取消", Padding = new Thickness(12, 4, 12, 4),
            Margin = new Thickness(0, 0, 6, 0) };
        cancel.Click += (_, _) => main.PopPage();
        var save = new Button { Content = "确定", IsDefault = true, Padding = new Thickness(12, 4, 12, 4) };
        save.Click += (_, _) =>
        {
            if (accept())
            {
                accepted = true;
                main.PopPage();
            }
            else
                error.Visibility = Visibility.Visible;
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        panel.Children.Add(buttons);
        var scroll = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        scroll.Loaded += (_, _) => { input.Focus(); if (input is TextBox box) box.SelectAll(); };
        main.PushPage(title, scroll, () => completion.TrySetResult(accepted));
        return completion.Task;
    }
}
