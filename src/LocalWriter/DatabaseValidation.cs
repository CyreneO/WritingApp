using System.Collections.Concurrent;
using System.IO;
using Microsoft.Data.Sqlite;

namespace LocalWriter;

internal sealed record LibraryInfo(int Version, long Diaries, long Blogs, long Chapters, long Poems, long Events, string Theme)
{
    internal string Summary => $"日记 {Diaries} 篇、博客 {Blogs} 篇、小说 {Chapters} 章、诗歌 {Poems} 首、日期事件 {Events} 项，{Theme}主题";
}

internal static class DatabaseValidation
{
    private static readonly ConcurrentDictionary<int, string[]> ExpectedSchemas = new();

    internal static LibraryInfo Inspect(string path, bool requireCurrent = false)
    {
        using var connection = Open(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA trusted_schema = OFF;";
        command.ExecuteNonQuery();
        command.CommandText = "PRAGMA application_id;";
        if ((long)command.ExecuteScalar()! != WritingDatabase.ApplicationId)
            throw new InvalidDataException("应用标识不匹配，这个文件不是本地写作数据库。");
        command.CommandText = "PRAGMA user_version;";
        long version = (long)command.ExecuteScalar()!;
        if (version < 1 || version > WritingDatabase.SchemaVersion || requireCurrent && version != WritingDatabase.SchemaVersion)
            throw new InvalidDataException($"无法识别或使用数据库结构版本 {version}。");
        command.CommandText = "PRAGMA encoding;";
        if (!Equals(command.ExecuteScalar(), "UTF-8"))
            throw new InvalidDataException("数据库文本编码应为 UTF-8。");

        if (!ReadSchema(connection).SequenceEqual(ExpectedSchemas.GetOrAdd((int)version, ExpectedSchema), StringComparer.Ordinal))
            throw new InvalidDataException("数据库表或约束与该版本的结构不一致。");

        command.CommandText = "PRAGMA integrity_check;";
        using (var check = command.ExecuteReader())
        {
            if (!check.Read() || check.GetString(0) != "ok" || check.Read())
                throw new InvalidDataException("SQLite 数据库完整性检查失败。");
        }
        command.CommandText = "PRAGMA foreign_key_check;";
        using (var check = command.ExecuteReader())
        {
            if (check.Read())
                throw new InvalidDataException($"关联约束检查失败，涉及表 {check.GetString(0)}。");
        }

        if (version >= 2)
        {
            var links = new List<string> { "SELECT work_id, 'diary' AS kind FROM diary_entries" };
            if (version >= 3) links.Add("SELECT work_id, 'blog' FROM blog_entries");
            if (version >= 4) links.Add("SELECT work_id, 'chapter' FROM novel_chapters");
            if (version >= 5) links.Add("SELECT work_id, 'poem' FROM poem_entries");
            command.CommandText = $"""
                SELECT w.id FROM works w LEFT JOIN ({string.Join(" UNION ALL ", links)}) a ON a.work_id = w.id
                GROUP BY w.id HAVING count(a.work_id) <> 1 OR min(a.kind) <> w.kind LIMIT 1;
                """;
            if (command.ExecuteScalar() is not null)
                throw new InvalidDataException("作品与所属板块的关联不完整。");
        }

        if (version >= 3)
        {
            command.CommandText = version >= WritingDatabase.NumericBlogPriorityVersion
                ? "SELECT 1 FROM blog_entries WHERE typeof(priority) <> 'integer' OR priority NOT BETWEEN 0 AND 255 LIMIT 1;"
                : "SELECT 1 FROM blog_entries WHERE typeof(priority) <> 'integer' OR priority NOT IN (1, 2, 3) LIMIT 1;";
            if (command.ExecuteScalar() is not null)
                throw new InvalidDataException("备份中的博客优先级超出该数据库版本允许的范围。");
        }

        if (version >= 5)
        {
            command.CommandText = "SELECT name FROM poem_collections WHERE id = $id;";
            command.Parameters.AddWithValue("$id", PoetryStore.DefaultCollectionId.ToString());
            if (!Equals(command.ExecuteScalar(), "未归类"))
                throw new InvalidDataException("默认诗集“未归类”缺失或被改名。");
            command.Parameters.Clear();
        }

        command.CommandText = "SELECT value FROM settings WHERE name = 'theme';";
        string? selected = (string?)command.ExecuteScalar();
        string theme = version >= WritingDatabase.ThemeVersion
            ? ThemeStore.ValidateSnapshot(connection, selected)
            : ThemeStore.Preset(selected ?? "light").Name;
        return new LibraryInfo((int)version, Count("diary_entries", 2), Count("blog_entries", 3),
            Count("novel_chapters", 4), Count("poem_entries", 5), Count("date_events", 2), theme);

        long Count(string table, int introduced)
        {
            if (version < introduced)
                return 0;
            command.CommandText = $"SELECT count(*) FROM {table};";
            return (long)command.ExecuteScalar()!;
        }
    }

    internal static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = mode, ForeignKeys = true, Pooling = false, DefaultTimeout = 3
        }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static string[] ExpectedSchema(int version)
    {
        using var memory = Open(":memory:", SqliteOpenMode.Memory);
        WritingDatabase.InitializeConnection(memory, version);
        return ReadSchema(memory);
    }

    private static string[] ReadSchema(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT type, name, tbl_name, coalesce(sql, '') FROM sqlite_schema
            WHERE name NOT LIKE 'sqlite\_%' ESCAPE '\' ORDER BY type, name;
            """;
        using var reader = command.ExecuteReader();
        var definitions = new List<string>();
        while (reader.Read())
        {
            definitions.Add($"{reader.GetString(0)}\n{reader.GetString(1)}\n{reader.GetString(2)}\n" +
                reader.GetString(3).Replace("\r\n", "\n", StringComparison.Ordinal).Trim());
        }
        return definitions.ToArray();
    }
}
