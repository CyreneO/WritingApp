using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MarkdownBlock = Markdig.Syntax.Block;
using MarkdownInline = Markdig.Syntax.Inlines.Inline;

namespace LocalWriter;

internal enum ReadingLayout { Standard, IndentedParagraphs }

internal sealed class MarkdownRenderer
{
    private const int LongParagraph = 4096;
    private const int PageLength = 12_000;
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml().UsePreciseSourceLocation().Build();

    internal sealed record Line(int Start, string Text, MarkdownDocument? Markdown, bool Code = false, bool Fence = false);
    internal sealed record Content(MarkdownDocument? Markdown, IReadOnlyList<Line> Lines, TextMatch[] Pages);
    private sealed record SourceRun(int Start, Run Run)
    {
        internal int End => Start + Run.Text.Length;
    }
    private readonly List<SourceRun> _runs = [];
    private readonly string _source;
    private readonly PoemLayout? _layout;
    private readonly ReadingLayout _readingLayout;
    private readonly PoemGenre? _genre;
    private readonly double _scale;
    private string _input;
    private int _offset;
    private TextMatch _page;

    internal MarkdownRenderer(string source, PoemLayout? layout, ReadingLayout readingLayout = ReadingLayout.Standard,
        PoemGenre? genre = null, double scale = 1)
    {
        _input = _source = source;
        _layout = layout;
        _readingLayout = readingLayout;
        _genre = genre;
        _scale = scale;
    }

    internal static Content Parse(string source, WorkBodyFormat format, PoemLayout? layout, CancellationToken token = default,
        ReadingLayout readingLayout = ReadingLayout.Standard)
    {
        if (format == WorkBodyFormat.Markdown && layout is null)
        {
            var markdown = Markdown.Parse(source, Pipeline);
            return new(markdown, readingLayout == ReadingLayout.IndentedParagraphs ? SourceLines(source, false, token) : [],
                Pages(source, markdown.Select(block => block.Span.Start)));
        }
        var lines = SourceLines(source, format == WorkBodyFormat.Markdown, token);
        return new(null, lines, Pages(source, lines.Select(line => line.Start)));
    }

    private static List<Line> SourceLines(string source, bool markdown, CancellationToken token)
    {
        FencedCodeBlock[] fences = markdown && (source.Contains("```") || source.Contains("~~~"))
            ? Markdown.Parse(source, Pipeline).Descendants().OfType<FencedCodeBlock>().ToArray() : [];
        var lines = new List<Line>();
        int start = 0;
        int fenceIndex = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int end = source.AsSpan(start).IndexOfAny('\r', '\n');
            end = end < 0 ? source.Length : start + end;
            string line = source[start..end];
            // Poetry uses each author-entered line as a display unit, including empty lines.
            string text = line.Trim(' ', '\t');
            while (fenceIndex < fences.Length && start > fences[fenceIndex].Span.End)
                fenceIndex++;
            if (fenceIndex < fences.Length && end >= fences[fenceIndex].Span.Start)
            {
                var fence = fences[fenceIndex];
                bool code = lines.Count > fence.Line && lines.Count <= fence.Line + fence.Lines.Count;
                lines.Add(new(start, line, null, Code: code, Fence: !code));
            }
            else
                lines.Add(new(start, line, markdown && text.Length > 0
                    ? Markdown.Parse(text, Pipeline) : null));
            if (end == source.Length)
                break;
            start = end + (source[end] == '\r' && end + 1 < source.Length && source[end + 1] == '\n' ? 2 : 1);
        }
        return lines;
    }

    private static TextMatch[] Pages(string source, IEnumerable<int> starts)
    {
        if (source.Length <= PageLength)
            return [new(0, source.Length)];
        var boundaries = starts.Distinct().Order().ToArray();
        var pages = new List<TextMatch>();
        for (int from = 0; from < source.Length;)
        {
            int to = Math.Min(source.Length, from + PageLength);
            if (to < source.Length)
            {
                int index = Array.BinarySearch(boundaries, to);
                if (index < 0)
                    index = ~index - 1;
                if (index >= 0 && boundaries[index] - from >= PageLength / 2)
                    to = boundaries[index];
                if (char.IsLowSurrogate(source[to]) || source[to] == '\n' && source[to - 1] == '\r')
                    to--;
            }
            pages.Add(new(from, to - from));
            from = to;
        }
        return [.. pages];
    }

    internal (FlowDocument Document, Run? FirstHit) Draw(Content content, TextMatch? page = null, string term = "")
    {
        _page = page ?? new TextMatch(0, _source.Length);
        var document = new FlowDocument
        {
            PagePadding = new Thickness(_layout == PoemLayout.Indented ? 32 : 12, 7, 12, 12),
            FontSize = (_layout is null ? 16 : 17) * _scale,
            LineHeight = (_layout is null ? 24 : 29) * _scale,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextAlignment = _layout == PoemLayout.Center ? TextAlignment.Center : TextAlignment.Left
        };
        document.SetResourceReference(FlowDocument.ForegroundProperty, "TextBrush");
        if (content.Markdown is { } markdown)
        {
            if (_readingLayout == ReadingLayout.IndentedParagraphs)
                DrawProse(markdown, content.Lines, document.Blocks);
            else
                Blocks(markdown, document.Blocks);
        }
        else
        {
            Section? stanza = null;
            foreach (Line line in content.Lines)
            {
                if (!IsVisible(line))
                    continue;
                if (_genre != PoemGenre.Ci || string.IsNullOrWhiteSpace(line.Text))
                {
                    DrawLine(line, document.Blocks);
                    stanza = null;
                    continue;
                }
                if (stanza is null)
                {
                    stanza = new Section { Margin = new Thickness(0) };
                    document.Blocks.Add(stanza);
                }
                DrawLine(line, stanza.Blocks);
            }
        }
        return (document, MarkHits(term));
    }

    private bool IsVisible(Line line) =>
        line.Start < _page.End && line.Start + line.Text.Length >= _page.Start ||
        line.Start == _source.Length && _page.End == _source.Length;

    private void DrawProse(MarkdownDocument markdown, IReadOnlyList<Line> lines, BlockCollection output)
    {
        int index = 0;
        foreach (MarkdownBlock block in markdown)
        {
            while (index < lines.Count && lines[index].Start < block.Span.Start && index < block.Line)
                DrawBlank(lines[index++]);
            if (block is ParagraphBlock { Inline: { } inline })
            {
                MarkdownInline? next = inline.FirstChild;
                while (index < lines.Count && lines[index].Start <= block.Span.End)
                {
                    Line line = lines[index++];
                    if (!IsVisible(line))
                        continue;
                    if (inline.FirstChild is LiteralInline literal && literal.NextSibling is null &&
                        literal.Content.Length > LongParagraph)
                    {
                        DrawLongParagraph(output, literal.Content.ToString(), literal.Span.Start, indent: true);
                        continue;
                    }
                    var paragraph = new Paragraph { Margin = new Thickness(0), TextIndent = line.Start < _page.Start ? 0 : 32 * _scale };
                    // Clip render runs to the authored line while keeping their original source offsets and styles.
                    var page = _page;
                    int start = Math.Max(page.Start, line.Start);
                    int end = Math.Min(page.End, line.Start + line.Text.Length);
                    _page = new TextMatch(start, Math.Max(0, end - start));
                    while (next is not null && next.Span.End < start)
                        next = next.NextSibling;
                    if (next is not null)
                        Inlines(inline, paragraph.Inlines, omitBreaks: true, startAt: next);
                    _page = page;
                    if (paragraph.Inlines.Count == 0)
                        paragraph.Inlines.Add(new Run("\u200B"));
                    output.Add(paragraph);
                }
            }
            else
            {
                Blocks([block], output);
                while (index < lines.Count && (index == block.Line || lines[index].Start <= block.Span.End))
                    index++;
            }
        }
        while (index < lines.Count)
            DrawBlank(lines[index++]);

        void DrawBlank(Line line)
        {
            if (IsVisible(line) && string.IsNullOrWhiteSpace(line.Text))
                output.Add(new Paragraph(new Run("\u200B")) { Margin = new Thickness(0) });
        }
    }

    private void DrawLine(Line line, BlockCollection blocks)
    {
        if (_layout is null && line.Markdown is null && line.Text.Length > LongParagraph)
        {
            _input = line.Text;
            _offset = line.Start;
            DrawLongParagraph(blocks, line.Text, 0, _readingLayout == ReadingLayout.IndentedParagraphs);
            return;
        }
        var text = new Paragraph { Margin = new Thickness(_layout == PoemLayout.Indented ? 22 : 0, 0, 0, 0) };
        if (_readingLayout == ReadingLayout.IndentedParagraphs && !string.IsNullOrWhiteSpace(line.Text))
            text.TextIndent = 32 * _scale;
        blocks.Add(text);
        _input = line.Text;
        _offset = line.Start;
        if (line.Code)
        {
            text.FontFamily = new FontFamily("Consolas");
            text.SetResourceReference(TextElement.BackgroundProperty, "HoverBrush");
        }
        if (line.Fence)
        {
            text.Inlines.Add(new Run("\u200B"));
            return;
        }
        if (line.Markdown is null)
        {
            Write(text.Inlines, line.Text.Length == 0 ? "\u200B" : line.Text, 0, line.Text.Length - 1);
            return;
        }

        int leading = line.Text.Length - line.Text.TrimStart(' ', '\t').Length;
        int trailing = line.Text.Length - line.Text.TrimEnd(' ', '\t').Length;
        if (leading > 0)
            Write(text.Inlines, line.Text[..leading], 0, leading - 1);
        _offset += leading;
        _input = line.Text.Substring(leading, line.Text.Length - leading - trailing);
        var leaf = line.Markdown.Descendants().OfType<LeafBlock>().FirstOrDefault();
        if (leaf is HeadingBlock heading)
            FormatHeading(text, heading);
        if (line.Markdown.FirstOrDefault() is ListBlock list)
            text.Inlines.Add(new Run(list.IsOrdered ? $"{list.OrderedStart}. " : "• "));
        if (line.Markdown.FirstOrDefault() is QuoteBlock)
        {
            text.BorderThickness = new Thickness(2, 0, 0, 0);
            text.Padding = new Thickness(7, 0, 0, 0);
            text.SetResourceReference(Paragraph.BorderBrushProperty, "FocusBrush");
        }
        if (leaf is { Inline: { } inline })
            Inlines(inline, text.Inlines);
        else
            Write(text.Inlines, _input, 0, _input.Length - 1);
        _offset -= leading;
        _input = line.Text;
        if (trailing > 0)
            Write(text.Inlines, line.Text[^trailing..], line.Text.Length - trailing, line.Text.Length - 1);
    }

    private void Blocks(IEnumerable<MarkdownBlock> input, BlockCollection output)
    {
        foreach (var block in input)
        {
            if (!OnPage(block.Span.Start, block.Span.End))
                continue;
            switch (block)
            {
                case ListBlock list:
                    var items = new System.Windows.Documents.List
                    {
                        MarkerStyle = list.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                        Margin = new Thickness(8, 0, 0, 8), Padding = new Thickness(20, 0, 0, 0)
                    };
                    if (list.IsOrdered && int.TryParse(list.OrderedStart, out int index))
                        items.StartIndex = Math.Max(1, index);
                    foreach (var item in list.OfType<ListItemBlock>())
                    {
                        var entry = new ListItem();
                        Blocks(item, entry.Blocks);
                        items.ListItems.Add(entry);
                    }
                    output.Add(items);
                    break;
                case QuoteBlock quote:
                    var section = new Section
                    {
                        Margin = new Thickness(0, 1, 0, 10), Padding = new Thickness(11, 0, 0, 0),
                        BorderThickness = new Thickness(3, 0, 0, 0)
                    };
                    section.SetResourceReference(Section.BorderBrushProperty, "FocusBrush");
                    Blocks(quote, section.Blocks);
                    output.Add(section);
                    break;
                case CodeBlock code:
                    var codeText = new Paragraph { FontFamily = new FontFamily("Consolas"), Padding = new Thickness(8) };
                    codeText.SetResourceReference(TextElement.BackgroundProperty, "HoverBrush");
                    for (int i = 0; i < code.Lines.Count; i++)
                    {
                        var slice = code.Lines.Lines[i].Slice;
                        if (!OnPage(slice.Start, slice.End))
                            continue;
                        if (codeText.Inlines.Count > 0)
                            codeText.Inlines.Add(new LineBreak());
                        Write(codeText.Inlines, slice.ToString(), slice.Start, slice.End);
                    }
                    output.Add(codeText);
                    break;
                case ThematicBreakBlock:
                    var rule = new Paragraph(new Run("\u200B"))
                    {
                        BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 0, 0, 10)
                    };
                    rule.SetResourceReference(Paragraph.BorderBrushProperty, "BorderBrush");
                    output.Add(rule);
                    break;
                case LeafBlock { Inline: { } inline } leaf:
                    if (leaf is ParagraphBlock && inline.FirstChild is LiteralInline longLiteral &&
                        longLiteral.NextSibling is null && longLiteral.Content.Length > LongParagraph)
                    {
                        DrawLongParagraph(output, longLiteral.Content.ToString(), longLiteral.Span.Start);
                        break;
                    }
                    var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 9) };
                    if (leaf is HeadingBlock heading)
                        FormatHeading(paragraph, heading);
                    Inlines(inline, paragraph.Inlines);
                    output.Add(paragraph);
                    break;
                case ContainerBlock container:
                    Blocks(container, output);
                    break;
            }
        }
    }

    private void DrawLongParagraph(BlockCollection output, string text, int start, bool indent = false)
    {
        // Bounded layout blocks let WPF scroll through very long source lines.
        for (int from = 0; from < text.Length;)
        {
            int to = Math.Min(text.Length, from + LongParagraph);
            if (to < text.Length && char.IsLowSurrogate(text[to]))
                to--;
            if (OnPage(start + from, start + to - 1))
            {
                var part = new Paragraph { Margin = new Thickness(0, 0, 0, to == text.Length ? 9 : 0) };
                if (indent && from == 0)
                    part.TextIndent = 32 * _scale;
                Write(part.Inlines, text[from..to], start + from, start + to - 1);
                output.Add(part);
            }
            from = to;
        }
    }

    private void FormatHeading(Paragraph paragraph, HeadingBlock heading)
    {
        paragraph.FontSize = Math.Max(17, 28 - (heading.Level - 1) * 2) * _scale;
        paragraph.FontWeight = FontWeights.SemiBold;
        paragraph.LineHeight = Math.Max(double.IsNaN(paragraph.LineHeight) ? 0 : paragraph.LineHeight,
            paragraph.FontSize * 1.32);
    }

    private void Inlines(ContainerInline input, InlineCollection output, bool omitBreaks = false, MarkdownInline? startAt = null)
    {
        for (var inline = startAt ?? input.FirstChild; inline is not null; inline = inline.NextSibling)
        {
            if (omitBreaks && inline.Span.Start >= _page.End)
                break;
            if (!OnPage(inline.Span.Start, inline.Span.End))
                continue;
            switch (inline)
            {
                case LiteralInline literal:
                    Write(output, literal.Content.ToString(), inline.Span.Start, inline.Span.End);
                    break;
                case EmphasisInline emphasis:
                    var span = emphasis.DelimiterCount >= 2 ? (Span)new Bold() : new Italic();
                    Inlines(emphasis, span.Inlines, omitBreaks);
                    output.Add(span);
                    break;
                case LinkInline link:
                    // The document contains only visible text. It has no navigation or image objects.
                    Inlines(link, output, omitBreaks);
                    break;
                case AutolinkInline autoLink:
                    Write(output, autoLink.Url, inline.Span.Start, inline.Span.End);
                    break;
                case CodeInline code:
                    var codeSpan = new Span { FontFamily = new FontFamily("Consolas") };
                    codeSpan.SetResourceReference(TextElement.BackgroundProperty, "HoverBrush");
                    Write(codeSpan.Inlines, code.Content, inline.Span.Start, inline.Span.End);
                    output.Add(codeSpan);
                    break;
                case HtmlEntityInline entity:
                    Write(output, entity.Transcoded.ToString(), inline.Span.Start, inline.Span.End);
                    break;
                case LineBreakInline when omitBreaks:
                    break;
                case LineBreakInline { IsHard: true }:
                    output.Add(new LineBreak());
                    break;
                case LineBreakInline:
                    output.Add(new Run(" "));
                    break;
                case ContainerInline nested:
                    Inlines(nested, output, omitBreaks);
                    break;
            }
        }
    }

    private void Write(InlineCollection output, string text, int start, int end)
    {
        int within = text.Length > 0 && start >= 0 && end < _input.Length && start <= end
            ? _input.AsSpan(start, end - start + 1).IndexOf(text.AsSpan(), StringComparison.Ordinal) : -1;
        if (within < 0)
        {
            if (OnPage(start, end) || start > end)
                output.Add(new Run(text));
            return;
        }
        int absolute = _offset + start + within;
        int from = Math.Max(absolute, _page.Start);
        int to = Math.Min(absolute + text.Length, _page.End);
        if (from >= to)
            return;
        var run = new Run(text[(from - absolute)..(to - absolute)]);
        output.Add(run);
        _runs.Add(new(from, run));
    }

    private bool OnPage(int start, int end) => _offset + start < _page.End && _offset + end >= _page.Start;

    private Run? MarkHits(string term)
    {
        if (term.Length == 0)
            return null;
        var mapped = new Dictionary<SourceRun, List<TextMatch>>();
        var ordered = _runs.OrderBy(run => run.Start).ToArray();
        int runIndex = 0;
        foreach (TextMatch hit in LiteralSearch.Matches(_source, term, _page.Start))
        {
            if (hit.End > _page.End)
                break;
            while (runIndex < ordered.Length && ordered[runIndex].End <= hit.Start)
                runIndex++;
            int end = hit.Start;
            int index = runIndex;
            while (end < hit.End && index < ordered.Length && ordered[index].Start <= end)
                end = Math.Max(end, ordered[index++].End);
            if (end < hit.End)
                continue;
            for (int i = runIndex; i < index; i++)
            {
                SourceRun run = ordered[i];
                int start = Math.Max(hit.Start, run.Start);
                int length = Math.Min(run.End, hit.End) - start;
                if (length <= 0)
                    continue;
                if (!mapped.TryGetValue(run, out var ranges))
                    mapped.Add(run, ranges = []);
                ranges.Add(new(start - run.Start, length));
            }
        }
        Run? first = null;
        foreach (var (item, matches) in mapped)
        {
            string text = item.Run.Text;
            var parent = item.Run.Parent;
            var inlines = parent is Paragraph paragraph ? paragraph.Inlines : ((Span)parent).Inlines;
            int past = 0;
            foreach (TextMatch hit in matches)
            {
                inlines.InsertBefore(item.Run, new Run(text[past..hit.Start]));
                var mark = new Run(text[hit.Start..hit.End]);
                mark.SetResourceReference(TextElement.BackgroundProperty, "SearchMarkBrush");
                mark.SetResourceReference(TextElement.ForegroundProperty, "SearchMarkTextBrush");
                inlines.InsertBefore(item.Run, mark);
                first ??= mark;
                past = hit.End;
            }
            item.Run.Text = text[past..];
        }
        return first;
    }
}
