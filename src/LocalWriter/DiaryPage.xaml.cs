using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;

namespace LocalWriter;

public partial class DiaryPage : UserControl
{
    private readonly DiaryStore _store;
    private readonly Autosave<DiaryEntry> _autosave;
    private readonly Func<string, string, bool> _confirm;
    private readonly DiaryCalendar _calendar = new();
    private DiaryDateRange _range;
    private DateOnly _calendarToday;
    private IReadOnlyList<DiaryEntry> _entries = [];
    private DateOnly _day;
    private DiaryEntry? _active;
    private DateOnly _editedDay;
    private readonly EditorComposition _composition;
    private bool _updating;

    private TextBox EntryBody => WorkEditor.Source;

    internal DiaryPage(DiaryStore store, Func<string, string, bool>? confirm = null)
    {
        _store = store;
        _confirm = confirm ?? Confirm;
        _autosave = new Autosave<DiaryEntry>(store.Save);
        _autosave.Saved += OnSaved;
        _autosave.Failed += error => ShowSaveStatus($"保存失败，文字仍在编辑区。{error.Message}", true);
        InitializeComponent();
        WorkEditor.ReadingLayout = ReadingLayout.IndentedParagraphs;

        _composition = new EditorComposition(() => _active?.Id, CaptureEdits, EntryTitle, EntryBody);
        EntryBody.TextChanged += EditorChanged;
        RegisterName(nameof(EntryBody), EntryBody);
        WorkEditor.Wire(EntryTitle, TryKeep, TryLeave);
        var clock = new DispatcherTimer(TimeSpan.FromMinutes(1), DispatcherPriority.Background, (_, _) =>
        {
            if (IsVisible && _calendarToday != default && _calendarToday != _store.Today())
                Run("无法刷新日历", RefreshCalendar);
        }, Dispatcher);
        clock.Stop();
        Loaded += (_, _) => clock.Start();
        Unloaded += (_, _) => clock.Stop();
    }

    internal bool OpenToday() => TryLeave() && Run("无法读取日记", () => LoadDay(_store.ReadRange().Clamp(_store.Today())));

    internal Guid? CurrentWork => _active?.Id;
    internal void RefreshAfterSearch() => Run("无法刷新日记", () =>
    {
        _entries = _store.ReadDay(_day);
        var current = _entries.FirstOrDefault(entry => entry.Id == _active?.Id);
        if (current != _active)
            SelectEntry(current);
        else
            BindEntries(_active?.Id);
        RefreshCalendar();
    });
    internal void Highlight(string term) => WorkEditor.Highlight(term);
    internal bool OpenFound(WorkAddress work) => Run("无法打开日记", () =>
    {
        LoadDay(DateOnly.ParseExact(work.Date!, "yyyy-MM-dd", CultureInfo.InvariantCulture), work.Id);
        if (CurrentWork != work.Id)
            throw new InvalidOperationException("日记已删除或移到其他日期，请重新搜索。");
    });

    internal bool TryChooseDay(DateOnly day)
    {
        return TryLeave() && Run("无法读取日记", () =>
        {
            if (!_store.ReadRange().Contains(day))
                throw new InvalidOperationException("该日期超出月历范围。可通过“补写日记”新增更早日期。");
            LoadDay(day);
        });
    }

    internal bool TryPrepare()
    {
        if (!CompleteInput())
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
        ShowSaveStatus(_autosave.HasPending ? "未保存" : SaveStatus.Text);
    }

    internal bool TryLeave()
    {
        if (!TryPrepare())
            return false;
        bool temporary = _active is not null && (_active?.Revision < 0);
        bool discardEmpty = temporary && !_autosave.HasPending;
        if (!_autosave.Leave(Window.GetWindow(this), () => SelectEntry(temporary ? null : _active)))
            return false;
        if (discardEmpty)
            SelectEntry(null);
        return true;
    }

    private bool CompleteInput()
    {
        if (!_composition.IsComposing)
            return true;

        ShowSaveStatus(EditorComposition.FinishInputMessage);
        return false;
    }

    private void EditorChanged(object sender, TextChangedEventArgs e)
    {
        if (!_updating && _active is not null && !_composition.IsComposing)
            CaptureEdits();
    }

    private void CaptureEdits()
    {
        WorkEditor.UpdatePreview();
        if (_active is not { } entry)
            return;
        if (entry.Title == EntryTitle.Text && entry.Body == EntryBody.Text && entry.Format == WorkEditor.Format && entry.Day == _editedDay)
        {
            if (_autosave.HasPending)
            {
                _autosave.Discard(entry.Id);
                ShowSaveStatus("已保存");
            }
            return;
        }

        bool alreadyPending = _autosave.HasPending;
        _autosave.Queue(entry.Id, entry with { Title = EntryTitle.Text, Body = EntryBody.Text, Format = WorkEditor.Format, Day = _editedDay });
        if (!alreadyPending || !_autosave.Automatic || RetryButton.Visibility != Visibility.Visible)
            ShowSaveStatus(_autosave.Automatic ? "待保存…" : "未保存");
    }

    private void OnSaved(Guid id, DiaryEntry saved)
    {
        if (_active is not { } previous || previous.Id != id)
            return;
        _active = saved;
        if (previous.Revision < 0 || previous.Day != saved.Day)
        {
            _day = saved.Day;
            _entries = _store.ReadDay(_day);
            RefreshCalendar();
        }
        else
            _entries = _entries.Select(entry => entry.Id == id ? saved : entry).ToArray();
        BindEntries(id);
        ShowSaveStatus("已保存");
    }

    private void RetrySave(object sender, RoutedEventArgs e) => TryFlush();

    private void ShowSaveStatus(string message, bool retry = false)
    {
        SaveStatus.Text = message;
        bool manual = !_autosave.Automatic && _active is not null;
        RetryButton.Content = retry ? "重试保存" : "保存";
        RetryButton.Visibility = retry || manual ? Visibility.Visible : Visibility.Collapsed;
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
            ShowSaveStatus($"{action}。{ex.Message}", _autosave.HasPending);
            return false;
        }
    }

    private void LoadDay(DateOnly day, Guid? focus = null)
    {
        _entries = _store.ReadDay(day);
        _day = day;
        RefreshCalendar();
        SelectEntry(_entries.FirstOrDefault(entry => entry.Id == focus) ?? _entries.FirstOrDefault());
    }

    private void RefreshCalendar()
    {
        _range = _store.ReadRange();
        _calendarToday = _store.Today();
        DateOnly calendarDay = _range.Clamp(_day);
        var first = new DateOnly(calendarDay.Year, calendarDay.Month, 1);
        int gridStart = first.DayNumber - ((int)first.DayOfWeek + 6) % 7;
        var marks = _store.ReadMarks(DateOnly.FromDayNumber(Math.Max(0, gridStart)),
            DateOnly.FromDayNumber(Math.Min(DateOnly.MaxValue.DayNumber, gridStart + 41)));
        var details = _range.Contains(_day) ? marks : _store.ReadMarks(_day, _day);
        EventList.ItemsSource = EventsOn(_day, details.GetValueOrDefault(_day, DayMarks.Empty)).ToArray();
        EventList.SelectedItem = EventList.Items.OfType<DiaryDateEvent>().FirstOrDefault(item => !item.IsSystem)
            ?? EventList.Items.OfType<DiaryDateEvent>().FirstOrDefault();
        MonthLabel.Text = $"{calendarDay.Year} 年 {calendarDay.Month} 月";
        DateDetail.Text = $"{_day:yyyy-MM-dd} · {_calendar.Lunar(_day)?.ToString() ?? "暂无离线农历资料"}";
        CalendarNotice.Text = _range.HasOnlyFutureDiaries ? "日记日期均晚于月历上限。可从搜索打开并改期。"
            : !_range.Contains(_day) ? "该日期已在月历范围外，可返回今天或补写日记。"
            : _day.Year is < DiaryCalendar.FirstVerifiedYear or > DiaryCalendar.LastVerifiedYear
                ? "离线清明表覆盖 1901 至 2100 年。" : "";
        CalendarNotice.Visibility = CalendarNotice.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        DayLabel.Text = $"{_day.Month} 月 {_day.Day} 日 · 日记";
        NewEntryButton.IsEnabled = AddEventButton.IsEnabled = _range.Contains(_day);
        EventSelectionChanged(EventList, null);
        PreviousButton.IsEnabled = first > _range.First;
        NextButton.IsEnabled = calendarDay.Year != _range.Last.Year || calendarDay.Month != 12;
        RenderCalendar(gridStart, calendarDay.Month, marks);
    }

    private IEnumerable<DiaryDateEvent> EventsOn(DateOnly day, DayMarks marks) =>
        _calendar.Festivals(day).Concat(marks.Events.Select(name => new DiaryDateEvent(name)));

    private void RenderCalendar(int start, int month, IReadOnlyDictionary<DateOnly, DayMarks> marks)
    {
        CalendarCells.Children.Clear();
        for (int offset = 0; offset < 42; offset++)
        {
            int number = start + offset;
            if (number < 0 || number > DateOnly.MaxValue.DayNumber)
                continue;

            var date = DateOnly.FromDayNumber(number);
            if (!_range.Contains(date))
                continue;
            var mark = marks.GetValueOrDefault(date, DayMarks.Empty);
            var labels = EventsOn(date, mark).ToArray();
            string events = string.Join("、", labels.Select(item => item.Name));
            var button = new Button { Style = (Style)FindResource("DayCell"), Tag = date };
            if (date == _day)
            {
                button.SetResourceReference(BackgroundProperty, "SelectedBrush");
                button.SetResourceReference(BorderBrushProperty, "FocusBrush");
            }

            var content = new StackPanel();
            var label = new TextBlock { Text = date.Day.ToString(CultureInfo.InvariantCulture), TextAlignment = TextAlignment.Center };
            if (date.Month != month)
                label.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            if (date == _calendarToday)
                label.FontWeight = FontWeights.Bold;
            content.Children.Add(label);
            var dot = new Ellipse { Width = 4, Height = 4, Margin = new Thickness(0, 1, 0, 1),
                Visibility = mark.HasDiary ? Visibility.Visible : Visibility.Hidden };
            dot.SetResourceReference(Shape.FillProperty, "DiaryAccent");
            content.Children.Add(dot);
            var chips = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var item in labels)
                chips.Children.Add(EventChip(item));
            content.Children.Add(chips);
            button.Content = content;
            string description = $"{date:yyyy-MM-dd}{(mark.HasDiary ? "，有日记" : "")}{(events.Length > 0 ? "，" + events : "")}";
            AutomationProperties.SetName(button, description);
            button.ToolTip = description;
            button.Click += ChooseDate;
            Grid.SetRow(button, offset / 7);
            Grid.SetColumn(button, offset % 7);
            CalendarCells.Children.Add(button);
        }
    }

    private static StackPanel EventChip(DiaryDateEvent item)
    {
        var chip = new StackPanel { Orientation = Orientation.Horizontal, Width = 16, Height = 13, IsHitTestVisible = false };
        var square = new Border
        {
            Width = 5, Height = 5, Background = new SolidColorBrush(item.ChipColor),
            BorderThickness = new Thickness(0.5), VerticalAlignment = VerticalAlignment.Center
        };
        square.SetResourceReference(Border.BorderBrushProperty, "TextBrush");
        chip.Children.Add(square);
        chip.Children.Add(new TextBlock { Text = item.Initial, FontSize = 10, VerticalAlignment = VerticalAlignment.Center });
        return chip;
    }

    private void ChooseDate(object sender, RoutedEventArgs e)
    {
        var date = (DateOnly)((Button)sender).Tag;
        if (TryChooseDay(date))
            CalendarCells.Children.OfType<Button>().FirstOrDefault(button => Equals(button.Tag, date))?.Focus();
    }

    private void PreviousMonth(object sender, RoutedEventArgs e)
    {
        NavigateMonth(-1);
    }

    private void NextMonth(object sender, RoutedEventArgs e)
    {
        NavigateMonth(1);
    }

    private void NavigateMonth(int offset) => Run("无法翻月", () =>
    {
        var range = _store.ReadRange();
        var current = range.Clamp(_day);
        if (offset < 0 && (current.Year != range.First.Year || current.Month != 1) ||
            offset > 0 && (current.Year != range.Last.Year || current.Month != 12))
            TryChooseDay(current.AddMonths(offset));
    });

    private async void JumpToDate(object sender, RoutedEventArgs e)
    {
        if (!TryPrepare() || !Run("无法跳转日期", () => _range = _store.ReadRange()))
            return;
        if (await EditorDialog.PickDate(Window.GetWindow(this), _range.Clamp(_day), _range.Last, first: _range.First) is { } day)
            TryChooseDay(day);
    }

    private void GoToToday(object sender, RoutedEventArgs e) => OpenToday();

    private void EntrySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || EntryList.SelectedItem is not DiaryEntry wanted || _active?.Id == wanted.Id)
            return;
        if (TryLeave())
            SelectEntry(wanted);
        else
            BindEntries(_active?.Id);
    }

    private void BindEntries(Guid? selected)
    {
        _updating = true;
        try
        {
            EntryList.ItemsSource = _entries;
            EntryList.SelectedItem = _entries.FirstOrDefault(entry => entry.Id == selected);
            EmptyList.Visibility = _entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _updating = false;
        }
    }

    private void SelectEntry(DiaryEntry? entry)
    {
        _active = entry;
        _editedDay = entry?.Day ?? _day;
        BindEntries(entry?.Id);
        _updating = true;
        try
        {
            Editor.Visibility = entry is null ? Visibility.Collapsed : Visibility.Visible;
            EmptyEditor.Visibility = entry is null ? Visibility.Visible : Visibility.Collapsed;
            EntryDate.Text = entry is null ? "" : $"所属日期 {entry.Day:yyyy-MM-dd}";
            EditorComposition.LoadText(EntryTitle, entry?.Title ?? "");
            WorkEditor.Open(entry?.Body, entry?.Format ?? WorkBodyFormat.Markdown);
            ShowSaveStatus(entry is null ? "" : entry.Revision < 0 ? "新稿尚未保存" : "已保存");
        }
        finally
        {
            _updating = false;
        }
    }

    private void NewEntry(object sender, RoutedEventArgs e)
    {
        if (TryLeave() && Run("无法新建日记", () => CreateEntry(_day)))
            EntryTitle.Focus();
    }

    private async void BackdateEntry(object sender, RoutedEventArgs e)
    {
        if (!TryPrepare() || !Run("无法补写日记", () => _range = _store.ReadRange()))
            return;
        if (await EditorDialog.PickDate(Window.GetWindow(this), _range.Clamp(_day), _range.Last, create: true) is { } day &&
            TryLeave() && Run("无法补写日记", () => CreateEntry(day)))
            EntryTitle.Focus();
    }

    private void CreateEntry(DateOnly day)
    {
        if (_autosave.Automatic)
            LoadDay(day, _store.Create(day).Id);
        else
        {
            var draft = _store.CreateDraft(day);
            LoadDay(day);
            SelectEntry(draft);
        }
        WorkEditor.BeginEdit();
    }

    private async void MoveEntry(object sender, RoutedEventArgs e)
    {
        if (!TryPrepare() || _active is null || !Run("无法修改日期", () => _range = _store.ReadRange()))
            return;
        if (await EditorDialog.PickDate(Window.GetWindow(this), _editedDay, _range.Last) is { } date)
            MoveActiveEntry(date);
    }

    internal void MoveActiveEntry(DateOnly date)
    {
        if (!TryPrepare() || _active is null || date == _editedDay)
            return;
        _editedDay = date;
        EntryDate.Text = $"所属日期 {date:yyyy-MM-dd}";
        CaptureEdits();
        _autosave.FlushWhenAutomatic();
    }

    private void BackToDay(object sender, RoutedEventArgs e)
    {
        if (TryLeave())
            SelectEntry(null);
    }

    private void DeleteEntry(object sender, RoutedEventArgs e)
    {
        if (!CompleteInput() || !_autosave.Automatic && !TryLeave() || _active is not { } entry)
            return;
        CaptureEdits();
        string title = string.IsNullOrWhiteSpace(EntryTitle.Text) ? entry.DisplayTitle : EntryTitle.Text;
        _autosave.SetPaused(true);
        try
        {
            if (_confirm($"删除日记《{title}》？", "删除日记"))
                DeleteActiveEntry();
        }
        finally
        {
            _autosave.SetPaused(false);
        }
    }

    private void DeleteActiveEntry()
    {
        if (_active is not { } entry)
            return;
        Run("无法删除日记", () =>
        {
            if (entry.Revision >= 0)
                _store.Delete(entry);
            _autosave.Discard(entry.Id);
            SelectEntry(null);
            LoadDay(_store.ReadRange().Clamp(_day));
        });
    }

    private bool Confirm(string question, string caption) =>
        MessageBox.Show(Window.GetWindow(this), question, caption, MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private async void AddEvent(object sender, RoutedEventArgs e)
    {
        if (!TryPrepare())
            return;
        if (!Run("无法添加事件", () => _range = _store.ReadRange()) || !_range.Contains(_day))
            return;
        if (await EditorDialog.ReadDateEvent(Window.GetWindow(this), _day, _range) is not { } request)
            return;
        Run("无法添加事件", () =>
        {
            if (request.Annual)
            {
                var result = _store.SaveAnnualEvent(_day, request.Name);
                RefreshCalendar();
                MessageBox.Show(Window.GetWindow(this), $"新增 {result.Added} 条，跳过 {result.Skipped} 条已有同名事件。",
                    "年度事件", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
                ChangeEvent(null, request.Name);
        });
    }

    private async void EditEvent(object sender, RoutedEventArgs e)
    {
        if (EventList.SelectedItem is not DiaryDateEvent { IsSystem: false } item || !TryPrepare())
            return;
        var name = await EditorDialog.ReadName(Window.GetWindow(this), "编辑事件", "事件名称", item.Name);
        if (name is not null && name != item.Name)
            ChangeEvent(item.Name, name);
    }

    internal void ChangeEvent(string? previous, string name)
    {
        Run("无法保存事件", () =>
        {
            _store.SaveEvent(_day, previous, name);
            RefreshCalendar();
            EventList.SelectedItem = new DiaryDateEvent(name);
        });
    }

    private void DeleteEvent(object sender, RoutedEventArgs e)
    {
        if (EventList.SelectedItem is not DiaryDateEvent { IsSystem: false } item || !_range.Contains(_day) ||
            !TryPrepare() || !_confirm($"删除事件“{item.Name}”？", "删除事件"))
            return;
        Run("无法删除事件", () =>
        {
            _store.DeleteEvent(_day, item.Name);
            RefreshCalendar();
        });
    }

    private void EventSelectionChanged(object sender, SelectionChangedEventArgs? e)
    {
        EditEventButton.IsEnabled = _range.Contains(_day) && EventList.SelectedItem is DiaryDateEvent { IsSystem: false };
        DeleteEventButton.IsEnabled = EditEventButton.IsEnabled;
    }
}
