// ── Единое правило времени для всех источников ──
// Все расписания публикуются в местном времени площадки без смещения (Минск, UTC+3),
// поэтому даты создаются как DateTimeKind.Unspecified и не конвертируются в UTC.

namespace Infocal.Scraper.Services;

/// <summary>
/// Parses Russian date strings from the scraped sources.
/// </summary>
public static class DateParser
{
    /// <summary>
    /// Разбирает название месяца по первым трём буквам: «ноября», «ноя», «Ноябрь».
    /// </summary>
    public static int? MonthFromName(string name)
    {
        name = name.Trim();
        if (name.Length < 3)
            return null;

        return name[..3].ToLowerInvariant() switch
        {
            "янв" => 1,
            "фев" => 2,
            "мар" => 3,
            "апр" => 4,
            "май" or "мая" => 5,
            "июн" => 6,
            "июл" => 7,
            "авг" => 8,
            "сен" => 9,
            "окт" => 10,
            "ноя" => 11,
            "дек" => 12,
            _ => null
        };
    }

    /// <summary>
    /// Год для даты без года относительно опорной даты: месяц ещё не наступил
    /// на момент публикации — значит речь про следующий год.
    /// </summary>
    public static int InferYear(int month, DateTime reference)
        => month < reference.Month ? reference.Year + 1 : reference.Year;

    /// <summary>
    /// Год для монотонно возрастающего списка дат без года: если месяц пошёл назад,
    /// список перешёл на следующий год.
    /// </summary>
    public static int AdvanceYear(int month, ref int previousMonth, ref int year)
    {
        if (month < previousMonth)
            year++;
        previousMonth = month;
        return year;
    }

    /// <summary>
    /// Parse a full date like "29 июня 2026" → DateTime
    /// </summary>
    public static DateTime? ParseFullDate(ReadOnlySpan<char> text)
    {
        // "29 июня 2026"
        text = text.Trim();
        var parts = text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null;

        if (!int.TryParse(parts[0], out var day)) return null;
        var month = MonthFromName(parts[1]);
        if (month is null) return null;

        int year = DateTime.UtcNow.Year; // default to current year
        if (parts.Length >= 3 && int.TryParse(parts[2], out var parsedYear))
            year = parsedYear;

        try { return new DateTime(year, month.Value, day, 0, 0, 0, DateTimeKind.Unspecified); }
        catch { return null; }
    }

    /// <summary>
    /// Parse schedule line like "1 июля (среда): 20:00 - 20:45." or
    /// "19 июля (воскресенье): 14:00 - 14:45, 20:00 - 20:45."
    /// Returns one entry per time slot.
    /// </summary>
    public static List<(int day, int month, TimeSpan start, TimeSpan end)> ParseScheduleLine(string line)
    {
        // "1 июля (среда): 20:00 - 20:45."
        // "19 июля (воскресенье): 14:00 - 14:45, 20:00 - 20:45."
        line = line.Trim().TrimEnd('.');

        var colonIdx = line.IndexOf(':');
        if (colonIdx < 0) return [];

        var leftPart = line[..colonIdx].Trim();  // "1 июля (среда)"
        var rightPart = line[(colonIdx + 1)..].Trim(); // "20:00 - 20:45" or "14:00 - 14:45, 20:00 - 20:45"

        // Parse left: day + month (ignore day-of-week in parens)
        var parenIdx = leftPart.IndexOf('(');
        if (parenIdx >= 0) leftPart = leftPart[..parenIdx].Trim();

        var leftParts = leftPart.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (leftParts.Length < 2
            || !int.TryParse(leftParts[0], out var day)
            || MonthFromName(leftParts[1]) is not { } month)
        {
            return [];
        }

        // Parse right: split by comma first (handles multiple ranges), then by dash
        var ranges = rightPart.Split(',', StringSplitOptions.TrimEntries);
        var result = new List<(int day, int month, TimeSpan start, TimeSpan end)>();

        foreach (var range in ranges)
        {
            var timeParts = range.Split('-', StringSplitOptions.TrimEntries);
            if (timeParts.Length != 2) continue;
            if (!TimeSpan.TryParse(timeParts[0], out var start)) continue;
            if (!TimeSpan.TryParse(timeParts[1], out var end)) continue;
            result.Add((day, month, start, end));
        }

        return result;
    }
}
