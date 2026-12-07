using System.IO;
using Microsoft.Data.Sqlite;

namespace LocalWriter;

internal sealed class WritingDatabase
{
    internal const int ApplicationId = 0x4C575254; // LWRT
    internal const int SchemaVersion = 10;
    internal const int ThemeVersion = 9;
    internal const int NumericBlogPriorityVersion = 10;
    private const int BodyFormatVersion = 8;
    private readonly string _path;
    private readonly string _connectionString;
    private int _initializedVersion = SchemaVersion;

    internal WritingDatabase(string path)
    {
        _path = Path.GetFullPath(path);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _path,
            ForeignKeys = true,
            DefaultTimeout = 3,
            Pooling = false
        }.ToString();
    }

    internal void Initialize(int targetVersion = SchemaVersion)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        using var connection = OpenConnection();
        InitializeConnection(connection, targetVersion);
        _initializedVersion = targetVersion;
    }

    internal string DatabasePath => _path;
    internal bool HasBodyFormat => _initializedVersion >= BodyFormatVersion;
    internal bool HasThemes => _initializedVersion >= ThemeVersion;
    internal bool MarkdownEnabled(string kind) => ReadSetting($"editor_markdown_{kind}") != "0";

    internal void SetMarkdownEnabled(string kind, bool enabled) =>
        WriteSetting($"editor_markdown_{kind}", enabled ? "1" : "0");

    internal SavePreference ReadSavePreference() =>
        ReadSetting("editor_autosave")?.Split(':') is [var mode, var seconds] &&
            mode is "0" or "1" && SavePreference.TryInterval(seconds, out int interval)
            ? new(mode == "1", interval) : SavePreference.Default;

    internal void WriteSavePreference(SavePreference value)
    {
        if (value.Seconds is < 1 or > 300)
            throw new ArgumentOutOfRangeException(nameof(value));
        WriteSetting("editor_autosave", FormattableString.Invariant($"{(value.Automatic ? 1 : 0)}:{value.Seconds}"));
    }

    internal static IReadOnlyList<int> TextSizes { get; } = [85, 100, 115, 130, 150];

    internal int ReadTextSize() => int.TryParse(ReadSetting("editor_text_percent"), out int size) && TextSizes.Contains(size) ? size : 100;

    internal void WriteTextSize(int size)
    {
        if (!TextSizes.Contains(size))
            throw new ArgumentOutOfRangeException(nameof(size));
        WriteSetting("editor_text_percent", FormattableString.Invariant($"{size}"));
    }

    internal string? ReadExportDirectory() =>
        ReadSetting("export_default_directory") is { Length: > 0 } value ? value : null;

    internal string? ReadStartPage()
    {
        string? board = ReadSetting("startup_board");
        return board is "diary" or "blog" or "chapter" or "poem" ? board : null;
    }

    internal WorkBodyFormat NewBodyFormat(string kind) =>
        HasBodyFormat && MarkdownEnabled(kind) ? WorkBodyFormat.Markdown : WorkBodyFormat.PlainText;
    internal string BodyFormatColumn(string table) => HasBodyFormat ? table + ".body_format" : "0";

    internal static void InitializeConnection(SqliteConnection connection, int targetVersion)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(targetVersion, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(targetVersion, SchemaVersion);
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;

        command.CommandText = "PRAGMA application_id;";
        var applicationId = (long)command.ExecuteScalar()!;
        command.CommandText = "PRAGMA user_version;";
        var version = (long)command.ExecuteScalar()!;

        if (applicationId == 0 && version == 0)
        {
            command.CommandText = "SELECT EXISTS(SELECT 1 FROM sqlite_schema);";
            if ((long)command.ExecuteScalar()! != 0)
                throw new InvalidDataException("此文件未标记为本地写作数据库。");

            command.CommandText = "PRAGMA encoding = 'UTF-8';";
            command.ExecuteNonQuery();
        }
        else if (applicationId != ApplicationId || version < 1)
        {
            throw new InvalidDataException("此文件的本地写作数据库标识或版本无效。");
        }

        if (version > targetVersion)
            throw new InvalidDataException($"数据库版本为 {version}，请使用支持该版本的本地写作。");

        command.CommandText = "PRAGMA encoding;";
        if ((string)command.ExecuteScalar()! != "UTF-8")
            throw new InvalidDataException("数据库编码应为 UTF-8。");

        // Keep each migration and its version update in this same transaction.
        if (version == 0)
        {
            command.CommandText = $"""
                CREATE TABLE settings (
                    name TEXT PRIMARY KEY NOT NULL,
                    value TEXT NOT NULL
                );
                INSERT INTO settings (name, value) VALUES ('theme', 'light');
                PRAGMA application_id = {ApplicationId};
                PRAGMA user_version = 1;
                """;
            command.ExecuteNonQuery();
        }

        if (version < 2 && targetVersion >= 2)
        {
            command.CommandText = """
                CREATE TABLE works (
                    id TEXT PRIMARY KEY NOT NULL,
                    kind TEXT NOT NULL,
                    title TEXT NOT NULL,
                    body TEXT NOT NULL,
                    created_utc TEXT NOT NULL,
                    modified_utc TEXT NOT NULL,
                    revision INTEGER NOT NULL DEFAULT 0
                );
                CREATE TABLE diary_entries (
                    work_id TEXT PRIMARY KEY NOT NULL REFERENCES works(id) ON DELETE CASCADE,
                    local_date TEXT NOT NULL
                );
                CREATE INDEX diary_entries_by_date ON diary_entries(local_date);
                CREATE TABLE date_events (
                    local_date TEXT NOT NULL,
                    name TEXT NOT NULL CHECK(length(trim(name)) > 0),
                    PRIMARY KEY (local_date, name)
                );
                PRAGMA user_version = 2;
                """;
            command.ExecuteNonQuery();
        }

        if (version < 3 && targetVersion >= 3)
        {
            command.CommandText = """
                CREATE TABLE blog_categories (
                    id TEXT PRIMARY KEY NOT NULL,
                    name TEXT NOT NULL COLLATE NOCASE UNIQUE CHECK(length(trim(name)) BETWEEN 1 AND 120)
                );
                CREATE TABLE blog_entries (
                    work_id TEXT PRIMARY KEY NOT NULL REFERENCES works(id) ON DELETE CASCADE,
                    priority INTEGER NOT NULL DEFAULT 2 CHECK(priority IN (1, 2, 3)),
                    category_id TEXT REFERENCES blog_categories(id) ON DELETE SET NULL
                );
                CREATE INDEX blog_entries_by_category ON blog_entries(category_id, priority);
                PRAGMA user_version = 3;
                """;
            command.ExecuteNonQuery();
        }

        if (version < 4 && targetVersion >= 4)
        {
            command.CommandText = """
                CREATE TABLE novel_books (
                    id TEXT PRIMARY KEY NOT NULL,
                    column_id INTEGER NOT NULL CHECK(column_id IN (1, 2)),
                    title TEXT NOT NULL CHECK(length(trim(title)) BETWEEN 1 AND 120),
                    created_utc TEXT NOT NULL
                );
                CREATE INDEX novel_books_by_column ON novel_books(column_id, created_utc DESC);
                CREATE TABLE novel_chapters (
                    work_id TEXT PRIMARY KEY NOT NULL REFERENCES works(id) ON DELETE CASCADE,
                    book_id TEXT NOT NULL REFERENCES novel_books(id) ON DELETE CASCADE,
                    position INTEGER NOT NULL CHECK(position > 0),
                    UNIQUE (book_id, position)
                );
                PRAGMA user_version = 4;
                """;
            command.ExecuteNonQuery();
        }

        if (version < 5 && targetVersion >= 5)
        {
            command.CommandText = $"""
                CREATE TABLE poem_collections (
                    id TEXT PRIMARY KEY NOT NULL,
                    name TEXT NOT NULL COLLATE NOCASE UNIQUE CHECK(length(trim(name)) BETWEEN 1 AND 120)
                );
                INSERT INTO poem_collections (id, name) VALUES ('{PoetryStore.DefaultCollectionId}', '未归类');
                CREATE TABLE poem_entries (
                    work_id TEXT PRIMARY KEY NOT NULL REFERENCES works(id) ON DELETE CASCADE,
                    collection_id TEXT NOT NULL REFERENCES poem_collections(id),
                    genre INTEGER CHECK(genre BETWEEN 1 AND 5),
                    layout INTEGER NOT NULL DEFAULT 0 CHECK(layout IN (0, 1)),
                    is_favorite INTEGER NOT NULL DEFAULT 0 CHECK(is_favorite IN (0, 1))
                );
                CREATE INDEX poem_entries_by_collection ON poem_entries(collection_id, genre);
                CREATE INDEX poem_entries_favorites ON poem_entries(genre) WHERE is_favorite = 1;
                PRAGMA user_version = 5;
                """;
            command.ExecuteNonQuery();
        }

        if (version < 6 && targetVersion >= 6)
        {
            command.CommandText = """
                CREATE TABLE tags (
                    name TEXT PRIMARY KEY NOT NULL CHECK(length(trim(name)) > 0)
                );
                CREATE TABLE work_tags (
                    work_id TEXT NOT NULL REFERENCES works(id) ON DELETE CASCADE,
                    tag_name TEXT NOT NULL REFERENCES tags(name),
                    PRIMARY KEY (work_id, tag_name)
                );
                CREATE INDEX works_by_modified ON works(modified_utc DESC, id);
                PRAGMA user_version = 6;
                """;
            command.ExecuteNonQuery();
        }

        if (version < 7 && targetVersion >= 7)
        {
            // Earlier executables do not participate in the restore lock.
            command.CommandText = "PRAGMA user_version = 7;";
            command.ExecuteNonQuery();
        }

        if (version < BodyFormatVersion && targetVersion >= BodyFormatVersion)
        {
            command.CommandText = """
                ALTER TABLE works ADD COLUMN body_format INTEGER NOT NULL DEFAULT 0 CHECK(body_format IN (0, 1));
                PRAGMA user_version = 8;
                """;
            command.ExecuteNonQuery();
        }

        if (version < ThemeVersion && targetVersion >= ThemeVersion)
        {
            command.CommandText = """
                CREATE TABLE custom_themes (
                    id TEXT NOT NULL PRIMARY KEY,
                    configuration TEXT NOT NULL CHECK(length(configuration) <= 65536),
                    image BLOB CHECK(image IS NULL OR length(image) <= 20971520)
                );
                UPDATE settings SET value = 'light' WHERE name = 'theme' AND value NOT IN ('light', 'dark');
                INSERT INTO settings (name, value) VALUES ('themes_generation', '0')
                    ON CONFLICT (name) DO NOTHING;
                PRAGMA user_version = 9;
                """;
            command.ExecuteNonQuery();
        }

        if (version < NumericBlogPriorityVersion && targetVersion >= NumericBlogPriorityVersion)
        {
            command.CommandText = $"""
                CREATE TABLE blog_entries_v10 (
                    work_id TEXT PRIMARY KEY NOT NULL REFERENCES works(id) ON DELETE CASCADE,
                    priority INTEGER NOT NULL DEFAULT {BlogStore.DefaultPriority}
                        CHECK(typeof(priority) = 'integer' AND priority BETWEEN 0 AND 255),
                    category_id TEXT REFERENCES blog_categories(id) ON DELETE SET NULL
                );
                INSERT INTO blog_entries_v10 (work_id, priority, category_id)
                SELECT work_id, CASE priority WHEN 3 THEN 0 WHEN 2 THEN 128 WHEN 1 THEN 255 END, category_id
                FROM blog_entries;
                DROP TABLE blog_entries;
                ALTER TABLE blog_entries_v10 RENAME TO blog_entries;
                CREATE INDEX blog_entries_by_category ON blog_entries(category_id, priority);
                PRAGMA user_version = 10;
                """;
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    internal string? ReadSetting(string name)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM settings WHERE name = $name;";
        command.Parameters.AddWithValue("$name", name);
        return (string?)command.ExecuteScalar();
    }

    internal void WriteSetting(string name, string value)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO settings (name, value) VALUES ($name, $value)
            ON CONFLICT (name) DO UPDATE SET value = excluded.value;
            """;
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    internal SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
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
}
