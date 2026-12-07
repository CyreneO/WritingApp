using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LocalWriter;

internal static class CyreneArtwork
{
    private static readonly Lazy<Dictionary<string, Brush>> Cards = new(CreateCards);

    internal static void Apply(ResourceDictionary resources)
    {
        string assembly = typeof(CyreneArtwork).Assembly.GetName().Name!;
        resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"/{assembly};component/Themes/Cyrene/HomeFloralFrame.xaml", UriKind.Relative)
        });
        foreach (var (key, brush) in Cards.Value)
            resources[key] = brush;
        resources["BackdropBrush"] = Gradient(new(0, 0), new(1, 1),
            ("#F6AFD2", 0), ("#FFE4F2", 0.48), ("#E9C1F5", 1));
        resources["HeaderBrush"] = Gradient(new(0, 0), new(1, 0),
            ("#FFEAF5", 0), ("#F7C4E1", 0.54), ("#EFDAFA", 1));
        resources["EditorPanelBrush"] = Gradient(new(0, 0), new(1, 1),
            ("#FFF8FC", 0), ("#FBE4F2", 0.63), ("#F2DEF8", 1));
        resources["BorderBrush"] = Gradient(new(0, 0), new(1, 1),
            ("#CC75A5", 0), ("#DF9EC7", 0.46), ("#A676BD", 1));
        resources["HoverBrush"] = Solid("#F9D5E9");
        resources["TrackBrush"] = Solid("#EFCDE6");
        resources["SelectedBrush"] = Solid("#F2B6D8");
        resources["IconTileBrush"] = Solid("#FAD3EA");
        resources["HomeCardCaptionBrush"] = Solid("#FFEFF8");
        resources["HomePreferredCardHeight"] = 132d;
        resources["HomeCardHoverBrush"] = Solid("#30FFD4ED");
        resources["HomeCardInsetBrush"] = Gradient(new(0, 0), new(1, 1),
            ("#B8FFF7FC", 0), ("#58FFB2DA", 0.40), ("#85E4B6FF", 1));
        resources["HomeCardScrim"] = Gradient(new(0, 0), new(1, 0),
            ("#CAFDCDE4", 0), ("#46F8B9DE", 0.28), ("#00F8B9DE", 0.66));
        resources["DiaryAccent"] = Solid("#903368");
        resources["BlogAccent"] = Solid("#643A90");
        resources["NovelAccent"] = Solid("#622975");
        resources["PoemAccent"] = Solid("#793F78");
    }

    private static Dictionary<string, Brush> CreateCards()
    {
        return new()
        {
            ["DiaryCardArtwork"] = Artwork("diary-scene.png", new(48, 0, 1160, 680), "#D576AD"),
            ["BlogCardArtwork"] = Artwork("blog-scene.png", new(20, 24, 1200, 650), "#C586D6"),
            ["NovelCardArtwork"] = Artwork("fate-arrow.jpg", new(0, 95, 1210, 890), "#AC76CC"),
            ["PoemCardArtwork"] = Artwork("poem-scene.png", new(0, 0, 1000, 640), "#EDA4C9")
        };
    }

    private static Brush Artwork(string name, Int32Rect area, string fallbackColor)
    {
        using var stream = typeof(CyreneArtwork).Assembly.GetManifestResourceStream($"LocalWriter.Themes.Cyrene.{name}");
        if (stream is null)
            return Gradient(new(0, 0), new(1, 1), ("#FDEAF5", 0), (fallbackColor, 1));

        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        var crop = new CroppedBitmap(ThemeImage.Decode(bytes.ToArray(), name), area);
        return Frozen(new ImageBrush(crop) { Stretch = Stretch.UniformToFill });
    }

    private static Brush Solid(string color) => Frozen(new SolidColorBrush(Parse(color)));

    private static Brush Gradient(Point start, Point end, params (string Color, double Offset)[] stops)
    {
        var gradient = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach (var (color, offset) in stops)
            gradient.GradientStops.Add(new(Parse(color), offset));
        return Frozen(gradient);
    }

    private static Color Parse(string value) => (Color)ColorConverter.ConvertFromString(value);

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
