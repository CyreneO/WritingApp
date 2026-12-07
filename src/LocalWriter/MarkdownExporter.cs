using System.Globalization;
using System.IO;
using System.Text;

namespace LocalWriter;

internal sealed record ExportReport(string Root, int Works, int Lists)
{
    internal string Summary => $"已写出 {Works} 篇作品和 {Lists} 份日期事件清单。";
}

internal sealed class ExportFailure(string path, ExportReport report, Exception cause)
    : IOException($"写入失败位置：{path}\n{report.Summary}\n{cause.Message}", cause)
{
    internal string FailedPath { get; } = path;
    internal ExportReport Report { get; } = report;
}

internal sealed class MarkdownExporter(LibraryStore library)
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³"
    };

    internal void WriteOne(ExportWork work, string path, bool overwrite)
    {
        try
        {
            WriteFile(path, overwrite, writer => WriteWork(writer, work));
        }
        catch (Exception ex) when (IsExportError(ex))
        {
            throw new ExportFailure(path, new ExportReport(Path.GetDirectoryName(path) ?? "", 0, 0), ex);
        }
    }

    internal ExportReport WriteAll(string parent)
    {
        string root = Path.Combine(parent, $"本地写作导出-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}");
        string target = root;
        int works = 0;
        int lists = 0;
        try
        {
            if (!Directory.Exists(parent))
                throw new DirectoryNotFoundException("请选择存在的目标文件夹。");
            foreach (string board in new[] { "日记", "博客", "小说", "诗歌" })
            {
                target = Path.Combine(root, board);
                Directory.CreateDirectory(target);
            }
            foreach (string column in new[] { "AI 创作", "本人创作" })
            {
                target = Path.Combine(root, "小说", column);
                Directory.CreateDirectory(target);
            }
            target = root;
            using var connection = library.OpenConnection();
            using var transaction = connection.BeginTransaction(deferred: true);
            foreach (var work in library.ReadExports(transaction))
            {
                target = TargetPath(root, work);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                WriteFile(target, overwrite: false, writer => WriteWork(writer, work));
                works++;
            }
            target = Path.Combine(root, "日记", "日期事件.md");
            WriteFile(target, overwrite: false, writer =>
            {
                writer.Write("# 日期事件\n\n");
                foreach (var (date, name) in LibraryStore.ReadEvents(transaction))
                    writer.Write($"- {date} · {name}\n");
            });
            lists++;
            return new ExportReport(root, works, lists);
        }
        catch (Exception ex) when (IsExportError(ex))
        {
            throw new ExportFailure(target, new ExportReport(root, works, lists), ex);
        }
    }

    private static bool IsExportError(Exception error) =>
        error is IOException or UnauthorizedAccessException or ArgumentException or Microsoft.Data.Sqlite.SqliteException;

    internal static string FileName(ExportWork work)
    {
        string sequence = work.ChapterNumber is long number ? number.ToString("D4", CultureInfo.InvariantCulture) + "-" : "";
        return $"{sequence}{StableName(work.Title, work.Address.Id, "无标题作品")}.md";
    }

    private static string TargetPath(string root, ExportWork work)
    {
        string board = Path.Combine(root, WorkAddress.BoardName(work.Address.Kind));
        if (work.Address is { Kind: "chapter", BookId: Guid book })
        {
            string column = work.Address.Column == NovelColumn.Ai ? "AI 创作" : "本人创作";
            board = Path.Combine(board, column, StableName(work.Address.BookName ?? "", book, "无标题书"));
        }
        else if (work.Address.Kind == "poem" && work.CollectionId is Guid collection)
        {
            board = Path.Combine(board, StableName(work.Collection ?? "", collection, "未归类"));
        }
        return Path.Combine(board, FileName(work));
    }

    internal static string StableName(string name, Guid id, string fallback)
    {
        var safe = new StringBuilder();
        foreach (Rune rune in name.Trim().EnumerateRunes())
        {
            if (safe.Length + rune.Utf16SequenceLength > 44)
                break;
            safe.Append(Rune.IsControl(rune) || (rune.IsAscii && "<>:\"/\\|?*".Contains((char)rune.Value)) ? "_" : rune.ToString());
        }
        string stem = safe.ToString().TrimEnd(' ', '.');
        if (stem.Length == 0)
            stem = fallback;
        string first = stem.Split('.', 2)[0].TrimEnd();
        if (Reserved.Contains(first))
            stem = "_" + stem;
        return $"{stem}--{id:N}";
    }

    private static void WriteWork(TextWriter writer, ExportWork work)
    {
        writer.Write("# ");
        writer.Write(work.Title.Length == 0 ? "无标题作品" : work.Title);
        writer.Write("\n\n");
        writer.Write($"- 板块：{WorkAddress.BoardName(work.Address.Kind)}\n");
        if (work.Tags.Count == 0)
            writer.Write("- 标签：无\n");
        else
        {
            writer.Write("- 标签：\n");
            foreach (string tag in work.Tags)
                writer.Write($"  - {tag}\n");
        }
        writer.Write($"- 创建时间（UTC）：{work.Created}\n- 修改时间（UTC）：{work.Modified}\n");
        switch (work.Address.Kind)
        {
            case "diary":
                writer.Write($"- 日记日期：{work.Address.Date}\n");
                break;
            case "blog":
                writer.Write(FormattableString.Invariant($"- 优先级：{work.Priority}\n- 类别：{work.Category ?? "未归类"}\n"));
                break;
            case "chapter":
                writer.Write($"- 栏目：{(work.Address.Column == NovelColumn.Ai ? "AI 创作" : "本人创作")}\n");
                writer.Write($"- 书名：{work.Address.BookName}\n- 章节序号：{work.ChapterNumber}\n");
                break;
            case "poem":
                writer.Write($"- 诗集：{work.Collection}\n- 体裁：{PoetryStore.GenreName(work.Genre)}\n");
                writer.Write($"- 排版：{(work.Layout == PoemLayout.Indented ? "左侧缩进" : "居中")}\n- 收藏：{(work.Favorite == true ? "是" : "否")}\n");
                break;
        }
        writer.Write('\n');
        writer.Write(work.Body);
    }

    private static void WriteFile(string path, bool overwrite, Action<TextWriter> write)
    {
        string folder = Path.GetDirectoryName(path) ?? throw new ArgumentException("目标文件必须有所在目录。", nameof(path));
        string temporary = Path.Combine(folder, $".localwriter-{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                using var writer = new StreamWriter(stream, Utf8);
                write(writer);
            }
            File.Move(temporary, path, overwrite);
        }
        finally
        {
            if (created)
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
