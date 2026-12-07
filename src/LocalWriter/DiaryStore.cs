using System.Globalization;
using Microsoft.Data.Sqlite;

namespace LocalWriter;

internal sealed record DiaryEntry(Guid Id, DateOnly Day, string Title, string Body, long Revision,
    WorkBodyFormat Format = WorkBodyFormat.PlainText)
{
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? "无标题日记" : Title;
    public override string ToString() => DisplayTitle;
}

internal sealed record DayMarks(bool HasDiary, IReadOnlyList<string> Events)
{
    internal static readonly DayMarks Empty = new(false, []);
}

internal sealed class DiaryStore(WritingDatabase database)
{
    internal Func<DateOnly> Today { get; init; } = () => DateOnly.FromDateTime(DateTime.Today);

    internal DiaryDateRange ReadRange()
    {
        using var connection = database.OpenConnection();
        return ReadRange(connection, null);
    }

    private DiaryDateRange ReadRange(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT MIN(local_date) FROM diary_entries;";
        int year = Today().Year;
        int last = Math.Min(9999, year + 5);
        int first = command.ExecuteScalar() is string date
            ? DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture).Year : year;
        return new(new DateOnly(first > last ? year : first, 1, 1), new DateOnly(last, 12, 31), first > last);
    }

    internal IReadOnlyList<DiaryEntry> ReadDay(DateOnly day)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT works.id, title, body, revision, {database.BodyFormatColumn("works")} FROM diary_entries
            JOIN works ON works.id = diary_entries.work_id
            WHERE local_date = $day ORDER BY created_utc DESC, works.id;
            """;
        command.Parameters.AddWithValue("$day", FormatDate(day));
        using var reader = command.ExecuteReader();
        var entries = new List<DiaryEntry>();
        while (reader.Read())
            entries.Add(new DiaryEntry(Guid.Parse(reader.GetString(0)), day, reader.GetString(1),
                reader.GetString(2), reader.GetInt64(3), (WorkBodyFormat)reader.GetInt32(4)));
        return entries;
    }

    internal IReadOnlyDictionary<DateOnly, DayMarks> ReadMarks(DateOnly first, DateOnly last)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT DISTINCT local_date, NULL AS name FROM diary_entries WHERE local_date BETWEEN $first AND $last
            UNION ALL
            SELECT local_date, name FROM date_events WHERE local_date BETWEEN $first AND $last
            ORDER BY local_date, name;
            """;
        command.Parameters.AddWithValue("$first", FormatDate(first));
        command.Parameters.AddWithValue("$last", FormatDate(last));
        using var reader = command.ExecuteReader();
        var rows = new List<(DateOnly Day, string? Event)>();
        while (reader.Read())
            rows.Add((DateOnly.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                reader.IsDBNull(1) ? null : reader.GetString(1)));

        return rows.GroupBy(row => row.Day).ToDictionary(group => group.Key, group =>
            new DayMarks(group.Any(row => row.Event is null), group.Select(row => row.Event).OfType<string>().ToArray()));
    }

    internal DiaryEntry CreateDraft(DateOnly day)
    {
        ValidateDiaryDate(day);
        return new DiaryEntry(Guid.NewGuid(), day, "", "", -1, database.NewBodyFormat("diary"));
    }

    internal DiaryEntry Create(DateOnly day)
    {
        var entry = CreateDraft(day) with { Revision = 0 };
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        Insert(command, entry);
        transaction.Commit();
        return entry;
    }

    private void Insert(SqliteCommand command, DiaryEntry entry)
    {
        ValidateDiaryDate(entry.Day);
        WorkCommands.Create(command, entry.Id, "diary", database.HasBodyFormat ? entry.Format : null);
        command.CommandText = "INSERT INTO diary_entries (work_id, local_date) VALUES ($id, $day);";
        command.Parameters.AddWithValue("$id", entry.Id.ToString());
        command.Parameters.AddWithValue("$day", FormatDate(entry.Day));
        command.ExecuteNonQuery();
        command.Parameters.Clear();
    }

    internal DiaryEntry Save(DiaryEntry entry)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        if (entry.Revision < 0)
            Insert(command, entry);
        // Previously saved dates may be beyond the current boundary after restoring or changing the clock.
        command.CommandText = "SELECT local_date FROM diary_entries WHERE work_id = $id;";
        command.Parameters.AddWithValue("$id", entry.Id.ToString());
        if (!Equals(command.ExecuteScalar(), FormatDate(entry.Day)))
            ValidateDiaryDate(entry.Day);
        command.Parameters.Clear();
        long revision = Math.Max(0, entry.Revision);
        WorkCommands.Update(command, entry.Id, "diary", revision, entry.Title, entry.Body,
            database.HasBodyFormat ? entry.Format : null);

        command.CommandText = "UPDATE diary_entries SET local_date = $day WHERE work_id = $id;";
        command.Parameters.AddWithValue("$id", entry.Id.ToString());
        command.Parameters.AddWithValue("$day", FormatDate(entry.Day));
        WorkCommands.RequireMatch(command);
        transaction.Commit();
        return entry with { Revision = revision + 1 };
    }

    internal void Delete(DiaryEntry entry)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        WorkCommands.Delete(command, entry.Id, "diary", entry.Revision);
    }

    internal void SaveEvent(DateOnly day, string? previous, string name)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        ValidateEventDate(day, ReadRange(connection, transaction));
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = previous is null
            ? "INSERT INTO date_events (local_date, name) VALUES ($day, $name);"
            : "UPDATE date_events SET name = $name WHERE local_date = $day AND name = $previous;";
        command.Parameters.AddWithValue("$day", FormatDate(day));
        command.Parameters.AddWithValue("$name", name);
        if (previous is not null)
            command.Parameters.AddWithValue("$previous", previous);
        WorkCommands.RequireMatch(command);
        transaction.Commit();
    }

    internal (int Added, int Skipped) SaveAnnualEvent(DateOnly day, string name)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        var range = ReadRange(connection, transaction);
        ValidateEventDate(day, range);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO date_events (local_date, name) VALUES ($day, $name)
            ON CONFLICT (local_date, name) DO NOTHING;
            """;
        var date = command.Parameters.AddWithValue("$day", "");
        command.Parameters.AddWithValue("$name", name);
        int added = 0;
        int valid = 0;
        for (int year = range.First.Year; year <= range.Last.Year; year++)
        {
            if (day.Day > DateTime.DaysInMonth(year, day.Month))
                continue;
            valid++;
            date.Value = FormatDate(new DateOnly(year, day.Month, day.Day));
            added += command.ExecuteNonQuery();
        }
        transaction.Commit();
        return (added, valid - added);
    }

    internal void DeleteEvent(DateOnly day, string name)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM date_events WHERE local_date = $day AND name = $name;";
        command.Parameters.AddWithValue("$day", FormatDate(day));
        command.Parameters.AddWithValue("$name", name);
        WorkCommands.RequireMatch(command);
    }

    private static string FormatDate(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private void ValidateDiaryDate(DateOnly day)
    {
        int last = Math.Min(9999, Today().Year + 5);
        if (day.Year > last)
            throw new InvalidOperationException($"日记日期最晚为 {last} 年 12 月 31 日。");
    }

    private static void ValidateEventDate(DateOnly day, DiaryDateRange range)
    {
        if (!range.Contains(day))
            throw new InvalidOperationException($"事件日期须在 {range.First:yyyy-MM-dd} 至 {range.Last:yyyy-MM-dd} 之间。");
    }
}
