using Microsoft.Data.Sqlite;

namespace LocalWriter;

internal sealed record WorkAddress(Guid Id, string Kind, string? Date, Guid? BookId, NovelColumn? Column, string? BookName)
{
    internal static string BoardName(string? kind) => kind switch
    {
        "diary" => "日记",
        "blog" => "博客",
        "chapter" => "小说",
        "poem" => "诗歌",
        _ => "全部板块"
    };

    public string Context => Kind == "chapter"
        ? $"小说 · {(Column == NovelColumn.Ai ? "AI 创作" : "本人创作")} · {BookName}"
        : Date is not null ? $"{BoardName(Kind)} · {Date}" : BoardName(Kind);
}

internal sealed record ExportWork(WorkAddress Address, string Title, string Body, string Created, string Modified,
    string? Category, int? Priority, long? ChapterNumber, Guid? CollectionId, string? Collection,
    PoemGenre? Genre, PoemLayout? Layout, bool? Favorite, IReadOnlyList<string> Tags);

internal sealed class LibraryStore(WritingDatabase database)
{
    internal static bool SupportsTags(string? kind) => kind is "blog" or "poem";

    private const string LocationColumns = "w.id, w.kind, d.local_date, b.id, b.column_id, b.title";
    private const string Locations = """
        FROM works w
        LEFT JOIN diary_entries d ON d.work_id = w.id
        LEFT JOIN novel_chapters c ON c.work_id = w.id
        LEFT JOIN novel_books b ON b.id = c.book_id
        """;

    internal string[] ReadTags(Guid workId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT tag_name FROM work_tags WHERE work_id = $id ORDER BY tag_name;";
        command.Parameters.AddWithValue("$id", workId.ToString());
        using var reader = command.ExecuteReader();
        var tags = new List<string>();
        while (reader.Read())
            tags.Add(reader.GetString(0));
        return tags.Order(StringComparer.Ordinal).ToArray();
    }

    internal void WriteTags(Guid workId, IEnumerable<string> names)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        WriteTags(transaction, workId, names);
        transaction.Commit();
    }

    internal static string[] NormalizeTags(IEnumerable<string> names) => names.Select(name => name.Trim())
        .Where(name => name.Length != 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    internal static void WriteTags(SqliteTransaction transaction, Guid workId, IEnumerable<string> names)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$id", workId.ToString());
        command.CommandText = "SELECT kind FROM works WHERE id = $id;";
        if (!SupportsTags(command.ExecuteScalar() as string))
            throw new InvalidOperationException("只有已保存的博客与诗歌可以写入作品标签。");

        command.CommandText = "DELETE FROM work_tags WHERE work_id = $id;";
        command.ExecuteNonQuery();
        command.CommandText = """
            INSERT INTO tags (name) VALUES ($tag) ON CONFLICT(name) DO NOTHING;
            INSERT INTO work_tags (work_id, tag_name) VALUES ($id, $tag);
            """;
        var tagParameter = command.Parameters.Add("$tag", SqliteType.Text);
        foreach (string tag in NormalizeTags(names))
        {
            tagParameter.Value = tag;
            command.ExecuteNonQuery();
        }
    }

    internal string[] AvailableTags(string kind)
    {
        if (!SupportsTags(kind))
            return [];
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT DISTINCT t.tag_name FROM work_tags t JOIN works w ON w.id = t.work_id
            WHERE w.kind = $kind ORDER BY t.tag_name;
            """;
        command.Parameters.AddWithValue("$kind", kind);
        using var reader = command.ExecuteReader();
        var tags = new List<string>();
        while (reader.Read())
            tags.Add(reader.GetString(0));
        return tags.ToArray();
    }

    internal IReadOnlyList<SearchResult> Search(string? kind, string term, CancellationToken cancellation)
    {
        var results = new List<(SearchResult Result, int Rank)>();
        if (term.Length == 0)
            return [];
        cancellation.ThrowIfCancellationRequested();
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        var labels = new Dictionary<Guid, List<string>>();
        if (kind is null || SupportsTags(kind))
        {
            command.CommandText = """
                SELECT t.work_id, t.tag_name FROM work_tags t JOIN works w ON w.id = t.work_id
                WHERE w.kind IN ('blog','poem') AND ($scope IS NULL OR w.kind = $scope)
                ORDER BY t.work_id, t.tag_name;
                """;
            command.Parameters.AddWithValue("$scope", (object?)kind ?? DBNull.Value);
            using var tags = command.ExecuteReader();
            while (tags.Read())
            {
                cancellation.ThrowIfCancellationRequested();
                var id = Guid.Parse(tags.GetString(0));
                if (!labels.TryGetValue(id, out var list))
                    labels[id] = list = [];
                list.Add(tags.GetString(1));
            }
            command.Parameters.Clear();
        }
        command.CommandText = $"SELECT {LocationColumns}, w.title, w.body\n{Locations}\n" +
            (kind is null ? "" : "WHERE w.kind = $kind ") + "ORDER BY w.modified_utc DESC, w.id;";
        if (kind is not null)
            command.Parameters.AddWithValue("$kind", kind);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            cancellation.ThrowIfCancellationRequested();
            string title = reader.GetString(6);
            string body = reader.GetString(7);
            int bodyMatch = LiteralSearch.First(body, term);
            int titleMatch = LiteralSearch.First(title, term);
            var address = Address(reader);
            labels.TryGetValue(address.Id, out var tags);
            bool tagMatch = tags?.Any(tag => LiteralSearch.First(tag, term) >= 0) == true;
            int rank = title == term ? 0 : titleMatch == 0 ? 1 : titleMatch > 0 ? 2 : tagMatch ? 3 : bodyMatch >= 0 ? 4 : -1;
            if (rank >= 0)
                results.Add((new SearchResult(address, title, LiteralSearch.Excerpt(body, term, bodyMatch), term)
                {
                    Tags = tags?.ToArray() ?? [],
                    OnlyTag = tagMatch && titleMatch < 0 && bodyMatch < 0
                }, rank));
        }
        cancellation.ThrowIfCancellationRequested();
        return results.OrderBy(item => item.Rank).Select(item => item.Result).ToArray();
    }

    internal ExportWork ReadExport(Guid id)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        var item = ReadExports(transaction, id).SingleOrDefault();
        return item ?? throw new InvalidOperationException("作品已删除或尚未保存。");
    }

    internal SqliteConnection OpenConnection() => database.OpenConnection();

    internal IEnumerable<ExportWork> ReadExports(SqliteTransaction transaction, Guid? id = null)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        var tags = new Dictionary<Guid, List<string>>();
        command.CommandText = "SELECT work_id, tag_name FROM work_tags" +
            (id is null ? "" : " WHERE work_id = $id") + " ORDER BY work_id, tag_name;";
        if (id is not null)
            command.Parameters.AddWithValue("$id", id.Value.ToString());
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                Guid key = Guid.Parse(reader.GetString(0));
                if (!tags.TryGetValue(key, out var values))
                    tags[key] = values = [];
                values.Add(reader.GetString(1));
            }
        }
        command.CommandText = $"""
            SELECT {LocationColumns}, w.title, w.body, w.created_utc, w.modified_utc, bc.name, be.priority,
                chapter_order.number, p.collection_id, pc.name, p.genre, p.layout, p.is_favorite
            {Locations}
            LEFT JOIN blog_entries be ON be.work_id = w.id
            LEFT JOIN blog_categories bc ON bc.id = be.category_id
            LEFT JOIN poem_entries p ON p.work_id = w.id
            LEFT JOIN poem_collections pc ON pc.id = p.collection_id
            LEFT JOIN (
                SELECT work_id, row_number() OVER (PARTITION BY book_id ORDER BY position) AS number FROM novel_chapters
            ) chapter_order ON chapter_order.work_id = w.id
            """ + (id is null ? "" : "\nWHERE w.id = $id") + "\nORDER BY w.kind, w.id;";
        using var works = command.ExecuteReader();
        while (works.Read())
        {
            var address = Address(works);
            yield return new ExportWork(address, works.GetString(6), works.GetString(7), works.GetString(8), works.GetString(9),
                Text(works, 10), works.IsDBNull(11) ? null : works.GetInt32(11), works.IsDBNull(12) ? null : works.GetInt64(12),
                Identifier(works, 13), Text(works, 14), works.IsDBNull(15) ? null : (PoemGenre)works.GetInt32(15),
                works.IsDBNull(16) ? null : (PoemLayout)works.GetInt32(16), works.IsDBNull(17) ? null : works.GetBoolean(17),
                tags.TryGetValue(address.Id, out var values) ? values : Array.Empty<string>());
        }
    }

    internal static IEnumerable<(string Date, string Name)> ReadEvents(SqliteTransaction transaction)
    {
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT local_date, name FROM date_events ORDER BY local_date, name;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            yield return (reader.GetString(0), reader.GetString(1));
    }

    private static WorkAddress Address(SqliteDataReader reader) =>
        new(Guid.Parse(reader.GetString(0)), reader.GetString(1), Text(reader, 2), Identifier(reader, 3),
            reader.IsDBNull(4) ? null : (NovelColumn)reader.GetInt32(4), Text(reader, 5));

    private static string? Text(SqliteDataReader reader, int index) => reader.IsDBNull(index) ? null : reader.GetString(index);
    private static Guid? Identifier(SqliteDataReader reader, int index) => reader.IsDBNull(index) ? null : Guid.Parse(reader.GetString(index));
}
