using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LocalWriter;

namespace LocalWriter.Stage1Checks;

internal static class Stage3Checks
{
    internal static void Run(WritingDatabase database, string path)
    {
        var diaryId = MakeV2FixtureAndUpgrade(database);
        var store = new BlogStore(database);
        bool confirm = false;
        string? question = null;
        var window = new MainWindow(database, (message, _) =>
        {
            question = message;
            return confirm;
        });
        window.Show();
        try
        {
            Click(window, "BlogCard");
            var page = (BlogPage)((ContentControl)window.FindName("BlogHost")).Content;
            var categories = (ListBox)page.FindName("CategoryList");
            var rows = (ListBox)page.FindName("ArticleList");
            var title = (TextBox)page.FindName("ArticleTitle");
            var body = (TextBox)page.FindName("ArticleBody");
            var priority = (TextBox)page.FindName("PriorityInput");
            var category = (ComboBox)page.FindName("CategoryChoice");
            var retry = (Button)page.FindName("RetryArticleButton");

            Ensure(categories.Items.Cast<BlogCategory>().Select(item => item.Name).SequenceEqual(new[] { "全部" }) &&
                rows.Items.Count == 0, "first entry shows only All");
            Guid a = NewArticle("甲", "甲正文。");
            Ensure(page.TryFlush() && store.ReadArticle(a).CategoryId is null &&
                store.ReadArticle(a).Priority == BlogStore.DefaultPriority, "new article from All is uncategorized and normal");
            page.SaveCategory(null, "旅行");
            var travel = (BlogCategory)categories.SelectedItem;
            Ensure(travel.Name == "旅行" && rows.Items.Count == 0, "new category filters the list");
            Guid b = NewArticle("乙", "乙正文𠮷。");
            BlogPriorityChecks.Enter(priority, "0");
            Ensure(store.ReadArticle(b).Priority == 0 && store.ReadArticle(b).CategoryId == travel.Id,
                "new article in category inherits it and priority saves immediately");
            ChooseAll();
            Guid c = NewArticle("丙", "丙正文。");
            Ensure(page.TryFlush(), "save third article");
            EnsureOrder(b, c, a);
            SelectRow(a);
            body.Text += "\n甲，只改正文。";
            PumpUntil(() => store.ReadArticle(a).Body.EndsWith("甲，只改正文。"), 4200);
            EnsureOrder(b, c, a);
            BlogPriorityChecks.Enter(priority, "0");
            EnsureOrder(b, a, c);
            BlogPriorityChecks.Enter(priority, "255");
            EnsureOrder(b, c, a);
            BlogPriorityChecks.Enter(priority, "0");

            Execute(database, """
                UPDATE works SET created_utc = '2026-01-01T00:00:00.0000000+00:00' WHERE kind = 'blog';
                """);
            Click(window, "BackFromBlog");
            Click(window, "BlogCard");
            Guid[] equalOrder = new[] { a, b }.OrderBy(id => id.ToString(), StringComparer.Ordinal).Append(c).ToArray();
            EnsureOrder(equalOrder);
            Console.WriteLine("PASS first use, B/C/A, body-only edit, priority change and stable ID tie-break");

            categories.SelectedItem = categories.Items.Cast<BlogCategory>().Single(item => item.Id == travel.Id);
            EnsureOrder(b);
            page.SaveCategory(travel.Id, "旅途");
            Ensure(((BlogCategory)categories.SelectedItem).Name == "旅途", "category renamed in the sidebar");
            page.SaveCategory(null, "旅途");
            Ensure(store.ReadCategories().Count == 1, "duplicate name rejected");
            ChooseAll();
            SelectRow(a);
            category.SelectedItem = category.Items.Cast<BlogCategory>().Single(item => item.Id == travel.Id);
            Ensure(store.ReadArticle(a).CategoryId == travel.Id, "change article category");
            categories.SelectedItem = categories.Items.Cast<BlogCategory>().Single(item => item.Id == travel.Id);
            EnsureOrder(equalOrder.Take(2).ToArray());

            Click(page, "RemoveCategoryButton");
            Ensure(question?.Contains("旅途") == true && question.Contains("未归类") && store.ReadCategories().Count == 1,
                "cancel category deletion after explaining effect");
            confirm = true;
            Click(page, "RemoveCategoryButton");
            EnsureOrder(equalOrder);
            Ensure(store.ReadCategories().Count == 0 && store.ReadArticle(a).CategoryId is null &&
                store.ReadArticle(b).CategoryId is null && store.ReadArticle(b).Body == "乙正文𠮷。", "delete category keeps all content");
            Console.WriteLine("PASS category add, rename, filter, reassign, canceled delete, retained articles");

            Execute(database, """
                CREATE TRIGGER fail_blog_test BEFORE UPDATE ON blog_entries
                BEGIN SELECT RAISE(ABORT, 'blog test write denied'); END;
                """);
            SelectRow(b);
            body.Text = "故障时仍在编辑框。";
            Click(window, "BackFromBlog");
            Ensure(page.IsVisible && retry.IsVisible && body.Text == "故障时仍在编辑框。" &&
                store.ReadArticle(b).Body == "乙正文𠮷。", "failed save rolls back and preserves draft");
            Execute(database, "DROP TRIGGER fail_blog_test;");
            Click(page, "RetryArticleButton");
            Ensure(!retry.IsVisible && store.ReadArticle(b).Body == "故障时仍在编辑框。", "retry saves blog draft");
            confirm = false;
            Click(page, "DeleteArticleButton");
            Ensure(question?.Contains("乙") == true && store.ReadRows().Count == 3, "cancel article deletion");

            page.SaveCategory(null, "随笔");
            var essay = (BlogCategory)categories.SelectedItem;
            ChooseAll();
            SelectRow(b);
            body.Text += "返回前的一句。";
            BlogPriorityChecks.Enter(priority, "255");
            category.SelectedItem = category.Items.Cast<BlogCategory>().Single(item => item.Id == essay.Id);
            body.Text += "立即返回首页。";
            Click(window, "BackFromBlog");
            Click(window, "BlogCard");
            SelectRow(b);
            Ensure(body.Text.EndsWith("立即返回首页。") && priority.Text == "255" &&
                ((BlogCategory)category.SelectedItem).Id == essay.Id, "immediately return home and reopen both text and metadata");

            Click(page, "CloseArticleButton");
            for (int index = 0; index < 35; index++)
                store.Save(store.Create(null) with { Title = $"滚动文章 {index + 1:D2}" });
            Click(window, "BackFromBlog");
            Click(window, "BlogCard");
            window.UpdateLayout();
            var scroller = FindVisual<ScrollViewer>(rows) ?? throw new InvalidOperationException("article scroll viewer");
            Ensure(rows.Items.Count == 38 && scroller.ScrollableHeight > 0, "large list scrolls vertically");
            var last = (BlogRow)rows.Items[rows.Items.Count - 1];
            rows.ScrollIntoView(last);
            window.UpdateLayout();
            var container = (ListBoxItem)rows.ItemContainerGenerator.ContainerFromItem(last);
            Ensure(container is not null && container.ActualWidth > rows.ActualWidth - 40 &&
                last.DisplayTime.Length == 19 && last.DisplayPriority == "255", "bottom row spans the list and has a timestamp and priority");
            rows.SelectedItem = last;
            Ensure(title.Text == last.Title, "select the bottom row to open");
            body.Text = "这个待保存版本将随文章删除。";
            confirm = true;
            Click(page, "DeleteArticleButton");
            Ensure(store.ReadRows().All(row => row.Id != last.Id), "confirmed deletion discards dirty draft");
            Console.WriteLine("PASS save failure and retry, home persistence, scrollable full-width rows, article delete");

            Click(window, "BackFromBlog");
            Click(window, "DiaryCard");
            var diary = (DiaryPage)((ContentControl)window.FindName("DiaryHost")).Content;
            var diaryBody = (TextBox)diary.FindName("EntryBody");
            Ensure(diaryBody.Text == "旧日记内容𠮷。" && new DiaryStore(new WritingDatabase(path)).ReadDay(Today()).Single().Id == diaryId,
                "old diary opens unchanged after blog work");
            Console.WriteLine("PASS version 2 diary and theme survive migration and blog operations");

            Guid NewArticle(string name, string text)
            {
                Click(page, "NewArticleButton");
                title.Text = name;
                body.Text = text;
                return ((BlogRow)rows.SelectedItem).Id;
            }

            void ChooseAll() => categories.SelectedIndex = 0;

            void SelectRow(Guid id) => rows.SelectedItem = rows.Items.Cast<BlogRow>().Single(item => item.Id == id);

            void EnsureOrder(params Guid[] ids) =>
                Ensure(rows.Items.Cast<BlogRow>().Select(item => item.Id).SequenceEqual(ids), "sorted visible article list");
        }
        finally
        {
            if (window.IsVisible)
            {
                Execute(database, "DROP TRIGGER IF EXISTS fail_blog_test;");
                window.Close();
            }
        }
    }

    private static Guid MakeV2FixtureAndUpgrade(WritingDatabase database)
    {
        var diary = new DiaryStore(database);
        var old = diary.Save(diary.Create(Today()) with { Title = "旧日记", Body = "旧日记内容𠮷。" });
        diary.SaveEvent(Today(), null, "旧事件");
        database.WriteSetting("theme", "dark");
        database.Initialize();
        Ensure(database.ReadSetting("theme") == "dark" && diary.ReadMarks(Today(), Today())[Today()].Events.Single() == "旧事件",
            "migration keeps theme and event");
        database.WriteSetting("theme", "light");
        return old.Id;
    }

    private static DateOnly Today() => DateOnly.FromDateTime(DateTime.Today);

    private static T? FindVisual<T>(DependencyObject root) where T : DependencyObject
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            var match = child as T ?? FindVisual<T>(child);
            if (match is not null)
                return match;
        }
        return null;
    }

    private static void Execute(WritingDatabase database, string sql)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Click(FrameworkElement root, string name) =>
        ((Button)root.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void PumpUntil(Func<bool> condition, int limit)
    {
        if (condition())
            return;
        var frame = new DispatcherFrame();
        long deadline = Environment.TickCount64 + limit;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        timer.Tick += (_, _) =>
        {
            if (condition() || Environment.TickCount64 >= deadline)
            {
                timer.Stop();
                frame.Continue = false;
            }
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
        Ensure(condition(), "autosave reaches SQLite");
    }

    private static void Ensure(bool result, string message)
    {
        if (!result)
            throw new InvalidOperationException(message);
    }
}
