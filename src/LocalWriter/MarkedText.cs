using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace LocalWriter;

public sealed class MarkedText : TextBlock
{
    public static readonly DependencyProperty InputProperty = DependencyProperty.Register(nameof(Input),
        typeof(string), typeof(MarkedText), new PropertyMetadata("", Changed));
    public static readonly DependencyProperty RangesProperty = DependencyProperty.Register(nameof(Ranges),
        typeof(IEnumerable), typeof(MarkedText), new PropertyMetadata(null, Changed));

    public string Input { get => (string)GetValue(InputProperty); set => SetValue(InputProperty, value); }
    public IEnumerable? Ranges { get => (IEnumerable?)GetValue(RangesProperty); set => SetValue(RangesProperty, value); }

    private static void Changed(DependencyObject sender, DependencyPropertyChangedEventArgs e) => ((MarkedText)sender).Refresh();

    private void Refresh()
    {
        string text = Input ?? "";
        var matches = Ranges?.OfType<TextMatch>() ?? Enumerable.Empty<TextMatch>();
        Inlines.Clear();
        int past = 0;
        foreach (var match in matches)
        {
            // Separate bindings can update in either order while WPF recycles result rows.
            if (match.Start < past || match.End > text.Length)
                continue;
            Inlines.Add(new Run(text[past..match.Start]));
            var mark = new Run(text[match.Start..match.End]) { FontWeight = FontWeights.SemiBold };
            mark.SetResourceReference(TextElement.BackgroundProperty, "SearchMarkBrush");
            mark.SetResourceReference(TextElement.ForegroundProperty, "SearchMarkTextBrush");
            Inlines.Add(mark);
            past = match.End;
        }
        Inlines.Add(new Run(text[past..]));
    }
}
