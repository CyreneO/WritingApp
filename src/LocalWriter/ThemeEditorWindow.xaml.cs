using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace LocalWriter;

public partial class ThemeEditorWindow : UserControl
{
    private readonly ThemeConfiguration _template;
    private readonly Action<WritingTheme> _save;
    private readonly DispatcherTimer _debounce;
    private string? _image;
    private byte[]? _imageBytes;

    internal ThemeEditorWindow(WritingTheme theme, Action<WritingTheme> save)
    {
        _template = theme.Configuration;
        _save = save;
        _image = _template.Image;
        _imageBytes = theme.ImageBytes;
        InitializeComponent();
        ThemeName.Text = _template.Name;
        TopEdge.Text = _template.Margins.Top.ToString(CultureInfo.InvariantCulture);
        RightEdge.Text = _template.Margins.Right.ToString(CultureInfo.InvariantCulture);
        BottomEdge.Text = _template.Margins.Bottom.ToString(CultureInfo.InvariantCulture);
        LeftEdge.Text = _template.Margins.Left.ToString(CultureInfo.InvariantCulture);
        BackgroundColor.Text = _template.BackgroundColor;
        TextColor.Text = _template.TextColor;
        MutedColor.Text = _template.MutedColor;
        PanelColor.Text = _template.PanelColor;
        AccentColor.Text = _template.AccentColor;
        HitColor.Text = _template.HitColor;
        HitTextColor.Text = _template.HitTextColor;
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); UpdatePreview(); };
        Unloaded += (_, _) => _debounce.Stop();
        foreach (var field in new[] { ThemeName, TopEdge, RightEdge, BottomEdge, LeftEdge, BackgroundColor, TextColor,
                     MutedColor, PanelColor, AccentColor, HitColor, HitTextColor })
            field.TextChanged += FieldChanged;
        UpdateImageLabel();
        UpdatePreview();
    }

    private void FieldChanged(object sender, TextChangedEventArgs e)
    {
        _debounce.Stop();
        _debounce.Start();
    }

    private WritingTheme ReadFields(bool preview)
    {
        var config = _template with
        {
            Name = preview && ThemeName.Text.Trim().Length == 0 ? "主题预览" : ThemeName.Text.Trim(),
            Margins = new(Edge(TopEdge, "top"), Edge(RightEdge, "right"), Edge(BottomEdge, "bottom"), Edge(LeftEdge, "left")),
            BackgroundColor = BackgroundColor.Text.Trim(), Image = _image, TextColor = TextColor.Text.Trim(),
            MutedColor = MutedColor.Text.Trim(), PanelColor = PanelColor.Text.Trim(), AccentColor = AccentColor.Text.Trim(),
            HitColor = HitColor.Text.Trim(), HitTextColor = HitTextColor.Text.Trim()
        };
        config.Validate();
        return new(config, _imageBytes);
    }

    private static double Edge(TextBox box, string field) =>
        double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            ? value : throw new InvalidDataException($"字段 margins.{field} 需要 0–120 之间的数字。");

    private void UpdatePreview()
    {
        try
        {
            var theme = ReadFields(preview: true);
            Preview.Resources = ThemePalette.Create(theme);
            PreviewCard.Margin = theme.Configuration.Margins.Thickness;
            Validation.Text = _image is not null && _imageBytes is null
                ? "背景图片缺失。预览使用背景色，可移除引用或重新选择图片。" : "";
        }
        catch (Exception ex) when (DatabaseBackups.IsDataError(ex)) { Validation.Text = ex.Message; }
    }

    private void ChooseImage(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = "选择本地背景图片", Filter = "本地图片 (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg" };
        if (picker.ShowDialog(Window.GetWindow(this)) != true)
            return;
        try { ImportImage(picker.FileName); }
        catch (Exception ex) when (DatabaseBackups.IsDataError(ex)) { Validation.Text = ex.Message; }
    }

    internal void ImportImage(string path)
    {
        byte[] bytes = ThemeImage.ReadFile(path);
        ThemeImage.Decode(bytes, path);
        _image = $"images/{Guid.NewGuid():N}{Path.GetExtension(path).ToLowerInvariant()}";
        _imageBytes = bytes;
        UpdateImageLabel(Path.GetFileName(path));
        UpdatePreview();
    }

    private void ClearImage(object sender, RoutedEventArgs e)
    {
        _image = null;
        _imageBytes = null;
        UpdateImageLabel();
        UpdatePreview();
    }

    private void UpdateImageLabel(string? name = null)
    {
        ImageName.Text = name ?? (_image is null ? "" : "已选用受管理的图片");
        ClearImageButton.IsEnabled = _image is not null;
    }

    private void CancelEdit(object sender, RoutedEventArgs e) => ((MainWindow)Window.GetWindow(this)).PopPage();

    private void SaveTheme(object sender, RoutedEventArgs e)
    {
        try
        {
            _save(ReadFields(preview: false));
            ((MainWindow)Window.GetWindow(this)).PopPage();
        }
        catch (Exception ex) when (DatabaseBackups.IsDataError(ex)) { Validation.Text = ex.Message; }
    }
}
