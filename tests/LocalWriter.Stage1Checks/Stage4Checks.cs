using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using LocalWriter;

namespace LocalWriter.Stage1Checks;

internal static class Stage4Checks
{
    internal static void Run(WritingDatabase database, string path)
    {
        CheckUpgrade(database);
        var store = new NovelStore(database);
        bool confirmed = false;
        string prompt = "";
        bool Confirm(string message, string caption)
        {
            prompt = message;
            return confirmed;
        }

        var window = new MainWindow(database, Confirm);
        window.Show();
        try
        {
            var page = OpenNovel(window);
            var ai = CreateBook(page, "AiColumn", NovelColumn.Ai);
            Guid aiStart = NewChapter(page, "起点", "AI：山下起步。");
            Guid aiNight = NewChapter(page, "夜宿", "AI：住在山屋𠮷。");

            var personal = CreateBook(page, "PersonalColumn", NovelColumn.Personal);
            Guid personalStart = NewChapter(page, "起点", "本人：从溪边出发。");
            Guid personalNight = NewChapter(page, "夜宿", "本人：在村里过夜。");
            Click(page, "BackToShelfButton");
            Ensure(store.ReadChapter(personal.Id, personalNight).Body == "本人：在村里过夜。", "leaving book flushes the active chapter");
            Click(page, "AiColumn");
            OpenBook(page, ai.Id);
            SelectChapter(page, aiNight);
            Ensure(Find<TextBox>(page, "ChapterBody").Text == "AI：住在山屋𠮷。", "duplicate book and chapter names stay isolated");
            Order(page, aiStart, aiNight);

            Execute(database, $"""
                CREATE TRIGGER fail_novel_swap BEFORE UPDATE OF position ON novel_chapters
                WHEN OLD.work_id = '{aiStart}'
                BEGIN SELECT RAISE(ABORT, 'swap fixture denied'); END;
                """);
            Click(page, "MoveUpButton");
            Ensure(store.ReadChapters(ai.Id).Select(row => row.Position).SequenceEqual(new long[] { 1, 2 }),
                "the second update fails and rolls back the temporary position");
            Execute(database, "DROP TRIGGER fail_novel_swap;");
            Click(page, "MoveUpButton");
            Order(page, aiNight, aiStart);
            Ensure(!Find<Button>(page, "MoveUpButton").IsEnabled, "first chapter cannot move up");
            Click(page, "MoveUpButton");
            Order(page, aiNight, aiStart);
            var body = Find<TextBox>(page, "ChapterBody");
            body.Text += "\n立即关窗。";
            window.Close();
            Ensure(!window.IsVisible, "normal window close");

            var reopened = new WritingDatabase(path);
            reopened.Initialize();
            var disk = new NovelStore(reopened);
            window = new MainWindow(reopened, Confirm);
            window.Show();
            page = OpenNovel(window);
            OpenBook(page, ai.Id);
            Order(page, aiNight, aiStart);
            Ensure(Find<ListBox>(page, "ChapterList").Items.OfType<NovelChapterRow>().Select(row => row.Title)
                .SequenceEqual(new[] { "夜宿", "起点" }), "reopened titles follow persisted positions");
            body = Find<TextBox>(page, "ChapterBody");
            Ensure(body.Text.EndsWith("立即关窗。"), "closing flush follows chapter ID after reorder");
            Click(page, "MoveDownButton");
            Order(page, aiStart, aiNight);
            Click(page, "MoveUpButton");
            Order(page, aiNight, aiStart);
            SelectChapter(page, aiStart);
            Ensure(!Find<Button>(page, "MoveDownButton").IsEnabled, "last chapter cannot move down");
            Click(page, "MoveDownButton");
            Order(page, aiNight, aiStart);
            body.Text += " 切章前。";
            SelectChapter(page, aiNight);
            body.Text += " 另一章。";
            SelectChapter(page, aiStart);
            Ensure(body.Text.EndsWith("切章前。") && disk.ReadChapter(ai.Id, aiNight).Body.EndsWith("另一章。"),
                "quick switching saves the text under the correct chapter");
            Click(page, "PersonalColumn");
            OpenBook(page, personal.Id);
            Order(page, personalStart, personalNight);
            Ensure(body.Text == "本人：从溪边出发。", "other column order and content after reopening");
            page.SaveBookName("山路·改名");
            Ensure(disk.ReadBooks(NovelColumn.Personal).Single().Title == "山路·改名" &&
                disk.ReadBooks(NovelColumn.Ai).Single().Title == "山路", "rename changes only the matching book");
            page.SaveBookName("山路");
            Console.WriteLine("PASS isolated same-name shelves and chapters, book rename, transactional reorder, boundaries and immediate saves");

            Click(page, "AiColumn");
            OpenBook(page, ai.Id);
            Click(page, "DeleteBookButton");
            Ensure(prompt.Contains("山路") && prompt.Contains("2 个章节") && disk.ReadChapters(ai.Id).Count == 2,
                "cancel whole-book deletion after title and chapter count");
            confirmed = true;
            Execute(database, """
                CREATE TRIGGER fail_novel_book_delete BEFORE DELETE ON novel_books
                BEGIN SELECT RAISE(ABORT, 'book deletion fixture denied'); END;
                """);
            Click(page, "DeleteBookButton");
            Ensure(disk.ReadChapters(ai.Id).Count == 2 && WorkCount(database, aiStart, aiNight) == 2,
                "book deletion failure restores already deleted chapter works");
            Execute(database, "DROP TRIGGER fail_novel_book_delete;");
            Click(page, "DeleteBookButton");
            Ensure(disk.ReadBooks(NovelColumn.Ai).Count == 0 && disk.ReadChapters(ai.Id).Count == 0 &&
                WorkCount(database, aiStart, aiNight) == 0, "confirmed deletion removes target book, links and works");
            Ensure(disk.ReadBooks(NovelColumn.Personal).Single().Id == personal.Id &&
                WorkCount(database, personalStart, personalNight) == 2, "same-name book is untouched");
            Console.WriteLine("PASS whole-book delete prompt and cancel, transactional rollback, targeted cleanup");

            Click(page, "PersonalColumn");
            OpenBook(page, personal.Id);
            Execute(database, """
                CREATE TRIGGER fail_novel_save BEFORE UPDATE ON works WHEN OLD.kind = 'chapter'
                BEGIN SELECT RAISE(ABORT, 'chapter save fixture denied'); END;
                """);
            body.Text = "本人：故障时仍可编辑。";
            Click(page, "BackToShelfButton");
            Ensure(Find<FrameworkElement>(page, "BookView").IsVisible && Find<Button>(page, "RetryChapterButton").IsVisible &&
                body.Text == "本人：故障时仍可编辑。" && disk.ReadChapter(personal.Id, personalStart).Body == "本人：从溪边出发。",
                "failed save blocks leaving the book and keeps the draft");
            window.Close();
            Ensure(window.IsVisible, "failed save blocks close");
            Execute(database, "DROP TRIGGER fail_novel_save;");
            Click(page, "RetryChapterButton");
            Ensure(disk.ReadChapter(personal.Id, personalStart).Body == body.Text, "retry writes surviving book");
            body.Text += " 回首页前。";
            Click(window, "BackFromNovel");
            page = OpenNovel(window);
            OpenBook(page, personal.Id);
            Ensure(body.Text.EndsWith("回首页前。"), "returning home flushes a chapter");

            var duplicate = NewChapter(page, "起点", "同一本书里同名、内容不同。");
            Ensure(page.TryFlush() && disk.ReadChapters(personal.Id).Count(row => row.Title == "起点") == 2,
                "same-title chapters can also coexist within one book");
            confirmed = false;
            Click(page, "DeleteChapterButton");
            Ensure(prompt.Contains("起点") && WorkCount(database, duplicate) == 1, "chapter deletion requires confirmation");
            body.Text += " 这段未保存。";
            confirmed = true;
            Click(page, "DeleteChapterButton");
            Ensure(page.TryFlush() && WorkCount(database, duplicate) == 0 && WorkCount(database, personalStart, personalNight) == 2,
                "deleting a dirty chapter discards its queued write and leaves the other chapters alone");
            Console.WriteLine("PASS surviving book editing, failed save and retry, home flush, duplicate chapter names and single-chapter delete");
        }
        finally
        {
            Execute(database, """
                DROP TRIGGER IF EXISTS fail_novel_swap;
                DROP TRIGGER IF EXISTS fail_novel_book_delete;
                DROP TRIGGER IF EXISTS fail_novel_save;
                """);
            if (window.IsVisible)
                window.Close();
        }
    }

    private static void CheckUpgrade(WritingDatabase database)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var diary = new DiaryStore(database);
        var entry = diary.Save(diary.Create(today) with { Title = "升级前日记", Body = "保存在版本 3。" });
        diary.SaveEvent(today, null, "升级前事件");
        var blog = new BlogStore(database);
        var group = blog.SaveCategory(null, "升级前分类");
        var article = BlogPriorityChecks.SeedLegacy(database, "升级前博客", "先前的博客正文。", 2, group.Id);
        database.WriteSetting("theme", "dark");
        database.Initialize();
        var novel = new NovelStore(database);
        Ensure(novel.ReadBooks(NovelColumn.Ai).Count == 0 && novel.ReadBooks(NovelColumn.Personal).Count == 0 &&
            diary.ReadDay(today).Single() == entry && diary.ReadMarks(today, today)[today].Events.Single() == "升级前事件" &&
            blog.ReadArticle(article.Id) == article && blog.ReadCategories().Single() == group && database.ReadSetting("theme") == "dark",
            "v3 migration keeps existing work and starts with empty shelves");
        database.WriteSetting("theme", "light");
        Console.WriteLine("PASS version 3 migration keeps diary, blog, dates, categories and theme");
    }

    private static NovelPage OpenNovel(MainWindow window)
    {
        Click(window, "NovelCard");
        return (NovelPage)Find<ContentControl>(window, "NovelHost").Content;
    }

    private static NovelBook CreateBook(NovelPage page, string columnButton, NovelColumn column)
    {
        Click(page, columnButton);
        var shelf = Find<ItemsControl>(page, "BookCards");
        Ensure(shelf.Items.Count == 0, "each new shelf starts empty");
        page.SaveBookName("山路");
        var book = shelf.Items.OfType<NovelBook>().Single();
        Ensure(book.Column == column, "new book belongs to selected column");
        OpenBook(page, book.Id);
        return book;
    }

    private static void OpenBook(NovelPage page, Guid book)
    {
        page.UpdateLayout();
        var cards = Find<ItemsControl>(page, "BookCards");
        var item = cards.Items.OfType<NovelBook>().Single(item => item.Id == book);
        var container = cards.ItemContainerGenerator.ContainerFromItem(item);
        var button = FindButton(container) ?? throw new InvalidOperationException("book card not rendered");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        page.UpdateLayout();
    }

    private static Button? FindButton(DependencyObject? root)
    {
        if (root is null)
            return null;
        if (root is Button button)
            return button;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            if (FindButton(VisualTreeHelper.GetChild(root, index)) is { } child)
                return child;
        }
        return null;
    }

    private static Guid NewChapter(NovelPage page, string title, string body)
    {
        Click(page, "NewChapterButton");
        Find<TextBox>(page, "ChapterTitle").Text = title;
        Find<TextBox>(page, "ChapterBody").Text = body;
        return ((NovelChapterRow)Find<ListBox>(page, "ChapterList").SelectedItem).Id;
    }

    private static void SelectChapter(NovelPage page, Guid id)
    {
        var chapters = Find<ListBox>(page, "ChapterList");
        chapters.SelectedItem = chapters.Items.OfType<NovelChapterRow>().Single(row => row.Id == id);
    }

    private static void Order(NovelPage page, params Guid[] expected) =>
        Ensure(Find<ListBox>(page, "ChapterList").Items.OfType<NovelChapterRow>().Select(row => row.Id).SequenceEqual(expected),
            "visible chapter order");

    private static long WorkCount(WritingDatabase database, params Guid[] ids)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM works WHERE id = $id;";
        var parameter = command.Parameters.Add("$id", Microsoft.Data.Sqlite.SqliteType.Text);
        return ids.Sum(id =>
        {
            parameter.Value = id.ToString();
            return (long)command.ExecuteScalar()!;
        });
    }

    private static void Execute(WritingDatabase database, string sql)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static T Find<T>(FrameworkElement root, string name) where T : class => (T)root.FindName(name);
    private static void Click(FrameworkElement root, string name) =>
        Find<ButtonBase>(root, name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static void Ensure(bool passed, string message)
    {
        if (!passed)
            throw new InvalidOperationException(message);
    }
}
