using System.IO;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace LocalWriter;

internal sealed class PreparedRestore(string source, string staging, int sourceVersion, LibraryInfo info) : IDisposable
{
    internal string Source { get; } = source;
    internal string Staging { get; } = staging;
    internal int SourceVersion { get; } = sourceVersion;
    internal LibraryInfo Info { get; } = info;
    public void Dispose() => DatabaseBackups.RemoveTemporary(Staging);
}

internal sealed class RestoreFailure(bool originalRecovered, string snapshotPath, Exception cause, Exception? rollbackError = null)
    : IOException(originalRecovered
        ? $"恢复失败，已回到原来的数据库。\n{cause.Message}"
        : $"恢复和回退均未完成，写入已停止。\n原库快照：{snapshotPath}\n{cause.Message}\n{rollbackError?.Message}", cause)
{
    internal bool OriginalRecovered { get; } = originalRecovered;
}

// The application's database lease must be held for all methods that act on the active library.
internal sealed class DatabaseBackups
{
    private readonly WritingDatabase _database;
    private readonly string _live;
    private readonly string _folder;
    private readonly Action<string, string> _replace;
    private readonly string _pending;
    private readonly string _rollbackReady;

    internal DatabaseBackups(WritingDatabase database, Action<string, string>? replace = null)
    {
        _database = database;
        _live = database.DatabasePath;
        _folder = Path.GetDirectoryName(_live)!;
        _replace = replace ?? ReplaceLocalFile;
        _pending = Path.Combine(_folder, "writing.restore-pending");
        _rollbackReady = Path.Combine(_folder, "writing.restore-rollback.tmp");
        PreviousSnapshot = Path.Combine(_folder, "writing.before-restore.db");
    }

    internal string PreviousSnapshot { get; }

    internal void OpenAndUpgrade()
    {
        int version = 0;
        if (File.Exists(_live))
        {
            using var connection = DatabaseValidation.Open(_live, SqliteOpenMode.ReadWrite);
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version;";
            version = checked((int)(long)command.ExecuteScalar()!);
        }

        if (version > 0 && version < WritingDatabase.SchemaVersion)
        {
            string beforeUpgrade = Path.Combine(_folder, $"writing.before-upgrade-v{version}-{Guid.NewGuid():N}.db");
            WriteBackup(beforeUpgrade, overwrite: false);
        }
        _database.Initialize();
        new ThemeStore(_database).EnsureFiles();
    }

    internal LibraryInfo Backup(string destination, bool overwrite)
    {
        new ThemeStore(_database).SyncBeforeSnapshot();
        return WriteBackup(destination, overwrite);
    }

    private LibraryInfo WriteBackup(string destination, bool overwrite)
    {
        destination = Path.GetFullPath(destination);
        if (IsReservedDestination(destination))
            throw new InvalidOperationException("请为备份选择不同的文件名，避免覆盖工作库或自动回退快照。");
        string temporary = TemporaryPath(Path.GetDirectoryName(destination)!);
        try
        {
            LibraryInfo info = MakeSnapshot(_live, temporary);
            File.Move(temporary, destination, overwrite);
            return info;
        }
        finally
        {
            RemoveTemporary(temporary);
        }
    }

    internal PreparedRestore PrepareRestore(string source)
    {
        source = Path.GetFullPath(source);
        if (SamePath(source, _live))
            throw new InvalidOperationException("请选择备份文件。当前写作库已经打开。");
        string staging = TemporaryPath(_folder);
        try
        {
            LibraryInfo before = MakeSnapshot(source, staging);
            if (before.Version < WritingDatabase.SchemaVersion)
                new WritingDatabase(staging).Initialize();
            UseDeleteJournal(staging);
            FlushFile(staging);
            var info = DatabaseValidation.Inspect(staging, requireCurrent: true);
            return new PreparedRestore(source, staging, before.Version, info);
        }
        catch
        {
            RemoveTemporary(staging);
            throw;
        }
    }

    internal LibraryInfo InspectCurrent() => DatabaseValidation.Inspect(_live, requireCurrent: true);

    internal void Restore(PreparedRestore prepared, Action reload)
    {
        if (HasPending())
            throw new InvalidOperationException("存在未完成的恢复。请重新启动本地写作。");
        var themes = new ThemeStore(_database);
        themes.SyncBeforeSnapshot();
        UseDeleteJournal(_live);
        string previousStaging = TemporaryPath(_folder);
        string rollbackStaging = TemporaryPath(_folder);
        try
        {
            using (GuardActiveFile())
            {
                EnsureNoJournal(_live);
                MakeSnapshot(_live, previousStaging);
                // Reserve a sealed rollback file while the active database is still intact.
                File.Copy(previousStaging, rollbackStaging);
                FlushFile(rollbackStaging);
                File.Move(previousStaging, PreviousSnapshot, overwrite: true);
                File.Move(rollbackStaging, _rollbackReady, overwrite: true);
                DatabaseValidation.Inspect(prepared.Staging, requireCurrent: true);

                // Once the marker exists, startup always restores the verified pre-replacement snapshot.
                using (var marker = new FileStream(_pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    marker.Write("LWRT restore\n"u8);
                    marker.Flush(flushToDisk: true);
                }
                _replace(prepared.Staging, _live);
            }
            ReopenLive();
            themes.EnsureFiles();
            reload();
            File.Delete(_pending);
        }
        catch (Exception original)
        {
            if (!HasPending())
                throw;
            try
            {
                RecoverPendingOrMissing();
                reload();
            }
            catch (Exception rollback)
            {
                throw new RestoreFailure(false, PreviousSnapshot, original, rollback);
            }
            throw new RestoreFailure(true, PreviousSnapshot, original);
        }
        finally
        {
            RemoveTemporary(previousStaging);
            RemoveTemporary(rollbackStaging);
            if (!HasPending())
                RemoveTemporary(_rollbackReady);
        }
    }

    internal bool RecoverPendingOrMissing()
    {
        if (!HasPending() && (File.Exists(_live) || !File.Exists(PreviousSnapshot)))
            return false;

        string? staging = null;
        try
        {
            // An older executable can leave a verified snapshot and marker for this one.
            DatabaseValidation.Inspect(PreviousSnapshot);
            if (File.Exists(_rollbackReady) && SameContents(PreviousSnapshot, _rollbackReady))
                staging = _rollbackReady;
            else if (File.Exists(_live) && !JournalPaths(_live).Any(File.Exists) && SameContents(PreviousSnapshot, _live))
            {
                // A prior recovery can finish its swap before the marker is removed.
                ReconcileRecovered();
                File.Delete(_pending);
                return true;
            }
            else
            {
                staging = TemporaryPath(_folder);
                MakeSnapshot(PreviousSnapshot, staging);
            }
            using (GuardActiveFile())
            {
                QuarantineInterruptedJournals();
                ReplaceLocalFile(staging, _live);
            }
            ReconcileRecovered();
            File.Delete(_pending);
            return true;
        }
        finally
        {
            if (staging is not null && (!SamePath(staging, _rollbackReady) || !HasPending()))
                RemoveTemporary(staging);
        }
    }

    private void ReconcileRecovered()
    {
        if (DatabaseValidation.Inspect(_live).Version >= WritingDatabase.ThemeVersion)
            new ThemeStore(_database).EnsureFiles();
    }

    private void ReopenLive()
    {
        // Check before Initialize so a missing or invalid replacement never becomes a new empty library.
        DatabaseValidation.Inspect(_live, requireCurrent: true);
        _database.Initialize();
    }

    private static LibraryInfo MakeSnapshot(string source, string destination)
    {
        using (new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        using (var input = DatabaseValidation.Open(source, SqliteOpenMode.ReadOnly))
        using (var output = DatabaseValidation.Open(destination, SqliteOpenMode.ReadWrite))
            input.BackupDatabase(output);
        var info = DatabaseValidation.Inspect(destination);
        UseDeleteJournal(destination);
        FlushFile(destination);
        return info;
    }

    private static void UseDeleteJournal(string path)
    {
        using (var connection = DatabaseValidation.Open(path, SqliteOpenMode.ReadWrite))
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA journal_mode = DELETE;";
            if (!string.Equals(command.ExecuteScalar() as string, "delete", StringComparison.OrdinalIgnoreCase))
                throw new IOException("SQLite 日志尚未收妥，请关闭可能正在使用该数据库的其他程序后重试。");
        }
        EnsureNoJournal(path);
    }

    private static void EnsureNoJournal(string path)
    {
        if (JournalPaths(path).Any(File.Exists))
            throw new IOException("数据库仍有 SQLite 日志文件，已保留原库及日志。");
    }

    private FileStream? GuardActiveFile() => File.Exists(_live)
        ? new FileStream(_live, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)
        : null;

    private void QuarantineInterruptedJournals()
    {
        string? quarantine = null;
        foreach (string path in JournalPaths(_live).Where(File.Exists))
        {
            quarantine ??= Directory.CreateDirectory(Path.Combine(_folder, $"restore-journals-{Guid.NewGuid():N}")).FullName;
            File.Move(path, Path.Combine(quarantine, Path.GetFileName(path)));
        }
    }

    private bool IsReservedDestination(string path) => SamePath(path, _live) || SamePath(path, PreviousSnapshot)
        || SamePath(path, _pending) || SamePath(path, _rollbackReady) || SamePath(path, _live + ".lock")
        || JournalPaths(_live).Any(journal => SamePath(path, journal));

    private bool HasPending()
    {
        try
        {
            File.GetAttributes(_pending);
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    private static bool SamePath(string first, string second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private static bool SameContents(string first, string second)
    {
        using var a = File.OpenRead(first);
        using var b = File.OpenRead(second);
        return a.Length == b.Length && SHA256.HashData(a).AsSpan().SequenceEqual(SHA256.HashData(b));
    }
    private static string TemporaryPath(string folder) => Path.Combine(folder, $"localwriter-{Guid.NewGuid():N}.tmp");
    private static string[] JournalPaths(string path) => [path + "-journal", path + "-wal", path + "-shm"];

    private static void ReplaceLocalFile(string file, string destination)
    {
        if (File.Exists(destination))
            File.Replace(file, destination, null);
        else
            File.Move(file, destination);
    }

    private static void FlushFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read);
        stream.Flush(flushToDisk: true);
    }

    internal static void RemoveTemporary(string path)
    {
        foreach (string file in JournalPaths(path).Prepend(path))
        {
            try { File.Delete(file); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static bool IsDataError(Exception error) => error is SqliteException or IOException
        or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or ArgumentException;
}
