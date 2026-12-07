using System.IO;

namespace LocalWriter;

internal static class DatabaseLease
{
    internal static FileStream Acquire(string databasePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        try
        {
            return new FileStream(databasePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33)
        {
            throw new DatabaseInUseException(ex);
        }
    }
}

internal sealed class DatabaseInUseException(Exception cause)
    : IOException("这份写作库已在另一个本地写作进程中打开。请先关闭已有窗口。", cause);
