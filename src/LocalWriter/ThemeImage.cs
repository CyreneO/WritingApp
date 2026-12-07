using System.IO;
using System.Windows.Media.Imaging;

namespace LocalWriter;

internal static class ThemeImage
{
    internal const int MaxBytes = 20 * 1024 * 1024;

    internal static byte[] ReadFile(string path)
    {
        path = Path.GetFullPath(path);
        string root = Path.GetPathRoot(path)!;
        if (root.Length != 3 || root[1] != ':' || new DriveInfo(root).DriveType is DriveType.Network)
            throw new InvalidDataException("背景图片需要位于本机磁盘。");
        for (string? current = path; current is not null && current != root; current = Path.GetDirectoryName(current))
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"主题图片路径包含链接或联接。{current}");
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxBytes)
            throw new InvalidDataException("背景图片最大为 20 MiB。");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    internal static BitmapSource Decode(byte[] bytes, string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        bool png = ext == ".png" && bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        bool jpeg = ext is ".jpg" or ".jpeg" && bytes.AsSpan().StartsWith(new byte[] { 255, 216, 255 });
        if (bytes.Length > MaxBytes || (!png && !jpeg))
            throw new InvalidDataException($"图片 {path} 需要有效的 PNG 或 JPEG，大小上限 20 MiB。");
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            BitmapFrame metadata = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand).Frames[0];
            if (metadata.PixelWidth < 1 || metadata.PixelHeight < 1 ||
                metadata.PixelWidth > 8192 || metadata.PixelHeight > 8192 ||
                (long)metadata.PixelWidth * metadata.PixelHeight > 32_000_000)
                throw new InvalidDataException($"图片 {path} 的单边不能超过 8192 像素，总面积不能超过 3200 万像素。");
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            if (Math.Max(metadata.PixelWidth, metadata.PixelHeight) > 2000)
            {
                if (metadata.PixelWidth >= metadata.PixelHeight)
                    image.DecodePixelWidth = 2000;
                else
                    image.DecodePixelHeight = 2000;
            }
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is FileFormatException or NotSupportedException or ArgumentException or
                                       InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            throw new InvalidDataException($"无法解码图片 {path}。{ex.Message}", ex);
        }
    }
}
