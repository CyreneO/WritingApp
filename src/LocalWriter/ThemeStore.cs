using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;

namespace LocalWriter;

internal sealed record ThemeCatalog(IReadOnlyList<WritingTheme> Themes, IReadOnlyList<string> Errors);

internal sealed class ThemeStore(WritingDatabase database)
{
    internal const string CyrenePreset = "preset:cyrene";
    private const string GenerationFile = ".snapshot";
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly IReadOnlyDictionary<string, WritingTheme> Presets = new Dictionary<string, WritingTheme>
    {
        ["light"] = LoadPreset("light", "light"),
        ["dark"] = LoadPreset("dark", "dark"),
        [CyrenePreset] = LoadPreset(CyrenePreset, "Cyrene.cyrene")
    };
    private readonly string _folder = Path.Combine(Path.GetDirectoryName(database.DatabasePath)!, "themes");
    internal string DirectoryPath => _folder;
    private string Previous => Path.Combine(Path.GetDirectoryName(_folder)!, ".localwriter-themes-previous");

    internal WritingTheme Current()
    {
        string id = database.ReadSetting("theme") ?? "light";
        return GetPreset(id) ?? ReadCommitted().SingleOrDefault(theme => theme.Id == id) ?? Presets["light"];
    }

    internal WritingTheme VisibleCurrent()
    {
        var theme = Current();
        if (theme.Configuration.Image is { } image && !File.Exists(Path.Combine(_folder, image)))
            return theme with { ImageBytes = null, Warning = "找不到受管理的背景图片，当前使用背景色。" };
        return theme;
    }

    internal ThemeCatalog Refresh()
    {
        var catalog = Scan();
        if (catalog.Errors.Count > 0)
            return catalog;
        try
        {
            Synchronize(catalog, Current().SelectionId);
            return catalog;
        }
        catch (Exception ex) when (DatabaseBackups.IsDataError(ex))
        {
            return catalog with { Errors = [ex.Message] };
        }
    }

    internal WritingTheme Select(WritingTheme theme)
    {
        if (theme.IsPreset)
        {
            database.WriteSetting("theme", theme.SelectionId);
            return theme;
        }
        var catalog = Scan();
        Synchronize(catalog, theme.Id);
        return Current();
    }

    internal WritingTheme Save(WritingTheme theme)
    {
        ValidateCustom(theme);
        var catalog = Scan(theme.Id);
        if (catalog.Errors.Count > 0)
            throw new InvalidDataException(string.Join("\n", catalog.Errors));
        var all = catalog.Themes.Where(item => !item.IsPreset && item.Id != theme.Id).Append(theme).ToArray();
        Commit(all, theme.Id, writeFiles: true);
        return theme;
    }

    internal void SyncBeforeSnapshot()
    {
        if (database.HasThemes)
            Synchronize(Scan(), Current().SelectionId);
    }

    internal void EnsureFiles()
    {
        if (!database.HasThemes)
            return;
        string generation = database.ReadSetting("themes_generation") ?? "0";
        if (ReadGeneration(_folder) == generation)
        {
            DeleteManagedTree(Previous);
            return;
        }
        if (ReadGeneration(Previous) == generation)
        {
            string displaced = _folder + ".displaced-" + Guid.NewGuid().ToString("N");
            if (Directory.Exists(_folder))
                Directory.Move(_folder, displaced);
            try { Directory.Move(Previous, _folder); }
            catch
            {
                if (Directory.Exists(displaced))
                    Directory.Move(displaced, _folder);
                throw;
            }
            DeleteManagedTree(displaced);
            return;
        }
        using var swap = StageFiles(ReadCommitted(), generation, preserveExtras: false);
        swap.Commit();
    }

    private ThemeCatalog Scan(string? skipId = null)
    {
        var result = Presets.Values.ToList();
        var errors = new List<string>();
        if (!database.HasThemes || !Directory.Exists(_folder))
            return new(result, errors);
        try
        {
            RequireOrdinaryDirectory(_folder);
            foreach (string file in Directory.EnumerateFiles(_folder, "*.json").Order(StringComparer.OrdinalIgnoreCase))
            {
                if (skipId is not null && Path.GetFileName(file) == skipId + ".json")
                    continue;
                try
                {
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0 || new FileInfo(file).Length > 65536)
                        throw new InvalidDataException("主题 JSON 需是本机文件且不超过 64 KiB。");
                    var config = ThemeConfiguration.Read(Utf8.GetString(File.ReadAllBytes(file)).TrimStart('\uFEFF'));
                    if (!StringComparer.Ordinal.Equals(Path.GetFileName(file), config.Id + ".json"))
                        throw new InvalidDataException($"字段 id 需要与文件名 {Path.GetFileNameWithoutExtension(file)} 一致。");
                    if (result.Any(theme => theme.SelectionId == config.Id))
                        throw new InvalidDataException($"字段 id {config.Id} 已被使用。");
                    byte[]? bytes = null;
                    string? warning = null;
                    if (config.Image is { } image)
                    {
                        try
                        {
                            bytes = ThemeImage.ReadFile(Path.Combine(_folder, image));
                            ThemeImage.Decode(bytes, image);
                        }
                        catch (Exception ex) when (DatabaseBackups.IsDataError(ex))
                        {
                            bytes = null;
                            warning = $"字段 image 无法加载，预览使用背景色。{ex.Message}";
                            errors.Add($"{Path.GetFileName(file)}：{warning}");
                        }
                    }
                    result.Add(new(config, bytes, warning));
                }
                catch (Exception ex) when (DatabaseBackups.IsDataError(ex) || ex is DecoderFallbackException)
                {
                    errors.Add($"{Path.GetFileName(file)}：{ex.Message}");
                }
            }
        }
        catch (Exception ex) when (DatabaseBackups.IsDataError(ex))
        {
            errors.Add(ex.Message);
        }
        return new(result, errors);
    }

    private void Synchronize(ThemeCatalog catalog, string selectedId)
    {
        if (catalog.Errors.Count > 0)
            throw new InvalidDataException($"主题文件需要修正后再继续。\n{string.Join("\n", catalog.Errors)}");
        if (catalog.Themes.All(theme => theme.SelectionId != selectedId))
            throw new InvalidDataException($"找不到当前主题 {selectedId} 的 JSON。请恢复文件或选用预设。");
        if (!database.HasThemes)
            return;
        var custom = catalog.Themes.Where(theme => !theme.IsPreset).OrderBy(theme => theme.Id, StringComparer.Ordinal).ToArray();
        var committed = ReadCommitted();
        if (custom.Length == committed.Length && custom.Zip(committed).All(pair => Same(pair.First, pair.Second)))
        {
            if (database.ReadSetting("theme") != selectedId)
                database.WriteSetting("theme", selectedId);
            return;
        }
        Commit(custom, selectedId, writeFiles: false);
    }

    private static bool Same(WritingTheme a, WritingTheme b) => a.Configuration == b.Configuration &&
        (a.ImageBytes is null ? b.ImageBytes is null : a.ImageBytes.AsSpan().SequenceEqual(b.ImageBytes));

    private void Commit(WritingTheme[] custom, string active, bool writeFiles)
    {
        string generation = Guid.NewGuid().ToString("N");
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM custom_themes;";
        command.ExecuteNonQuery();
        command.CommandText = "INSERT INTO custom_themes (id, configuration, image) VALUES ($id, $json, $image);";
        var id = command.Parameters.Add("$id", SqliteType.Text);
        var json = command.Parameters.Add("$json", SqliteType.Text);
        var bytes = command.Parameters.Add("$image", SqliteType.Blob);
        foreach (var theme in custom)
        {
            id.Value = theme.Id;
            json.Value = theme.Configuration.ToJson();
            bytes.Value = (object?)theme.ImageBytes ?? DBNull.Value;
            command.ExecuteNonQuery();
        }
        command.Parameters.Clear();
        command.CommandText = """
            UPDATE settings SET value = $active WHERE name = 'theme';
            UPDATE settings SET value = $generation WHERE name = 'themes_generation';
            """;
        command.Parameters.AddWithValue("$active", active);
        command.Parameters.AddWithValue("$generation", generation);
        command.ExecuteNonQuery();
        // Keep the previous tree until the database transaction commits. Startup checks both generations.
        using var swap = StageFiles(custom, generation, preserveExtras: true, keepManualBytes: !writeFiles);
        transaction.Commit();
        swap.Commit();
    }

    private WritingTheme[] ReadCommitted()
    {
        if (!database.HasThemes)
            return [];
        using var connection = database.OpenConnection();
        return ReadRows(connection);
    }

    internal static string ValidateSnapshot(SqliteConnection connection, string? activeId)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM settings WHERE name = 'themes_generation';";
        if (command.ExecuteScalar() is not string generation || generation != "0" && !Guid.TryParseExact(generation, "N", out _))
            throw new InvalidDataException("主题文件版本标记缺失或无效。");
        if (GetPreset(activeId) is { } preset)
        {
            ReadRows(connection);
            return preset.Name;
        }
        return ReadRows(connection).SingleOrDefault(theme => theme.Id == activeId)?.Name
            ?? throw new InvalidDataException($"备份引用了未知的活动主题 {activeId}。");
    }

    private static WritingTheme[] ReadRows(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, configuration, image FROM custom_themes ORDER BY id;";
        using var rows = command.ExecuteReader();
        var result = new List<WritingTheme>();
        var images = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        while (rows.Read())
        {
            var theme = new WritingTheme(ThemeConfiguration.Read(rows.GetString(1)),
                rows.IsDBNull(2) ? null : (byte[])rows.GetValue(2));
            if (rows.GetString(0) != theme.Id)
                throw new InvalidDataException($"主题记录 {rows.GetString(0)} 的字段 id 与配置不一致。");
            ValidateCustom(theme);
            if (theme.Configuration.Image is { } file && theme.ImageBytes is { } bytes)
            {
                if (images.TryGetValue(file, out var previous) && !previous.AsSpan().SequenceEqual(bytes))
                    throw new InvalidDataException($"备份的背景图路径 {file} 保存了不同内容。");
                images[file] = bytes;
            }
            result.Add(theme);
        }
        return result.ToArray();
    }

    private static void ValidateCustom(WritingTheme theme)
    {
        theme.Configuration.Validate();
        if (theme.IsPreset || GetPreset(theme.Id) is not null)
            throw new InvalidDataException("自定义主题不能使用系统预设 ID。");
        if ((theme.Configuration.Image is null) != (theme.ImageBytes is null))
            throw new InvalidDataException($"主题 {theme.Name} 的字段 image 缺少配套图片或引用。");
        if (theme.ImageBytes is { } bytes)
            ThemeImage.Decode(bytes, theme.Configuration.Image!);
    }

    private FileSwap StageFiles(IReadOnlyList<WritingTheme> themes, string generation, bool preserveExtras, bool keepManualBytes = false)
    {
        string staging = _folder + ".staging-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(staging);
        try
        {
            if (preserveExtras && Directory.Exists(_folder))
                CopyTree(_folder, staging);
            foreach (var theme in themes)
            {
                string json = Path.Combine(staging, theme.Id + ".json");
                if (!keepManualBytes || !File.Exists(json))
                    File.WriteAllText(json, theme.Configuration.ToJson() + "\n", Utf8);
                if (theme.Configuration.Image is { } image && theme.ImageBytes is { } bytes)
                {
                    string path = Path.Combine(staging, image);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllBytes(path, bytes);
                }
            }
            File.WriteAllText(Path.Combine(staging, GenerationFile), generation, Utf8);
            DeleteManagedTree(Previous);
            if (Directory.Exists(_folder))
            {
                RequireOrdinaryDirectory(_folder);
                Directory.Move(_folder, Previous);
            }
            var swap = new FileSwap(_folder, Previous);
            try { Directory.Move(staging, _folder); }
            catch
            {
                swap.Dispose();
                throw;
            }
            return swap;
        }
        finally { DeleteManagedTree(staging); }
    }

    private static void CopyTree(string source, string destination)
    {
        RequireOrdinaryDirectory(source);
        foreach (var entry in Directory.EnumerateFileSystemEntries(source))
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"主题目录包含链接或联接。{entry}");
            string next = Path.Combine(destination, Path.GetFileName(entry));
            if ((attributes & FileAttributes.Directory) != 0)
            {
                Directory.CreateDirectory(next);
                CopyTree(entry, next);
            }
            else
                File.Copy(entry, next);
        }
    }

    private static string? ReadGeneration(string directory)
    {
        if (!Directory.Exists(directory))
            return null;
        RequireOrdinaryDirectory(directory);
        string file = Path.Combine(directory, GenerationFile);
        if (!File.Exists(file))
            return null;
        if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0 || new FileInfo(file).Length > 32)
            throw new InvalidDataException("主题目录的版本标记无效。");
        return File.ReadAllText(file, Utf8);
    }

    private static void RequireOrdinaryDirectory(string directory)
    {
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException($"主题目录不能是链接或联接。{directory}");
    }

    private static void DeleteManagedTree(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                RequireOrdinaryDirectory(path);
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private sealed class FileSwap(string live, string previous) : IDisposable
    {
        private bool _committed;

        internal void Commit()
        {
            _committed = true;
            DeleteManagedTree(previous);
        }

        public void Dispose()
        {
            if (_committed)
                return;
            if (Directory.Exists(live))
            {
                string discarded = live + ".discarded-" + Guid.NewGuid().ToString("N");
                Directory.Move(live, discarded);
                DeleteManagedTree(discarded);
            }
            if (Directory.Exists(previous))
                Directory.Move(previous, live);
        }
    }

    internal static WritingTheme Preset(string id) => GetPreset(id) ?? Presets["light"];
    private static WritingTheme? GetPreset(string? id) => id is not null && Presets.TryGetValue(id, out var theme) ? theme : null;

    private static WritingTheme LoadPreset(string key, string resourceName)
    {
        using var stream = typeof(ThemeStore).Assembly.GetManifestResourceStream($"LocalWriter.Themes.{resourceName}.json")!;
        using var reader = new StreamReader(stream, Utf8);
        return new(ThemeConfiguration.Read(reader.ReadToEnd()), null) { PresetKey = key };
    }
}
