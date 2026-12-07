using System.Globalization;
using Microsoft.Data.Sqlite;

namespace LocalWriter;

internal enum NovelColumn { Ai = 1, Personal = 2 }

internal sealed record NovelBook(Guid Id, NovelColumn Column, string Title, DateTimeOffset Created, int ChapterCount)
{
    public string Details => $"{ChapterCount} 章 · {Created.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}";
}

internal sealed record NovelChapterRow(Guid Id, string Title, long Position, int Number)
{
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? "无标题章节" : Title;
    public override string ToString() => $"第 {Number} 章，{DisplayTitle}";
}

internal sealed record NovelChapter(Guid Id, Guid BookId, string Title, string Body, long Revision,
    WorkBodyFormat Format = WorkBodyFormat.PlainText)
{
    internal string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? "无标题章节" : Title;
}

internal sealed class NovelStore(WritingDatabase database)
{
    private const string WorkKind = "chapter";

    internal IReadOnlyList<NovelBook> ReadBooks(NovelColumn column)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT b.id, b.title, b.created_utc, (SELECT COUNT(*) FROM novel_chapters WHERE book_id = b.id)
            FROM novel_books b WHERE b.column_id = $column ORDER BY b.created_utc DESC, b.id ASC;
            """;
        command.Parameters.AddWithValue("$column", (int)column);
        using var reader = command.ExecuteReader();
        var books = new List<NovelBook>();
        while (reader.Read())
        {
            books.Add(new NovelBook(Guid.Parse(reader.GetString(0)), column, reader.GetString(1),
                DateTimeOffset.ParseExact(reader.GetString(2), "O", CultureInfo.InvariantCulture), reader.GetInt32(3)));
        }
        return books;
    }

    internal NovelBook CreateBook(NovelColumn column, string title)
    {
        var book = new NovelBook(Guid.NewGuid(), column, ValidateTitle(title), DateTimeOffset.UtcNow, 0);
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO novel_books (id, column_id, title, created_utc) VALUES ($id, $column, $title, $time);";
        command.Parameters.AddWithValue("$id", book.Id.ToString());
        command.Parameters.AddWithValue("$column", (int)column);
        command.Parameters.AddWithValue("$title", book.Title);
        command.Parameters.AddWithValue("$time", book.Created.ToString("O", CultureInfo.InvariantCulture));
        WorkCommands.RequireMatch(command);
        return book;
    }

    internal NovelBook RenameBook(NovelBook book, string title)
    {
        var renamed = book with { Title = ValidateTitle(title) };
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE novel_books SET title = $title WHERE id = $id AND title = $previous;";
        command.Parameters.AddWithValue("$id", book.Id.ToString());
        command.Parameters.AddWithValue("$previous", book.Title);
        command.Parameters.AddWithValue("$title", renamed.Title);
        WorkCommands.RequireMatch(command);
        return renamed;
    }

    internal IReadOnlyList<NovelChapterRow> ReadChapters(Guid bookId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        return ReadChapters(command, bookId);
    }

    private static List<NovelChapterRow> ReadChapters(SqliteCommand command, Guid bookId)
    {
        command.CommandText = """
            SELECT c.work_id, w.title, c.position FROM novel_chapters c JOIN works w ON w.id = c.work_id
            WHERE c.book_id = $book ORDER BY c.position;
            """;
        command.Parameters.AddWithValue("$book", bookId.ToString());
        var rows = new List<NovelChapterRow>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
                rows.Add(new NovelChapterRow(Guid.Parse(reader.GetString(0)), reader.GetString(1), reader.GetInt64(2), rows.Count + 1));
        }
        command.Parameters.Clear();
        return rows;
    }

    internal NovelChapter ReadChapter(Guid bookId, Guid id)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT w.title, w.body, w.revision, {database.BodyFormatColumn("w")} FROM novel_chapters c JOIN works w ON w.id = c.work_id
            WHERE c.book_id = $book AND c.work_id = $id;
            """;
        command.Parameters.AddWithValue("$book", bookId.ToString());
        command.Parameters.AddWithValue("$id", id.ToString());
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            throw new InvalidOperationException("章节已被删除。");
        return new NovelChapter(id, bookId, reader.GetString(0), reader.GetString(1), reader.GetInt64(2),
            (WorkBodyFormat)reader.GetInt32(3));
    }

    internal NovelChapter CreateDraft(Guid bookId) =>
        new(Guid.NewGuid(), bookId, "", "", -1, database.NewBodyFormat(WorkKind));

    internal NovelChapter CreateChapter(Guid bookId)
    {
        var chapter = CreateDraft(bookId) with { Revision = 0 };
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        Insert(command, chapter);
        transaction.Commit();
        return chapter;
    }

    private void Insert(SqliteCommand command, NovelChapter chapter)
    {
        WorkCommands.Create(command, chapter.Id, WorkKind, database.HasBodyFormat ? chapter.Format : null);
        command.CommandText = """
            INSERT INTO novel_chapters (work_id, book_id, position)
            SELECT $id, $book, COALESCE(MAX(position), 0) + 1 FROM novel_chapters WHERE book_id = $book;
            """;
        command.Parameters.AddWithValue("$id", chapter.Id.ToString());
        command.Parameters.AddWithValue("$book", chapter.BookId.ToString());
        WorkCommands.RequireMatch(command);
        command.Parameters.Clear();
    }

    internal NovelChapter Save(NovelChapter chapter)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        if (chapter.Revision < 0)
            Insert(command, chapter);
        long revision = Math.Max(0, chapter.Revision);
        WorkCommands.Update(command, chapter.Id, WorkKind, revision, chapter.Title, chapter.Body,
            database.HasBodyFormat ? chapter.Format : null);
        transaction.Commit();
        return chapter with { Revision = revision + 1 };
    }

    internal void DeleteChapter(NovelChapter chapter)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        WorkCommands.Delete(command, chapter.Id, WorkKind, chapter.Revision);
    }

    internal void MoveChapter(Guid bookId, Guid id, Guid neighborId, int step)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        var rows = ReadChapters(command, bookId);
        int index = rows.FindIndex(row => row.Id == id);
        int target = index + step;
        if (step is not (-1 or 1) || index < 0 || target < 0 || target >= rows.Count || rows[target].Id != neighborId)
            throw new InvalidOperationException("章节目录已变化，请刷新后再调序。");

        command.CommandText = "UPDATE novel_chapters SET position = $position WHERE book_id = $book AND work_id = $id;";
        command.Parameters.AddWithValue("$book", bookId.ToString());
        var idParameter = command.Parameters.Add("$id", SqliteType.Text);
        var position = command.Parameters.Add("$position", SqliteType.Integer);
        // Move one row out of the way before swapping the two unique positions.
        SetPosition(id, checked(rows[^1].Position + 1));
        SetPosition(neighborId, rows[index].Position);
        SetPosition(id, rows[target].Position);
        transaction.Commit();

        void SetPosition(Guid chapter, long value)
        {
            idParameter.Value = chapter.ToString();
            position.Value = value;
            WorkCommands.RequireMatch(command);
        }
    }

    internal void DeleteBook(NovelBook book, int confirmedCount)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$book", book.Id.ToString());
        command.CommandText = """
            DELETE FROM works WHERE kind = 'chapter' AND id IN (SELECT work_id FROM novel_chapters WHERE book_id = $book);
            """;
        if (command.ExecuteNonQuery() != confirmedCount)
            throw new InvalidOperationException("章节数已变化，请重新核对后确认删除。");

        command.CommandText = "DELETE FROM novel_books WHERE id = $book AND title = $title;";
        command.Parameters.AddWithValue("$title", book.Title);
        WorkCommands.RequireMatch(command);
        transaction.Commit();
    }

    private static string ValidateTitle(string title)
    {
        title = title.Trim();
        if (title.Length is < 1 or > 120)
            throw new InvalidOperationException("请输入 1–120 个字符的书名。");
        return title;
    }
}
