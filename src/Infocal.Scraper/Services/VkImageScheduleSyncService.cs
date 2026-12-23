namespace Infocal.Scraper.Services;

/// <summary>
/// Синхронизирует расписания, опубликованные картинками в VK:
/// скачивает посты, извлекает игры через Vision, объединяет анонсы одной игры
/// и приводит Calendar к результату.
/// </summary>
public class VkImageScheduleSyncService(
    VkScraperService vk,
    VisionService vision,
    CalendarApiClient api,
    ILogger<VkImageScheduleSyncService> logger)
{
    private sealed record VkSource(
        string Domain, string Category, string City, string Type, string TypeDescription);

    // VK pages that publish their schedule as images
    private static readonly VkSource[] Sources =
    [
        new("mindstorm_gomel", "quiz", "Гомель", "mindstorm", "MindStorm"),
    ];

    public async Task RunAsync(CancellationToken ct)
    {
        foreach (var source in Sources)
        {
            logger.LogInformation("📸 Сканирую VK {Domain}...", source.Domain);

            try
            {
                var posts = await vk.GetPhotoPostsAsync(source.Domain, count: 10, ct);
                if (posts.Count == 0)
                {
                    logger.LogInformation("⏳ Нет постов с фото в {Domain}", source.Domain);
                    continue;
                }

                var sourceUrl = $"https://vk.com/{source.Domain}";
                int pushed = 0, failed = 0, skipped = 0;

                // Разовая уборка: группы событий, целиком ушедшие в прошлое
                var cleaned = await DeleteFullyPastGroupsAsync(source.Type, source.Domain, ct);

                // ── Шаг 1: разбор постов через Vision ──
                var schedules = new List<PostSchedule>();

                foreach (var post in posts)
                {
                    if (post._bestPhotoUrl is null) continue;

                    // Год на афишах не печатают — считаем его от даты публикации
                    var postDate = DateTimeOffset.FromUnixTimeSeconds(post.DateUnix).LocalDateTime;

                    var extracted = await vision.AnalyzeImageAsync(
                        post._bestPhotoUrl, post.Text, ct);

                    if (extracted is not { IsSchedule: true } || extracted.Games is not { Count: > 0 })
                    {
                        skipped++;
                        logger.LogDebug("   🖼️ Пост {PostId}: не расписание, пропущен", post.Id);
                        continue;
                    }

                    var games = new List<PostGame>();

                    foreach (var game in extracted.Games)
                    {
                        if (!TryParseDateTime(game.Date, game.Time, postDate, out var start))
                        {
                            logger.LogWarning("   ⚠️ Невалидная дата: {Date} {Time}", game.Date, game.Time);
                            failed++;
                            continue;
                        }

                        var title = string.IsNullOrWhiteSpace(game.Title)
                            ? source.TypeDescription
                            : game.Title;

                        if (start < DateTime.Today)
                        {
                            skipped++;
                            logger.LogDebug("   ⏭️ Прошедшая игра пропущена: {Date:dd.MM.yyyy HH:mm} {Title}",
                                start, title);
                            continue;
                        }

                        games.Add(new PostGame(
                            start, title, game.Venue, game.Address,
                            string.IsNullOrWhiteSpace(extracted.City) ? source.City : extracted.City));
                    }

                    if (games.Count == 0)
                        continue;

                    schedules.Add(new PostSchedule(
                        $"{sourceUrl}?w=wall{post.OwnerId}_{post.Id}", postDate, games));
                }

                // ── Шаг 2: объединение постов ──
                // Напоминание, анонс регистрации и афиша месяца — про одну игру.
                // Сводим их в одно событие: данные с разных афиш, ссылки — в описании.
                var mergedGames = VkScheduleDedup.Merge(schedules);
                var announcedTwice = mergedGames.Sum(g => g.Sources.Count - 1);

                // ── Шаг 3: публикация объединённых игр ──
                // Upsert идёт по паре (sourceUrl, start), поэтому дубликаты не появляются
                foreach (var game in mergedGames)
                {
                    var payload = new EventPayload
                    {
                        Summary = game.Title,
                        Description = BuildDescription(game),
                        Address = game.Address ?? "",
                        City = game.City,
                        Type = source.Type,
                        Start = game.Start,
                        End = game.Start.AddHours(2),
                        Category = source.Category,
                        SourceUrl = game.SourceUrl,
                        IsAllDay = false
                    };

                    if (await api.UpsertAsync(payload, ct))
                    {
                        pushed++;
                        logger.LogInformation("   ✅ {Date:dd.MM HH:mm} {Title}{Merged}",
                            game.Start, game.Title,
                            game.Sources.Count > 1 ? $" (объединено анонсов: {game.Sources.Count})" : "");
                    }
                    else
                    {
                        failed++;
                        logger.LogWarning("   ❌ {Date:dd.MM HH:mm} — не удалось отправить событие",
                            game.Start);
                    }
                }

                // ── Шаг 4: уборка лишнего и устаревшего ──
                // Дубли могли остаться с прошлых запусков или от постов, которые Vision сейчас не разбирает;
                // перенесённые и отменённые игры тоже надо убрать.
                var removed = await CleanupPublishedEventsAsync(
                    source.Type, mergedGames, schedules, ct);

                logger.LogInformation(
                    "🎉 VK {Domain}: {Pushed} отправлено, {Failed} ошибок, {Skipped} пропущено, {Merged} анонсов объединено, {Removed} событий убрано, {Cleaned} устаревших групп убрано",
                    source.Domain, pushed, failed, skipped, announcedTwice, removed, cleaned);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Ошибка обработки VK {Domain}", source.Domain);
            }
        }
    }

    // ── Описание объединённого события ──

    /// <summary>
    /// Площадка плюс ссылки на остальные посты с этой же игрой. Ссылка основного поста
    /// не дублируется: Calendar сам добавляет SourceUrl в описание при выгрузке в .ics.
    /// </summary>
    private static string BuildDescription(MergedGame game)
    {
        var lines = new List<string>();

        if (!string.IsNullOrWhiteSpace(game.Venue))
            lines.Add(game.Venue);

        var otherAnnouncements = game.Sources
            .Where(url => !string.Equals(url, game.SourceUrl, StringComparison.Ordinal))
            .ToList();

        if (otherAnnouncements.Count > 0)
        {
            lines.Add("Игра анонсирована также:");
            lines.AddRange(otherAnnouncements);
        }

        return string.Join("\n", lines);
    }

    // ── Уборка опубликованных событий ──

    /// <summary>
    /// Удаляет уже лежащие в Calendar события, которых больше нет в объединённом расписании:
    /// дубли одной игры из разных постов, перенесённые и убранные из афиши игры.
    /// Сбой уборки не блокирует публикацию.
    /// </summary>
    private async Task<int> CleanupPublishedEventsAsync(
        string type,
        List<MergedGame> games,
        List<PostSchedule> schedules,
        CancellationToken ct)
    {
        var removed = 0;

        var existing = await api.GetByTypeAsync(type, ct);
        if (existing is null)
        {
            logger.LogWarning("VK {Type}: не удалось прочитать события для уборки", type);
            return removed;
        }

        var owners = games.ToDictionary(g => g.Start, g => g.SourceUrl);
        var analyzed = schedules.Select(s => s.SourceUrl).ToHashSet(StringComparer.Ordinal);

        foreach (var group in existing.GroupBy(e => e.Start))
        {
            List<EventResponse> stale;

            if (owners.TryGetValue(group.Key, out var owner))
            {
                // Дубли одной игры из разных постов: остаётся владелец объединённого события
                stale = group
                    .Where(e => !string.Equals(e.SourceUrl, owner, StringComparison.Ordinal))
                    .ToList();
            }
            else if (group.Count() > 1)
            {
                // Объединённого анонса нет (посты уже не разбираются) — схлопываем до самого свежего
                var keeper = group.OrderByDescending(e => VkScheduleDedup.PostIdFromSourceUrl(e.SourceUrl)).First();
                stale = group.Where(e => e != keeper).ToList();
            }
            else
            {
                // Пост перечитан, а игры в нём больше нет — событие устарело
                var single = group.Single();
                stale = analyzed.Contains(single.SourceUrl ?? "") ? [single] : [];
            }

            foreach (var ev in stale)
            {
                // Удаляем по одному событию: у поста могут быть и другие, не дублирующиеся игры
                if (await api.DeleteByIdAsync(ev.Id, ct))
                {
                    removed++;
                    logger.LogInformation("   🧹 Убрано {Date:dd.MM HH:mm} {SourceUrl}",
                        ev.Start, ev.SourceUrl);
                }
            }
        }

        return removed;
    }

    /// <summary>
    /// Разовая уборка: удаляет группы событий (по одному sourceUrl),
    /// у которых все начала раньше сегодняшнего дня. Сбой уборки не блокирует публикацию.
    /// Возвращает число удалённых групп.
    /// </summary>
    private async Task<int> DeleteFullyPastGroupsAsync(string type, string domainPrefix, CancellationToken ct)
    {
        var cleaned = 0;

        var existing = await api.GetByTypeAsync(type, ct);
        if (existing is null)
        {
            logger.LogWarning("VK {Domain}: не удалось прочитать события типа {Type}",
                domainPrefix, type);
            return cleaned;
        }

        var prefix = $"https://vk.com/{domainPrefix}";
        var today = DateTime.Today;

        var pastGroups = existing
            .Where(e => e.SourceUrl?.StartsWith(prefix, StringComparison.Ordinal) == true)
            .GroupBy(e => e.SourceUrl!, StringComparer.Ordinal)
            .Where(g => g.All(e => e.Start < today))
            .Select(g => g.Key);

        foreach (var url in pastGroups)
        {
            if (await api.DeleteBySourceAsync(url, ct))
            {
                cleaned++;
                logger.LogInformation("   🧹 Удалена прошедшая группа: {SourceUrl}", url);
            }
        }

        return cleaned;
    }

    // ── Разбор дат ──

    /// <summary>
    /// Разбирает дату и время из ответа Vision. Года в тексте поста и на афише нет,
    /// поэтому он берётся от даты публикации: если месяц игры ещё не наступил на момент
    /// поста, значит речь про следующий год.
    /// </summary>
    private bool TryParseDateTime(string? date, string? time, DateTime postDate, out DateTime result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(date)) return false;

        var dt = date.Trim();
        var tm = time?.Trim() ?? "19:00";

        if (!DateTime.TryParse($"{dt} {tm}", out result) && !DateTime.TryParse($"{dt}T{tm}:00", out result))
            return false;

        var expectedYear = DateParser.InferYear(result.Month, postDate);

        if (result.Year == expectedYear) return true;

        try
        {
            var fixedDate = new DateTime(expectedYear, result.Month, result.Day, result.Hour, result.Minute,
                0, DateTimeKind.Unspecified);
            logger.LogInformation("   📅 Год исправлен: {Raw} → {Fixed} (пост от {PostDate:dd.MM.yyyy})",
                result.ToString("yyyy-MM-dd"), fixedDate.ToString("yyyy-MM-dd"), postDate);
            result = fixedDate;
        }
        catch (ArgumentOutOfRangeException)
        {
            logger.LogWarning("   ⚠️ Год не исправлен: {Raw} → {Year} (несуществующая дата)",
                result.ToString("yyyy-MM-dd"), expectedYear);
        }

        return true;
    }
}
