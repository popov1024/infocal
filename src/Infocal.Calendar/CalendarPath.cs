namespace Infocal.Calendar;

/// <summary>
/// Разбирает путь вида "city/gomel,minsk/category/quiz.ics" на отдельные фильтры.
/// Поддерживает запятую и подчёркивание как разделители значений.
/// </summary>
public static class CalendarPath
{
    public static (string[]? cities, string[]? categories, string[]? types) Parse(string? rest)
    {
        if (string.IsNullOrWhiteSpace(rest))
            return (null, null, null);

        // Strip trailing .ics from the last segment
        rest = rest.TrimEnd('/');
        if (rest.EndsWith(".ics", StringComparison.OrdinalIgnoreCase))
            rest = rest[..^4];

        var segments = rest.Split('/', StringSplitOptions.RemoveEmptyEntries);
        List<string> cities = [with(capacity: segments.Length)];
        List<string> categories = [with(capacity: segments.Length)];
        List<string> types = [with(capacity: segments.Length)];

        for (var i = 0; i < segments.Length; i++)
        {
            var key = segments[i].ToLowerInvariant();
            var values = i + 1 < segments.Length ? segments[i + 1] : null;

            if (values is null) break;

            // Values may be comma or underscore separated
            var slugs = values.Split([',', '_'], StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim().ToLowerInvariant())
                .Where(s => s.Length > 0)
                .ToArray();

            if (slugs.Length == 0) break;

            switch (key)
            {
                case "city":
                    cities.AddRange(slugs);
                    i++;
                    break;
                case "category":
                    categories.AddRange(slugs);
                    i++;
                    break;
                case "type":
                    types.AddRange(slugs);
                    i++;
                    break;
            }
        }

        return (
            cities.Count > 0 ? cities.ToArray() : null,
            categories.Count > 0 ? [.. categories] : null,
            types.Count > 0 ? [.. types] : null
        );
    }
}
