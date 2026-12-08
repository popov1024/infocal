namespace Infocal.Scraper.Services;

/// <summary>Игра, распознанная в одном посте VK.</summary>
public sealed record PostGame(DateTime Start, string Title, string? Venue, string? Address, string City);

/// <summary>Афиша одного поста: игры и дата публикации.</summary>
public sealed record PostSchedule(string SourceUrl, DateTime PostDate, IReadOnlyList<PostGame> Games);

/// <summary>
/// Одна игра, объединённая по всем постам: поля собраны с разных афиш (самое свежее объявление
/// в приоритете), <see cref="Sources"/> — ссылки на все посты, где игра была анонсирована.
/// </summary>
public sealed record MergedGame(
    DateTime Start,
    string Title,
    string? Venue,
    string? Address,
    string City,
    string SourceUrl,
    IReadOnlyList<string> Sources);

/// <summary>
/// Одну и ту же игру в VK часто анонсируют несколько постов: афиша месяца, анонс регистрации,
/// напоминание. Для Calendar это одна игра, поэтому посты объединяются по дате-времени,
/// а ссылки на все объявления попадают в описание события.
/// </summary>
public static class VkScheduleDedup
{
    /// <summary>
    /// Сводит игры из всех постов источника в одну игру на каждую дату-время.
    /// Владелец (источник данных по умолчанию) — самый свежий пост; пустые поля
    /// заполняются из остальных объявлений.
    /// </summary>
    public static List<MergedGame> Merge(IEnumerable<PostSchedule> schedules)
    {
        var candidates = schedules
            .SelectMany(schedule => schedule.Games.Select(game => (Schedule: schedule, Game: game)))
            .GroupBy(x => x.Game.Start);

        var merged = new List<MergedGame>(candidates.Count());

        foreach (var group in candidates.OrderBy(g => g.Key))
        {
            // Самый свежий пост — владелец события и основной источник данных
            var ordered = group
                .OrderByDescending(x => x.Schedule.PostDate)
                .ThenByDescending(x => PostIdFromSourceUrl(x.Schedule.SourceUrl))
                .ToList();

            var owner = ordered[0];

            merged.Add(new MergedGame(
                Start: group.Key,
                Title: FirstFilled(ordered, x => x.Game.Title) ?? owner.Game.Title,
                Venue: FirstFilled(ordered, x => x.Game.Venue),
                Address: FirstFilled(ordered, x => x.Game.Address),
                City: FirstFilled(ordered, x => x.Game.City) ?? owner.Game.City,
                SourceUrl: owner.Schedule.SourceUrl,
                Sources: ordered
                    .Select(x => x.Schedule.SourceUrl)
                    .Distinct(StringComparer.Ordinal)
                    .ToList()));
        }

        return merged;
    }

    /// <summary>
    /// Номер поста из SourceUrl вида «https://vk.com/mindstorm_gomel?w=wall-154010725_18822».
    /// Нужен, чтобы при равных датах публикации оставить более свежее объявление.
    /// </summary>
    public static int PostIdFromSourceUrl(string? sourceUrl)
    {
        if (string.IsNullOrWhiteSpace(sourceUrl))
            return 0;

        var underscore = sourceUrl.LastIndexOf('_');
        if (underscore < 0)
            return 0;

        var digits = sourceUrl[(underscore + 1)..].TakeWhile(char.IsAsciiDigit).ToArray();
        return digits.Length > 0 && int.TryParse(digits, out var id) ? id : 0;
    }

    private static string? FirstFilled<T>(
        List<T> items, Func<T, string?> selector)
    {
        foreach (var item in items)
        {
            var value = selector(item)?.Trim();
            if (!string.IsNullOrEmpty(value))
                return value;
        }

        return null;
    }
}
