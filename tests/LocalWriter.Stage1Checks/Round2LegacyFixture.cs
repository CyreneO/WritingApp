using System.IO;
using LocalWriter;

namespace LocalWriter.Stage1Checks;

internal static class Round2LegacyFixture
{
    internal static readonly DateOnly WritingDay = new(2026, 12, 5);
    internal const string Diary = "# 车次\r\n**原样**\r\n到站时写下「雨夜记事𠮷」。";
    internal const string Blog = "# 旧站牌\n**星号仍是正文**\n臺灣 · 𠮷";
    internal const string Chapter = "# 起点\r\n**引号内是旧稿**：𠮷";
    internal const string Poem = "  # 雨落檐前\r\n\r\n\r\n    **月过山门**𠮷  ";

    internal static void Create(string directory, string destination)
    {
        var database = new WritingDatabase(Path.Combine(directory, "writing.db"));
        if (File.Exists(database.DatabasePath) || File.Exists(destination))
            throw new IOException("请使用新建的样本目录和备份文件名。");
        using var lease = DatabaseLease.Acquire(database.DatabasePath);
        database.Initialize(targetVersion: 7);

        var diary = new DiaryStore(database);
        var first = diary.Save(diary.Create(WritingDay) with { Title = "车次日记", Body = Diary });
        diary.Save(diary.Create(WritingDay) with { Title = "同日记事", Body = "候车时写了一行\n# 候车" });
        diary.SaveEvent(WritingDay.AddDays(2), null, "只有日期事件 · 远行𠮷");

        var blogs = new BlogStore(database);
        var category = blogs.SaveCategory(null, "旧站台");
        var post = BlogPriorityChecks.SeedLegacy(database, "旧站牌", Blog, 3, category.Id);
        BlogPriorityChecks.SeedLegacy(database, "沿途", "100% 原样\r\n**低优先级**", 1);

        var novels = new NovelStore(database);
        var firstBook = novels.CreateBook(NovelColumn.Ai, "山路");
        var secondBook = novels.CreateBook(NovelColumn.Personal, "山路");
        var chapter = novels.Save(novels.CreateChapter(firstBook.Id) with { Title = "起点", Body = Chapter });
        var later = novels.Save(novels.CreateChapter(firstBook.Id) with { Title = "夜宿", Body = "山屋里有一盏灯。" });
        novels.MoveChapter(firstBook.Id, later.Id, chapter.Id, -1);
        var otherChapter = novels.Save(novels.CreateChapter(secondBook.Id) with { Title = "起点", Body = "# 起点\n这是另一本书。𠮷" });

        var poems = new PoetryStore(database);
        var collection = poems.SaveCollection(null, "山月");
        var poem = poems.Save(PoetryStore.NewDraft(collection.Id) with
        {
            Title = "檐前", Body = Poem, Layout = PoemLayout.Indented, Genre = PoemGenre.Classical, IsFavorite = true
        });

        var library = new LibraryStore(database);
        SeedTags(database, first.Id, ["旅途", "旧稿"]);
        library.WriteTags(post.Id, ["旧稿"]);
        SeedTags(database, chapter.Id, ["第一本"]);
        SeedTags(database, otherChapter.Id, ["第二本"]);
        library.WriteTags(poem.Id, ["诗行", "收藏"]);
        database.WriteSetting("theme", "dark");
        var info = new DatabaseBackups(database).Backup(destination, overwrite: false);
        Console.WriteLine($"BASELINE SQLite schema {info.Version}: {info.Summary}");
        Console.WriteLine($"Fixture application assembly: {typeof(WritingDatabase).Assembly.Location}");
    }

    internal static void SeedTags(WritingDatabase database, Guid workId, string[] names)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO tags (name) VALUES ($name) ON CONFLICT(name) DO NOTHING;
            INSERT INTO work_tags (work_id, tag_name) VALUES ($id, $name);
            """;
        command.Parameters.AddWithValue("$id", workId.ToString());
        var name = command.Parameters.AddWithValue("$name", "");
        foreach (string value in names)
        {
            name.Value = value;
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }
}
