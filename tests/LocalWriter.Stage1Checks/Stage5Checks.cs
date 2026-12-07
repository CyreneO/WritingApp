using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using LocalWriter;

namespace LocalWriter.Stage1Checks;

internal static class Stage5Checks
{
    internal static void Run(WritingDatabase database, string path)
    {
        CheckUpgrade(database);
        var store = new PoetryStore(database);
        var defaultId = PoetryStore.DefaultCollectionId;
        bool allowDelete = false;
        string prompt = "";
        bool Confirm(string message, string caption)
        {
            prompt = message;
            return allowDelete;
        }
        var window = new MainWindow(database, Confirm);
        window.Show();
        try
        {
            var page = OpenPoetry(window);
            Ensure(CollectionList(page).Items.OfType<PoemCollection>().Select(item => item.Name).SequenceEqual(new[] { "未归类", "收藏" }),
                "default collection and favorites are present");
            Ensure(!Find<Button>(page, "RenameCollectionButton").IsEnabled && !Find<Button>(page, "DeleteCollectionButton").IsEnabled,
                "default collection is protected");
            Click(page, "RandomButton");
            Ensure(Find<TextBlock>(page, "PoetryStatus").Text.Contains("没有可读诗作"), "empty random");
            Click(page, "NewPoemButton");
            Click(page, "RandomButton");
            Ensure(store.ReadRandom() is null, "empty new draft is not a saved poem");

            var title = Find<TextBox>(page, "PoemTitle");
            var body = Find<TextBox>(page, "PoemBody");
            title.Text = "檐前与山门";
            body.Text = "雨落檐前  ";
            Append(body, "\r\n");
            Append(body, "\r\n");
            Append(body, "\r\n");
            Append(body, "  月过山门\t𠮷");
            const string poemText = "雨落檐前  \r\n\r\n\r\n  月过山门\t𠮷";
            Ensure(body.Text == poemText, "raw text preserves two blank lines, edge spaces, tab and supplementary character");
            Ensure(store.ReadRows(defaultId, false, null).Count == 0, "new draft waits for autosave");
            PumpUntil(() => store.ReadRows(defaultId, false, null).Count == 1);
            Guid firstId = store.ReadRows(defaultId, false, null).Single().Id;
            Ensure(store.ReadPoem(firstId).Body == poemText && store.ReadPoem(firstId).Layout == PoemLayout.Center,
                "autosave preserves the original with the default centered layout");
            var editor = Round2WindowChecks.Editor(page);
            WaitForLayout(editor, TextAlignment.Center);
            var centered = Layout(editor);
            Click(editor, "ReadButton");
            WaitForLayout(editor, TextAlignment.Center);
            Ensure(body.IsReadOnly && centered == Layout(editor), "centered preview and reader share layout settings and four lines");
            Click(editor, "EditButton");
            SelectOption(Find<ComboBox>(page, "LayoutChoice"), "左侧缩进");
            WaitForLayout(editor, TextAlignment.Left);
            var indented = Layout(editor);
            Ensure(!body.IsReadOnly && indented.Padding.Left > centered.Padding.Left && indented.Lines == 4,
                $"indent changes alignment and padding while keeping two blank lines ({centered}, {indented}, readonly {body.IsReadOnly}, mode {editor.IsEditing}, format {editor.Format})");
            Click(editor, "ReadButton");
            WaitForLayout(editor, TextAlignment.Left);
            Ensure(body.IsReadOnly && Layout(editor) == indented && body.Text == poemText, "indented reading matches preview");

            window.Close();
            var reopened = new WritingDatabase(path);
            reopened.Initialize();
            window = new MainWindow(reopened, Confirm);
            window.Show();
            page = OpenPoetry(window);
            editor = Round2WindowChecks.Editor(page);
            title = Find<TextBox>(page, "PoemTitle");
            body = Find<TextBox>(page, "PoemBody");
            SelectOption(Find<ComboBox>(page, "GenreFilter"), "未选体裁");
            Ensure(PoemList(page).Items.OfType<PoemRow>().Single().Id == firstId, "unset genre can be filtered");
            SelectOption(Find<ComboBox>(page, "GenreFilter"), "现代诗");
            Ensure(PoemList(page).Items.Count == 0, "genre mismatch hides the only poem");
            Click(page, "RandomButton");
            Ensure(title.Text == "檐前与山门" && body.IsReadOnly && body.Text == poemText &&
                !editor.IsEditing, "single saved poem opens despite current genre filter");
            window.Width = 680;
            window.UpdateLayout();
            WaitForLayout(editor, TextAlignment.Left);
            Ensure(body.Text == poemText && Layout(editor).Lines == 4, "lines and blanks survive resize and reopen");
            window.Width = 960;
            Console.WriteLine("PASS empty/single random, autosave and exact WPF geometry in both layout modes");

            page.SaveCollection(null, "古韵");
            var classical = (PoemCollection)CollectionList(page).SelectedItem;
            page.SaveCollection(classical, "古韵集");
            classical = (PoemCollection)CollectionList(page).SelectedItem;
            Ensure(classical.Name == "古韵集", "collection rename");
            SelectCollection(page, defaultId);
            SelectPoem(page, firstId);
            Click(editor, "EditButton");
            Find<ComboBox>(page, "CollectionChoice").SelectedItem = classical;
            SelectOption(Find<ComboBox>(page, "GenreChoice"), "古体诗");
            Ensure(PoemList(page).Items.Count == 0 && store.ReadPoem(firstId).CollectionId == classical.Id &&
                store.ReadPoem(firstId).Genre == PoemGenre.Classical, "new collection and genre saved");
            var assignment = Find<ComboBox>(page, "CollectionChoice");
            assignment.SelectedItem = assignment.Items.OfType<PoemCollection>().Single(item => item.Id == defaultId);
            Ensure(store.ReadPoem(firstId).CollectionId == defaultId && PoemList(page).Items.Count == 1, "move out of a custom collection explicitly");
            assignment.SelectedItem = classical;
            SelectCollection(page, classical.Id);
            var genreFilter = Find<ComboBox>(page, "GenreFilter");
            SelectOption(genreFilter, "古体诗");
            Ensure(PoemList(page).Items.OfType<PoemRow>().Single().Id == firstId, "classical filter includes the poem");
            SelectOption(genreFilter, "自由体");
            Ensure(PoemList(page).Items.Count == 0, "another genre excludes the poem");
            SelectOption(genreFilter, "古体诗");
            SelectPoem(page, firstId);
            Click(page, "FavoriteButton");
            Ensure(PoemList(page).Items.OfType<PoemRow>().Single().IsFavorite, "favorite mark updates in original collection");
            SelectCollection(page, Guid.Empty);
            SelectPoem(page, firstId);
            Ensure(body.IsReadOnly && body.Text == poemText, "open from favorites");
            Click(page, "FavoriteButton");
            Ensure(PoemList(page).Items.Count == 0 && store.ReadPoem(firstId).CollectionId == classical.Id,
                "unfavorite removes the row without moving the poem");

            SelectCollection(page, classical.Id);
            Click(page, "DeleteCollectionButton");
            Ensure(prompt.Contains("古韵集") && prompt.Contains("未归类") && store.ReadPoem(firstId).CollectionId == classical.Id,
                "canceled removal keeps collection membership");
            allowDelete = true;
            Execute(database, """
                CREATE TRIGGER fail_collection_delete BEFORE DELETE ON poem_collections
                BEGIN SELECT RAISE(ABORT, 'collection fixture denied'); END;
                """);
            Click(page, "DeleteCollectionButton");
            Ensure(store.ReadPoem(firstId).CollectionId == classical.Id && store.ReadCollections().Any(item => item.Id == classical.Id),
                "final delete failure rolls back move and removal");
            Execute(database, "DROP TRIGGER fail_collection_delete;");
            Click(page, "DeleteCollectionButton");
            Ensure(store.ReadPoem(firstId).CollectionId == defaultId && store.ReadPoem(firstId).Body == poemText &&
                store.ReadCollections().Single().Id == defaultId && PoemList(page).Items.Count == 1,
                "confirmed removal moves poems to default with exact original intact");
            Console.WriteLine("PASS collection rename/move/filter, favorites sync and atomic collection deletion rollback");

            page.SaveCollection(null, "另一诗集");
            Click(page, "NewPoemButton");
            title.Text = "长诗行";
            string longLine = string.Concat(Enumerable.Repeat("一条延伸到窗外的诗行𠮷", 8));
            body.Text = longLine;
            Click(editor, "ReadButton");
            Guid longId = ((PoemRow)PoemList(page).SelectedItem).Id;
            window.Width = 1180;
            window.UpdateLayout();
            Round2WindowChecks.WaitFor(() => Round2WindowChecks.Rendered(editor).Contains(longLine), "long poem rendered");
            double wideHeight = VisualLineHeight(editor);
            double wideWidth = editor.Reader.ActualWidth;
            window.Width = 480;
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.Loaded, new Action(window.UpdateLayout));
            Round2WindowChecks.WaitFor(() => editor.Reader.ActualWidth < wideWidth && VisualLineHeight(editor) > wideHeight,
                "narrower reader wraps a source line visually");
            Click(editor, "EditButton");
            Click(window, "BackFromPoetry");
            Ensure(store.ReadPoem(longId).Body == longLine, "visual wraps are absent from persisted body");
            page = OpenPoetry(window);
            SelectCollection(page, Guid.Empty);
            for (int count = 0; count < 24; count++)
            {
                Click(page, "RandomButton");
                Ensure(title.Text is "长诗行" or "檐前与山门", "multi-poem random uses the whole saved library from empty favorites");
            }

            SelectCollection(page, defaultId);
            SelectPoem(page, firstId);
            Click(editor, "EditButton");
            Execute(database, """
                CREATE TRIGGER fail_poem_save BEFORE UPDATE ON poem_entries
                BEGIN SELECT RAISE(ABORT, 'poem fixture denied'); END;
                """);
            body.Text += "\r\n保存失败测试。";
            Click(window, "BackFromPoetry");
            Ensure(page.IsVisible && Find<Button>(page, "RetryPoemButton").IsVisible &&
                store.ReadPoem(firstId).Body == poemText && body.Text.EndsWith("保存失败测试。"), "failed save retains visible draft and rolls back");
            Execute(database, "DROP TRIGGER fail_poem_save;");
            Click(page, "RetryPoemButton");
            Ensure(store.ReadPoem(firstId).Body == body.Text, "retry saves exact text");
            allowDelete = false;
            Click(page, "DeletePoemButton");
            Ensure(prompt.Contains("檐前与山门") && store.ReadPoem(firstId).Body == body.Text, "poem deletion canceled");
            body.Text += "尚未提交。";
            allowDelete = true;
            Click(page, "DeletePoemButton");
            Ensure(PoemList(page).Items.Count == 0 && store.ReadRandom()?.Id == longId && !WorkExists(database, firstId),
                "poem delete discards pending save and removes the work only");
            Console.WriteLine("PASS width-dependent visual wrapping, full-library random, save failure/retry and confirmed poem deletion");
        }
        finally
        {
            Execute(database, "DROP TRIGGER IF EXISTS fail_poem_save; DROP TRIGGER IF EXISTS fail_collection_delete;");
            if (window.IsVisible)
                window.Close();
        }
    }

    private static void CheckUpgrade(WritingDatabase database)
    {
        var novel = new NovelStore(database);
        var book = novel.CreateBook(NovelColumn.Personal, "阶段 4 旧书");
        var chapter = novel.Save(novel.CreateChapter(book.Id) with { Title = "旧章节", Body = "旧章节正文𠮷。" });
        var blog = new BlogStore(database);
        var post = BlogPriorityChecks.SeedLegacy(database, "旧篇", "旧博客正文。", 2);
        database.WriteSetting("theme", "dark");
        database.Initialize();
        Ensure(novel.ReadChapter(book.Id, chapter.Id) == chapter && blog.ReadArticle(post.Id) == post &&
            database.ReadSetting("theme") == "dark", "version 4 upgrade keeps earlier content");
        var store = new PoetryStore(database);
        Ensure(store.ReadCollections().Single() == new PoemCollection(PoetryStore.DefaultCollectionId, "未归类"),
            "default collection seeded on upgrade");
        database.Initialize();
        Ensure(store.ReadCollections().Count == 1, "repeated startup does not duplicate the default");
        database.WriteSetting("theme", "light");
        Console.WriteLine("PASS version 4 upgrade and stable default collection");
    }

    private static PoetryPage OpenPoetry(MainWindow window)
    {
        Click(window, "PoemCard");
        return (PoetryPage)Find<ContentControl>(window, "PoetryHost").Content;
    }

    private static (TextAlignment Align, Thickness Padding, int Lines) Layout(MarkdownEditor editor) =>
        (editor.Reader.Document.TextAlignment, editor.Reader.Document.Blocks.FirstBlock?.Margin ?? default,
            editor.Reader.Document.Blocks.Count);

    private static void WaitForLayout(MarkdownEditor editor, TextAlignment value) =>
        Round2WindowChecks.WaitFor(() => Layout(editor) is var layout && layout.Align == value && layout.Lines == 4,
            "rendered poem keeps four source lines and selected alignment");

    private static double VisualLineHeight(MarkdownEditor editor)
    {
        var paragraph = editor.Reader.Document.Blocks.OfType<Paragraph>().Single();
        return paragraph.ContentEnd.GetCharacterRect(LogicalDirection.Backward).Bottom -
            paragraph.ContentStart.GetCharacterRect(LogicalDirection.Forward).Top;
    }

    private static void Append(TextBox box, string text)
    {
        box.Select(box.Text.Length, 0);
        box.SelectedText = text;
    }

    private static void PumpUntil(Func<bool> condition)
    {
        var frame = new DispatcherFrame();
        long timeout = Environment.TickCount64 + 4200;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        timer.Tick += (_, _) =>
        {
            if (condition() || Environment.TickCount64 >= timeout)
            {
                timer.Stop();
                frame.Continue = false;
            }
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
        Ensure(condition(), "autosave completed");
    }

    private static ListBox CollectionList(PoetryPage page) => Find<ListBox>(page, "Collections");
    private static ListBox PoemList(PoetryPage page) => Find<ListBox>(page, "PoemList");
    private static void SelectCollection(PoetryPage page, Guid id) =>
        CollectionList(page).SelectedItem = CollectionList(page).Items.OfType<PoemCollection>().Single(item => item.Id == id);
    private static void SelectPoem(PoetryPage page, Guid id) =>
        PoemList(page).SelectedItem = PoemList(page).Items.OfType<PoemRow>().Single(item => item.Id == id);
    private static void SelectOption(ComboBox choice, string label) =>
        choice.SelectedItem = choice.Items.Cast<object>().Single(item => item.ToString() == label);

    private static void Execute(WritingDatabase database, string sql)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static bool WorkExists(WritingDatabase database, Guid id)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM works WHERE id = $id);";
        command.Parameters.AddWithValue("$id", id.ToString());
        return (long)command.ExecuteScalar()! == 1;
    }

    private static T Find<T>(FrameworkElement root, string name) where T : class => (T)root.FindName(name);
    private static void Click(FrameworkElement root, string name) =>
        Find<Button>(root, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Ensure(bool passed, string description)
    {
        if (!passed)
            throw new InvalidOperationException(description);
    }
}
