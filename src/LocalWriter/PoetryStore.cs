using Microsoft.Data.Sqlite;

namespace LocalWriter;

internal enum PoemGenre { Modern = 1, Classical, Ci, Prose, Free }
internal enum PoemLayout { Center = 0, Indented }

internal sealed record PoemCollection(Guid Id, string Name)
{
    public override string ToString() => Name;
}

internal sealed record PoemRow(Guid Id, string Title, PoemGenre? Genre, bool IsFavorite)
{
    public string DisplayTitle => PoetryStore.DisplayTitle(Title);
    public string DisplayGenre => PoetryStore.GenreName(Genre);
    public string FavoriteMark => IsFavorite ? "★" : "";
    public override string ToString() => IsFavorite ? $"{DisplayTitle}，已收藏" : DisplayTitle;
}

internal sealed record Poem(Guid Id, Guid CollectionId, string Title, string Body, long? Revision,
    PoemGenre? Genre, PoemLayout Layout, bool IsFavorite, WorkBodyFormat Format = WorkBodyFormat.PlainText)
{
    internal string DisplayTitle => PoetryStore.DisplayTitle(Title);
    internal string[]? PendingTags { get; init; }
}

internal sealed class PoetryStore(WritingDatabase database)
{
    internal static readonly Guid DefaultCollectionId = new("00000000-0000-0000-0000-000000000001");
    private const string WorkKind = "poem";
    private string PoemQuery => $"""
        SELECT w.id, p.collection_id, w.title, w.body, w.revision, p.genre, p.layout, p.is_favorite, {database.BodyFormatColumn("w")}
        FROM poem_entries p JOIN works w ON w.id = p.work_id
        """;

    internal IReadOnlyList<PoemCollection> ReadCollections()
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name FROM poem_collections ORDER BY id <> $default, name COLLATE NOCASE, id;";
        command.Parameters.AddWithValue("$default", DefaultCollectionId.ToString());
        using var reader = command.ExecuteReader();
        var collections = new List<PoemCollection>();
        while (reader.Read())
            collections.Add(new PoemCollection(Guid.Parse(reader.GetString(0)), reader.GetString(1)));
        return collections;
    }

    internal string[] ReadTags() => new LibraryStore(database).AvailableTags("poem");
    internal string[] ReadTags(Guid id) => new LibraryStore(database).ReadTags(id);

    internal IReadOnlyList<PoemRow> ReadRows(Guid? collectionId, bool filterGenre, PoemGenre? genre, string? tag = null)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        string tags = tag is null ? "" :
            "AND EXISTS (SELECT 1 FROM work_tags t WHERE t.work_id = w.id AND t.tag_name = $tag)";
        command.CommandText = $"""
            SELECT w.id, w.title, p.genre, p.is_favorite FROM poem_entries p JOIN works w ON w.id = p.work_id
            WHERE (($collection IS NULL AND p.is_favorite = 1) OR p.collection_id = $collection)
                AND ($filter = 0 OR p.genre IS $genre) {tags}
            ORDER BY w.created_utc DESC, w.id ASC;
            """;
        command.Parameters.AddWithValue("$collection", collectionId is Guid id ? id.ToString() : DBNull.Value);
        command.Parameters.AddWithValue("$filter", filterGenre);
        command.Parameters.AddWithValue("$genre", DatabaseGenre(genre));
        if (tag is not null)
            command.Parameters.AddWithValue("$tag", tag);
        using var reader = command.ExecuteReader();
        var poems = new List<PoemRow>();
        while (reader.Read())
            poems.Add(new PoemRow(Guid.Parse(reader.GetString(0)), reader.GetString(1), GetGenre(reader, 2), reader.GetBoolean(3)));
        return poems;
    }

    internal Poem ReadPoem(Guid id)
        => FindPoem(id) ?? throw new InvalidOperationException("诗作已被删除。");

    internal Poem? FindPoem(Guid id)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = PoemQuery + "\nWHERE w.id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            return null;
        return GetPoem(reader);
    }

    internal Poem? ReadRandom()
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = PoemQuery + "\nORDER BY random() LIMIT 1;";
        using var reader = command.ExecuteReader();
        return reader.Read() ? GetPoem(reader) : null;
    }

    internal Poem CreateDraft(Guid collectionId) => NewDraft(collectionId) with { Format = database.NewBodyFormat(WorkKind) };

    internal static Poem NewDraft(Guid collectionId) =>
        new(Guid.NewGuid(), collectionId, "", "", null, null, PoemLayout.Center, false, WorkBodyFormat.Markdown);

    internal Poem Save(Poem poem)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        long revision = poem.Revision ?? 0;
        WorkBodyFormat? format = database.HasBodyFormat ? poem.Format : null;
        if (poem.Revision is null)
            WorkCommands.Create(command, poem.Id, WorkKind, format);
        WorkCommands.Update(command, poem.Id, WorkKind, revision, poem.Title, poem.Body, format);

        command.CommandText = poem.Revision is null
            ? """
                INSERT INTO poem_entries (work_id, collection_id, genre, layout, is_favorite)
                VALUES ($id, $collection, $genre, $layout, $favorite);
                """
            : """
                UPDATE poem_entries SET collection_id = $collection, genre = $genre, layout = $layout, is_favorite = $favorite
                WHERE work_id = $id;
                """;
        command.Parameters.AddWithValue("$id", poem.Id.ToString());
        command.Parameters.AddWithValue("$collection", poem.CollectionId.ToString());
        command.Parameters.AddWithValue("$genre", DatabaseGenre(poem.Genre));
        command.Parameters.AddWithValue("$layout", (int)poem.Layout);
        command.Parameters.AddWithValue("$favorite", poem.IsFavorite);
        WorkCommands.RequireMatch(command);
        if (poem.PendingTags is { } tags)
            LibraryStore.WriteTags(transaction, poem.Id, tags);
        transaction.Commit();
        return poem with { Revision = revision + 1, Format = format ?? WorkBodyFormat.PlainText, PendingTags = null };
    }

    internal void DeletePoem(Poem poem)
    {
        if (poem.Revision is not long revision)
            return;
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        WorkCommands.Delete(command, poem.Id, WorkKind, revision);
    }

    internal PoemCollection SaveCollection(PoemCollection? existing, string name)
    {
        if (existing?.Id == DefaultCollectionId)
            throw new InvalidOperationException("“未归类”诗集的名称固定。");
        name = name.Trim();
        if (name.Length is < 1 or > 120)
            throw new InvalidOperationException("请输入 1–120 个字符的诗集名。");
        var collection = new PoemCollection(existing?.Id ?? Guid.NewGuid(), name);
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = existing is null
            ? "INSERT INTO poem_collections (id, name) VALUES ($id, $name);"
            : "UPDATE poem_collections SET name = $name WHERE id = $id AND name = $previous COLLATE BINARY;";
        command.Parameters.AddWithValue("$id", collection.Id.ToString());
        command.Parameters.AddWithValue("$name", name);
        if (existing is not null)
            command.Parameters.AddWithValue("$previous", existing.Name);
        try
        {
            WorkCommands.RequireMatch(command);
        }
        catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == 2067)
        {
            throw new InvalidOperationException("已有同名诗集。", ex);
        }
        return collection;
    }

    internal void DeleteCollection(PoemCollection collection)
    {
        if (collection.Id == DefaultCollectionId)
            throw new InvalidOperationException("“未归类”诗集不能删除。");
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$id", collection.Id.ToString());
        command.Parameters.AddWithValue("$default", DefaultCollectionId.ToString());
        command.CommandText = """
            UPDATE works SET revision = revision + 1
            WHERE id IN (SELECT work_id FROM poem_entries WHERE collection_id = $id);
            UPDATE poem_entries SET collection_id = $default WHERE collection_id = $id;
            """;
        command.ExecuteNonQuery();

        command.CommandText = "DELETE FROM poem_collections WHERE id = $id AND name = $name COLLATE BINARY;";
        command.Parameters.AddWithValue("$name", collection.Name);
        WorkCommands.RequireMatch(command);
        transaction.Commit();
    }

    internal static string DisplayTitle(string title) => string.IsNullOrWhiteSpace(title) ? "无标题诗作" : title;

    internal static string GenreName(PoemGenre? genre) => genre switch
    {
        PoemGenre.Modern => "现代诗",
        PoemGenre.Classical => "古体诗",
        PoemGenre.Ci => "词",
        PoemGenre.Prose => "散文诗",
        PoemGenre.Free => "自由体",
        _ => "未选体裁"
    };

    private static object DatabaseGenre(PoemGenre? genre) => genre is PoemGenre value ? (int)value : DBNull.Value;

    private static PoemGenre? GetGenre(SqliteDataReader reader, int index) =>
        reader.IsDBNull(index) ? null : (PoemGenre)reader.GetInt32(index);

    private static Poem GetPoem(SqliteDataReader reader) => new(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)),
        reader.GetString(2), reader.GetString(3), reader.GetInt64(4), GetGenre(reader, 5),
        (PoemLayout)reader.GetInt32(6), reader.GetBoolean(7), (WorkBodyFormat)reader.GetInt32(8));
}
