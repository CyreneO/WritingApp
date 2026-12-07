using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace LocalWriter;

internal static class WorkHighlights
{
    private static readonly ConditionalWeakTable<TextBox, HitOverlay> Overlays = new();

    internal static void Locate(TextBox title, TextBox body, string term)
    {
        Mark(title, term);
        Mark(body, term);
        int position = LiteralSearch.First(body.Text, term);
        if (position >= 0)
        {
            body.Focus();
            body.Select(position, term.Length);
            int line = body.GetLineIndexFromCharacterIndex(position);
            if (line >= 0)
                body.ScrollToLine(line);
        }
        else if ((position = LiteralSearch.First(title.Text, term)) >= 0)
        {
            title.Focus();
            title.Select(position, term.Length);
        }
    }

    internal static void Clear(TextBox box)
    {
        if (Overlays.TryGetValue(box, out var overlay))
        {
            box.TextChanged -= ClearOnEdit;
            box.SizeChanged -= overlay.Resize;
            box.RemoveHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(overlay.Scroll));
            AdornerLayer.GetAdornerLayer(box)?.Remove(overlay);
            Overlays.Remove(box);
        }
    }

    private static void ClearOnEdit(object sender, TextChangedEventArgs e) => Clear((TextBox)sender);

    internal static void Mark(TextBox box, string term)
    {
        Clear(box);
        var hits = LiteralSearch.Matches(box.Text, term).ToArray();
        if (hits.Length == 0 || AdornerLayer.GetAdornerLayer(box) is not { } layer)
            return;
        var overlay = new HitOverlay(box, hits);
        layer.Add(overlay);
        Overlays.Add(box, overlay);
        box.TextChanged += ClearOnEdit;
        box.SizeChanged += overlay.Resize;
        box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(overlay.Scroll), true);
    }

    private sealed class HitOverlay(TextBox editor, TextMatch[] hits) : Adorner(editor)
    {
        internal void Resize(object sender, SizeChangedEventArgs e) => InvalidateVisual();
        internal void Scroll(object sender, ScrollChangedEventArgs e) => InvalidateVisual();
        protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters) => null;

        protected override void OnRender(DrawingContext drawing)
        {
            int firstLine = editor.GetFirstVisibleLineIndex();
            int lastLine = Math.Min(editor.GetLastVisibleLineIndex(), editor.LineCount - 1);
            if (firstLine < 0 || lastLine < firstLine)
                return;
            var markBrush = (Brush)editor.FindResource("SearchMarkBrush");
            var textBrush = (Brush)editor.FindResource("SearchMarkTextBrush");
            drawing.PushClip(new RectangleGeometry(new Rect(1, 1, Math.Max(editor.ActualWidth - 2, 0), Math.Max(editor.ActualHeight - 2, 0))));
            for (int line = firstLine; line <= lastLine; line++)
            {
                int start = editor.GetCharacterIndexFromLineIndex(line);
                if (start < 0)
                    continue;
                int end = Math.Min(editor.Text.Length, start + editor.GetLineLength(line));
                while (end > start && editor.Text[end - 1] is '\r' or '\n')
                    end--;
                int index = FirstHitEndingAfter(start);
                for (; index < hits.Length && hits[index].Start < end; index++)
                {
                    int from = Math.Max(start, hits[index].Start);
                    int to = Math.Min(end, hits[index].End);
                    if (to <= from)
                        continue;
                    Rect a = editor.GetRectFromCharacterIndex(from);
                    Rect b = editor.GetRectFromCharacterIndex(to - 1, trailingEdge: true);
                    if (!a.IsEmpty && !b.IsEmpty)
                    {
                        double left = Math.Min(a.X, b.X);
                        var bounds = new Rect(left, a.Y, Math.Max(2, Math.Abs(b.X - a.X)), a.Height);
                        drawing.DrawRectangle(markBrush, null, bounds);
                        var text = new FormattedText(editor.Text[from..to], editor.Language.GetEquivalentCulture(),
                            editor.FlowDirection, new Typeface(editor.FontFamily, editor.FontStyle, editor.FontWeight,
                                editor.FontStretch), editor.FontSize, textBrush, VisualTreeHelper.GetDpi(editor).PixelsPerDip);
                        drawing.PushClip(new RectangleGeometry(bounds));
                        drawing.DrawText(text, new Point(left, a.Y + Math.Max(0, (a.Height - text.Height) / 2)));
                        drawing.Pop();
                    }
                }
            }
            drawing.Pop();
        }

        private int FirstHitEndingAfter(int offset)
        {
            int first = 0;
            int last = hits.Length;
            while (first < last)
            {
                int index = (first + last) / 2;
                if (hits[index].End <= offset)
                    first = index + 1;
                else
                    last = index;
            }
            return first;
        }
    }
}
