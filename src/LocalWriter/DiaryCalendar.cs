using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Media;

namespace LocalWriter;

internal readonly record struct DiaryDateRange(DateOnly First, DateOnly Last, bool HasOnlyFutureDiaries = false)
{
    internal bool Contains(DateOnly day) => day >= First && day <= Last;
    internal DateOnly Clamp(DateOnly day) => day < First ? First : day > Last ? Last : day;
}

internal sealed record DiaryDateEvent(string Name, bool IsSystem = false)
{
    public string Display => IsSystem ? $"{Name} · 系统节日" : Name;

    internal string Initial
    {
        get
        {
            var elements = StringInfo.GetTextElementEnumerator(Name);
            while (elements.MoveNext())
            {
                string element = elements.GetTextElement();
                if (element.EnumerateRunes().Any(rune => !Rune.IsWhiteSpace(rune) &&
                    Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format)))
                    return element;
            }
            return "";
        }
    }

    internal Color ChipColor
    {
        get
        {
            // FNV-1a over NFC text keeps the palette stable across processes and backups.
            uint hash = 2166136261;
            foreach (char ch in Name.Trim().Normalize(NormalizationForm.FormC))
                hash = unchecked((hash ^ ch) * 16777619);
            int index = (int)(hash % (uint)ColorsByLabel.GetLength(0));
            return Color.FromRgb(ColorsByLabel[index, 0], ColorsByLabel[index, 1], ColorsByLabel[index, 2]);
        }
    }

    private static readonly byte[,] ColorsByLabel =
    {
        { 83, 155, 224 }, { 237, 116, 126 }, { 62, 173, 141 }, { 218, 154, 63 },
        { 170, 130, 227 }, { 218, 118, 171 }, { 77, 166, 189 }, { 169, 163, 79 },
        { 224, 128, 73 }, { 133, 160, 225 }, { 117, 177, 99 }, { 193, 131, 103 }
    };
}

internal readonly record struct LunarDate(int Year, int Month, int Day, bool Leap = false)
{
    private static readonly string[] Months = ["正", "二", "三", "四", "五", "六", "七", "八", "九", "十", "十一", "腊"];
    private static readonly string[] Days = ["初一", "初二", "初三", "初四", "初五", "初六", "初七", "初八", "初九", "初十",
        "十一", "十二", "十三", "十四", "十五", "十六", "十七", "十八", "十九", "二十",
        "廿一", "廿二", "廿三", "廿四", "廿五", "廿六", "廿七", "廿八", "廿九", "三十"];
    public override string ToString() => $"农历 {Year} 年{(Leap ? "闰" : "")}{Months[Month - 1]}月{Days[Day - 1]}";
}

internal sealed class DiaryCalendar
{
    internal const int FirstVerifiedYear = 1901;
    internal const int LastVerifiedYear = 2100;
    private static readonly string QingmingDays = ReadQingmingDays();
    private readonly ChineseLunisolarCalendar _lunar = new();
    private readonly Dictionary<int, ILookup<DateOnly, DiaryDateEvent>> _festivals = [];

    internal LunarDate? Lunar(DateOnly day)
    {
        var date = day.ToDateTime(TimeOnly.MinValue);
        if (date < _lunar.MinSupportedDateTime)
        {
            if (day.Year != FirstVerifiedYear)
                return null;
            // HKO's 1901 table supplies the days before .NET's first supported lunar new year.
            var twelfthMonth = new DateOnly(1901, 1, 20);
            return day < twelfthMonth ? new(1900, 11, day.Day + 10)
                : new(1900, 12, day.DayNumber - twelfthMonth.DayNumber + 1);
        }
        if (date > _lunar.MaxSupportedDateTime)
            return null;
        int year = _lunar.GetYear(date);
        int number = _lunar.GetMonth(date);
        int leap = _lunar.GetLeapMonth(year);
        return new(year, leap != 0 && number >= leap ? number - 1 : number, _lunar.GetDayOfMonth(date), number == leap);
    }

    internal IEnumerable<DiaryDateEvent> Festivals(DateOnly day)
    {
        if (!_festivals.TryGetValue(day.Year, out var year))
        {
            year = YearEvents(day.Year).ToLookup(item => item.Date, item => new DiaryDateEvent(item.Name, IsSystem: true));
            _festivals.Add(day.Year, year);
        }
        return year[day];
    }

    private IEnumerable<(DateOnly Date, string Name)> YearEvents(int year)
    {
        yield return (new(year, 1, 1), "元旦");
        yield return (new(year, 5, 1), "劳动节");
        yield return (new(year, 10, 1), "国庆节");
        yield return (NthSunday(year, 5, 2), "母亲节");
        yield return (NthSunday(year, 6, 3), "父亲节");
        if (year is >= FirstVerifiedYear and <= LastVerifiedYear)
            yield return (new(year, 4, QingmingDays[year - FirstVerifiedYear] - '0'), "清明节");
        if (year < FirstVerifiedYear || year > _lunar.MaxSupportedDateTime.Year)
            yield break;
        var date = new DateOnly(year, 1, 1);
        int days = DateTime.IsLeapYear(year) ? 366 : 365;
        for (int i = 0; i < days; i++)
        {
            var day = date.AddDays(i);
            if (Lunar(day) is not { Leap: false } lunar)
                continue;
            if (lunar is { Month: 1, Day: 1 })
            {
                yield return (day.AddDays(-1), "除夕");
                yield return (day, "大年初一");
            }
            else if (lunar is { Month: 5, Day: 5 })
                yield return (day, "端午节");
            else if (lunar is { Month: 8, Day: 15 })
                yield return (day, "中秋节");
        }
    }

    private static DateOnly NthSunday(int year, int month, int ordinal)
    {
        var first = new DateOnly(year, month, 1);
        return first.AddDays((7 - (int)first.DayOfWeek) % 7 + (ordinal - 1) * 7);
    }

    private static string ReadQingmingDays()
    {
        using var source = typeof(DiaryCalendar).Assembly.GetManifestResourceStream("LocalWriter.CalendarData.Qingming.txt")
            ?? throw new InvalidOperationException("缺少离线清明日期表。");
        using var reader = new StreamReader(source, Encoding.ASCII);
        string days = string.Concat(reader.ReadToEnd().Where(c => !char.IsWhiteSpace(c)));
        if (days.Length != LastVerifiedYear - FirstVerifiedYear + 1 || days.Any(c => c is < '4' or > '6'))
            throw new InvalidOperationException("离线清明日期表无效。");
        return days;
    }
}
