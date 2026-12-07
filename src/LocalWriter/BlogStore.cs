using System.Globalization;
using Microsoft.Data.Sqlite;

namespace LocalWriter;

internal sealed record BlogCategory(Guid? Id, string Name)
{
    public override string ToString() => Name;
}

internal sealed record BlogRow(Guid Id, string Title, int Priority, DateTimeOffset Created)
{
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? "无标题文章" : Title;
    public string DisplayTime => Created.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    public string DisplayPriority => Priority.ToString(CultureInfo.InvariantCulture);
    public override string ToString() => $"{DisplayTitle}，优先级 {DisplayPriority}，{DisplayTime}";
}

internal sealed record BlogArticle(Guid Id, string Title, string Body, long Revision, int Priority, Guid? CategoryId,
    WorkBodyFormat Format = WorkBodyFormat.PlainText)
{
    internal string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? "无标题文章" : Title;
    internal string[]? PendingTags { get; init; }
}

internal sealed class BlogStore(WritingDatabase database)
{
    internal const int DefaultPriority = 128;
    internal const string InvalidPriorityMessage = "请输入 0～255 的整数";

    internal static bool IsValidPriority(int priority) => priority is >= 0 and <= 255;

    internal IReadOnlyList<BlogCategory> ReadCategories()
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name FROM blog_categories ORDER BY name COLLATE NOCASE, id;";
        using var reader = command.ExecuteReader();
        var categories = new List<BlogCategory>();
        while (reader.Read())
            categories.Add(new BlogCategory(Guid.Parse(reader.GetString(0)), reader.GetString(1)));
        return categories;
    }

    internal string[] ReadTags() => new LibraryStore(database).AvailableTags("blog");
    internal string[] ReadTags(Guid id) => new LibraryStore(database).ReadTags(id);

    internal IReadOnlyList<BlogRow> ReadRows(Guid? categoryId = null, string? tag = null)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        string filter = tag is null ? "" :
            "AND EXISTS (SELECT 1 FROM work_tags t WHERE t.work_id = w.id AND t.tag_name = $tag)";
        command.CommandText = $"""
            SELECT w.id, w.title, b.priority, w.created_utc
            FROM blog_entries b JOIN works w ON w.id = b.work_id
            WHERE ($category IS NULL OR b.category_id = $category) {filter}
            ORDER BY b.priority ASC, w.created_utc DESC, w.id ASC;
            """;
        command.Parameters.AddWithValue("$category", DatabaseId(categoryId));
        if (tag is not null)
            command.Parameters.AddWithValue("$tag", tag);
        using var reader = command.ExecuteReader();
        var rows = new List<BlogRow>();
        while (reader.Read())
        {
            rows.Add(new BlogRow(Guid.Parse(reader.GetString(0)), reader.GetString(1),
                reader.GetInt32(2), DateTimeOffset.ParseExact(reader.GetString(3), "O", CultureInfo.InvariantCulture)));
        }
        return rows;
    }

    internal BlogArticle ReadArticle(Guid id)
        => FindArticle(id) ?? throw new InvalidOperationException("文章已被删除。");

    internal BlogArticle? FindArticle(Guid id)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT w.title, w.body, w.revision, b.priority, b.category_id, {database.BodyFormatColumn("w")}
            FROM blog_entries b JOIN works w ON w.id = b.work_id WHERE w.id = $id;
            """;
        command.Parameters.AddWithValue("$id", id.ToString());
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            return null;
        return new BlogArticle(id, reader.GetString(0), reader.GetString(1), reader.GetInt64(2),
            reader.GetInt32(3), reader.IsDBNull(4) ? null : Guid.Parse(reader.GetString(4)),
            (WorkBodyFormat)reader.GetInt32(5));
    }

    internal BlogArticle CreateDraft(Guid? category) =>
        new(Guid.NewGuid(), "", "", -1, DefaultPriority, category, database.NewBodyFormat("blog"));

    internal BlogArticle Create(Guid? category)
    {
        var article = CreateDraft(category) with { Revision = 0 };
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        Insert(command, article);
        transaction.Commit();
        return article;
    }

    private void Insert(SqliteCommand command, BlogArticle article)
    {
        WorkCommands.Create(command, article.Id, "blog", database.HasBodyFormat ? article.Format : null);
        command.CommandText = "INSERT INTO blog_entries (work_id, category_id) VALUES ($id, $category);";
        command.Parameters.AddWithValue("$id", article.Id.ToString());
        command.Parameters.AddWithValue("$category", DatabaseId(article.CategoryId));
        command.ExecuteNonQuery();
        command.Parameters.Clear();
    }

    internal BlogArticle Save(BlogArticle article)
    {
        if (!IsValidPriority(article.Priority))
            throw new InvalidOperationException(InvalidPriorityMessage);

        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        if (article.Revision < 0)
            Insert(command, article);
        long revision = Math.Max(0, article.Revision);
        WorkCommands.Update(command, article.Id, "blog", revision, article.Title, article.Body,
            database.HasBodyFormat ? article.Format : null);
        command.CommandText = "UPDATE blog_entries SET priority = $priority, category_id = $category WHERE work_id = $id;";
        command.Parameters.AddWithValue("$id", article.Id.ToString());
        command.Parameters.AddWithValue("$priority", article.Priority);
        command.Parameters.AddWithValue("$category", DatabaseId(article.CategoryId));
        WorkCommands.RequireMatch(command);
        if (article.PendingTags is { } tags)
            LibraryStore.WriteTags(transaction, article.Id, tags);
        transaction.Commit();
        return article with { Revision = revision + 1, PendingTags = null };
    }

    internal void Delete(BlogArticle article)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        WorkCommands.Delete(command, article.Id, "blog", article.Revision);
    }

    internal BlogCategory SaveCategory(Guid? id, string name)
    {
        name = name.Trim();
        if (name.Length is < 1 or > 120 || name is "全部" or "未归类")
            throw new InvalidOperationException("请输入 1–120 个字符的类别名称。“全部”和“未归类”已保留。");

        var category = new BlogCategory(id ?? Guid.NewGuid(), name);
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = id is null
            ? "INSERT INTO blog_categories (id, name) VALUES ($id, $name);"
            : "UPDATE blog_categories SET name = $name WHERE id = $id;";
        command.Parameters.AddWithValue("$id", category.Id!.Value.ToString());
        command.Parameters.AddWithValue("$name", name);
        try
        {
            WorkCommands.RequireMatch(command);
        }
        catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == 2067)
        {
            throw new InvalidOperationException("已有同名类别。", ex);
        }
        return category;
    }

    internal void DeleteCategory(Guid id)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$id", id.ToString());
        command.CommandText = """
            UPDATE works SET revision = revision + 1
            WHERE id IN (SELECT work_id FROM blog_entries WHERE category_id = $id);
            """;
        command.ExecuteNonQuery();
        command.CommandText = "DELETE FROM blog_categories WHERE id = $id;";
        WorkCommands.RequireMatch(command);
        transaction.Commit();
    }

    private static object DatabaseId(Guid? id) => id is Guid value ? value.ToString() : DBNull.Value;
}
