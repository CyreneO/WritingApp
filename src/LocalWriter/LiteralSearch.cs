namespace LocalWriter;

internal readonly record struct TextMatch(int Start, int Length)
{
    internal int End => Start + Length;
}

internal sealed record HighlightedExcerpt(string Text, IReadOnlyList<TextMatch> Ranges);

internal sealed record SearchResult(WorkAddress Address, string Title, HighlightedExcerpt Summary, string Term)
{
    internal string[] Tags { get; init; } = [];
    internal bool OnlyTag { get; init; }
    public bool HasTags => Tags.Length != 0;
    public string Board => WorkAddress.BoardName(Address.Kind);
    public IEnumerable<SearchTag> TagChips => Tags.Select(name => new SearchTag(name, Term));
    public HighlightedExcerpt DisplayTitle
    {
        get
        {
            int first = LiteralSearch.First(Title, Term);
            string text = string.IsNullOrWhiteSpace(Title) && first < 0 ? "无标题作品" : Title;
            return LiteralSearch.Excerpt(text, Term, first);
        }
    }
}

internal sealed record SearchTag(string Name, string Term)
{
    public HighlightedExcerpt Label => LiteralSearch.Excerpt(Name, Term, LiteralSearch.First(Name, Term));
    public System.Windows.Media.Brush Color => new System.Windows.Media.SolidColorBrush(new DiaryDateEvent(Name).ChipColor);
}

internal static class LiteralSearch
{
    internal static int First(string text, string term) => term.Length == 0 ? -1 : text.IndexOf(term, StringComparison.Ordinal);

    internal static IEnumerable<TextMatch> Matches(string text, string term, int start = 0)
    {
        if (term.Length == 0)
            yield break;
        while (start <= text.Length - term.Length)
        {
            int index = text.IndexOf(term, start, StringComparison.Ordinal);
            if (index < 0)
                yield break;
            yield return new TextMatch(index, term.Length);
            start = index + term.Length;
        }
    }

    internal static HighlightedExcerpt Excerpt(string body, string term, int match)
    {
        int start = match < 0 ? 0 : Math.Max(0, match - 28);
        int end = match < 0 ? Math.Min(body.Length, 90) : Math.Min(body.Length, Math.Max(start + 90, match + term.Length));
        if (start > 0 && start < body.Length && char.IsLowSurrogate(body[start]))
            start--;
        if (end < body.Length && char.IsLowSurrogate(body[end]))
            end++;
        string slice = body[start..end];
        string prefix = start > 0 ? "…" : "";
        var ranges = match < 0 ? [] : Matches(slice, term)
            .Select(range => range with { Start = range.Start + prefix.Length }).ToArray();
        // Keep match offsets while making multiline excerpts readable within a result row.
        string display = slice.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
        return new HighlightedExcerpt(prefix + display + (end < body.Length ? "…" : ""), ranges);
    }
}
