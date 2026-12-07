using System.Globalization;
using Microsoft.Data.Sqlite;

namespace LocalWriter;

internal enum WorkBodyFormat { PlainText = 0, Markdown = 1 }

internal static class WorkCommands
{
    internal static void Create(SqliteCommand command, Guid id, string kind, WorkBodyFormat? format)
    {
        command.CommandText = format is null
            ? """
                INSERT INTO works (id, kind, title, body, created_utc, modified_utc)
                VALUES ($id, $kind, '', '', $now, $now);
                """
            : """
                INSERT INTO works (id, kind, title, body, created_utc, modified_utc, body_format)
                VALUES ($id, $kind, '', '', $now, $now, $format);
                """;
        if (format is WorkBodyFormat value)
            command.Parameters.AddWithValue("$format", (int)value);
        command.Parameters.AddWithValue("$id", id.ToString());
        command.Parameters.AddWithValue("$kind", kind);
        command.Parameters.AddWithValue("$now", Timestamp());
        command.ExecuteNonQuery();
        command.Parameters.Clear();
    }

    internal static void Update(SqliteCommand command, Guid id, string kind, long revision, string title, string body,
        WorkBodyFormat? format)
    {
        string formatAssignment = format is null ? "" : ", body_format = $format";
        command.CommandText = $"""
            UPDATE works SET title = $title, body = $body, modified_utc = $now, revision = revision + 1{formatAssignment}
            WHERE id = $id AND kind = $kind AND revision = $revision;
            """;
        if (format is WorkBodyFormat value)
            command.Parameters.AddWithValue("$format", (int)value);
        command.Parameters.AddWithValue("$id", id.ToString());
        command.Parameters.AddWithValue("$kind", kind);
        command.Parameters.AddWithValue("$revision", revision);
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$body", body);
        command.Parameters.AddWithValue("$now", Timestamp());
        RequireMatch(command);
        command.Parameters.Clear();
    }

    internal static void Delete(SqliteCommand command, Guid id, string kind, long revision)
    {
        command.CommandText = "DELETE FROM works WHERE id = $id AND kind = $kind AND revision = $revision;";
        command.Parameters.AddWithValue("$id", id.ToString());
        command.Parameters.AddWithValue("$kind", kind);
        command.Parameters.AddWithValue("$revision", revision);
        RequireMatch(command);
    }

    internal static void RequireMatch(SqliteCommand command)
    {
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("这条记录已在其他窗口中修改或删除。");
    }

    private static string Timestamp() => DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
}
