using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LocalWriter;

internal sealed record ThemeMargins(double Top, double Right, double Bottom, double Left)
{
    internal Thickness Thickness => new(Left, Top, Right, Bottom);
}

internal sealed record ThemeConfiguration(string Id, string Name, int Version, ThemeMargins Margins,
    string BackgroundColor, string? Image, string TextColor, string MutedColor, string PanelColor,
    string AccentColor, string HitColor, string HitTextColor)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true
    };

    internal static ThemeConfiguration Read(string json)
    {
        try
        {
            var settings = JsonSerializer.Deserialize<ThemeConfiguration>(json, JsonOptions)
                ?? throw new InvalidDataException("主题配置为空。");
            settings.Validate();
            return settings;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"JSON 字段 {ex.Path ?? "$"} 无法读取。{ex.Message}", ex);
        }
    }

    internal string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    internal void Validate()
    {
        if (!SafeId(Id))
            throw Bad("id", "使用 1–64 位小写英文字母、数字或短横线，首位必须是字母。");
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 48 || Name.Any(char.IsControl))
            throw Bad("name", "使用 1–48 个可显示字符。");
        if (Version != 1)
            throw Bad("version", "当前支持配置版本 1。");
        if (Margins is null)
            throw Bad("margins", "需要上、右、下、左四边。");
        foreach (var (edge, value) in new[] { ("top", Margins.Top), ("right", Margins.Right),
                 ("bottom", Margins.Bottom), ("left", Margins.Left) })
            if (!double.IsFinite(value) || value < 0 || value > 120)
                throw Bad($"margins.{edge}", "使用 0–120 之间的数字。");

        foreach (var (field, color) in new[] { ("backgroundColor", BackgroundColor), ("textColor", TextColor),
                 ("mutedColor", MutedColor), ("panelColor", PanelColor), ("accentColor", AccentColor),
                 ("hitColor", HitColor), ("hitTextColor", HitTextColor) })
            if (color?.Length != 7 || color[0] != '#' || !color.AsSpan(1).ToArray().All(Uri.IsHexDigit))
                throw Bad(field, "使用 #RRGGBB，例如 #28405A。");

        if (Image is not null && !Regex.IsMatch(Image, @"\Aimages/[A-Za-z0-9_-]{1,80}\.(png|jpe?g)\z", RegexOptions.CultureInvariant))
            throw Bad("image", "使用 themes 下的相对路径，例如 images/photo.png 或 images/photo.jpg。");
    }

    internal static bool SafeId(string? value) => value is not null &&
        Regex.IsMatch(value, @"\A[a-z][a-z0-9-]{0,63}\z", RegexOptions.CultureInvariant);

    private static InvalidDataException Bad(string field, string reason) => new($"字段 {field} 无效。{reason}");
}

internal sealed record WritingTheme(ThemeConfiguration Configuration, byte[]? ImageBytes, string? Warning = null)
{
    internal string? PresetKey { get; init; }
    internal string Id => Configuration.Id;
    internal string SelectionId => PresetKey ?? Id;
    public string Name => Configuration.Name;
    internal bool IsPreset => PresetKey is not null;
}

internal static class ThemePalette
{
    internal static ResourceDictionary Create(WritingTheme theme)
    {
        var config = theme.Configuration;
        bool dark = IsDark(config);
        string assembly = typeof(App).Assembly.GetName().Name!;
        string palette = dark ? "Dark" : "Light";
        var resources = new ResourceDictionary
        {
            Source = new Uri($"/{assembly};component/Themes/{palette}.xaml", UriKind.Relative)
        };
        Brush background = Set("WindowBrush", config.BackgroundColor);
        resources["EditorPanelBrush"] = Set("CardBrush", config.PanelColor);
        Set("TextBrush", config.TextColor);
        Set("MutedBrush", config.MutedColor);
        Set("FocusBrush", config.AccentColor);
        Set("SearchMarkBrush", config.HitColor);
        Set("SearchMarkTextBrush", config.HitTextColor);
        if (!theme.IsPreset || theme.PresetKey == ThemeStore.CyrenePreset)
        {
            Color panel = ColorOf(config.PanelColor);
            Color text = ColorOf(config.TextColor);
            Color accent = ColorOf(config.AccentColor);
            resources["BorderBrush"] = Mix(panel, text, 0.24);
            resources["HeaderBrush"] = Mix(panel, text, 0.06);
            resources["HoverBrush"] = Mix(panel, accent, 0.15);
            resources["SelectedBrush"] = Mix(panel, accent, 0.24);
            resources["TrackBrush"] = Mix(panel, text, 0.13);
            resources["IconTileBrush"] = Mix(panel, accent, 0.12);
            resources["SelectedTextBrush"] = resources["TextBrush"];
            foreach (var key in new[] { "DiaryAccent", "BlogAccent", "NovelAccent", "PoemAccent" })
                resources[key] = resources["FocusBrush"];
        }
        resources["PageMargin"] = config.Margins.Thickness;
        resources["BackdropBrush"] = theme.ImageBytes is { } bytes
            ? Backdrop(background, ThemeImage.Decode(bytes, config.Image!)) : background;
        resources["HomeCardHoverBrush"] = resources["HoverBrush"];
        if (theme.PresetKey == ThemeStore.CyrenePreset)
            CyreneArtwork.Apply(resources);
        return resources;

        Brush Set(string key, string color) => (Brush)(resources[key] = Frozen(ColorOf(color)));
    }

    internal static bool IsDark(ThemeConfiguration config)
    {
        Color color = ColorOf(config.BackgroundColor);
        return 0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B < 128;
    }

    private static Color ColorOf(string text) => (Color)ColorConverter.ConvertFromString(text);

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush Mix(Color a, Color b, double bWeight) => Frozen(Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * bWeight), (byte)(a.G + (b.G - a.G) * bWeight),
        (byte)(a.B + (b.B - a.B) * bWeight)));

    private static DrawingBrush Backdrop(Brush color, BitmapSource image)
    {
        var unit = new RectangleGeometry(new Rect(0, 0, 1, 1));
        var photo = new ImageBrush(image) { Stretch = Stretch.UniformToFill, Opacity = 0.48 };
        var layers = new DrawingGroup();
        layers.Children.Add(new GeometryDrawing(color, null, unit));
        layers.Children.Add(new GeometryDrawing(photo, null, unit));
        var result = new DrawingBrush(layers);
        result.Freeze();
        return result;
    }
}
