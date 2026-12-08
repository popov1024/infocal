using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Infocal.Scraper;

/// <summary>
/// Generic scraper for schedules published as images on VK pages.
/// Downloads each post image and extracts the schedule via DeepSeek Vision
/// (deepseek-flash), then pushes events to the Calendar API.
/// Одну игру часто анонсируют несколько постов — они объединяются в одно событие,
/// а ссылки на все объявления попадают в описание.
/// Add a new source by extending <see cref="Sources"/>.
/// </summary>
public class VkImageScheduleJob : IJob
{
    private readonly VkScraperService _vk;
    private readonly VisionService _vision;
    private readonly HttpClient _apiHttp;
    private readonly ILogger<VkImageScheduleJob> _logger;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly JsonSerializerOptions ReadOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed record VkSource(
        string Domain, string Category, string City, string Type, string TypeDescription);

    private sealed record ExistingEvent(Guid Id, string? SourceUrl, DateTime Start);

    // VK pages that publish their schedule as images
    private static readonly VkSource[] Sources =
    [
        new("mindstorm_gomel", "quiz", "Гомель", "mindstorm", "MindStorm"),
    ];

    public VkImageScheduleJob(
        VkScraperService vk, VisionService vision,
        IHttpClientFactory httpFactory, ILogger<VkImageScheduleJob> logger)
    {
        _vk = vk;
        _vision = vision;
        _apiHttp = httpFactory.CreateClient("CalendarApi");
        _logger = logger;
    }

    public async Task Execute(IJobExecutionContext context)
    {
        foreach (var source in Sources)
        {
            _logger.LogInformation("📸 Сканирую VK {Domain}...", source.Domain);

            try
            {
                var posts = await _vk.GetPhotoPostsAsync(source.Domain, count: 10, context.CancellationToken);
                if (posts.Count == 0)
                {
                    _logger.LogInformation("⏳ Нет постов с фото в {Domain}", source.Domain);
                    continue;
                }

                var sourceUrl = $"https://vk.com/{source.Domain}";
                int pushed = 0, failed = 0, skipped = 0;

                // Разовая уборка: группы событий, целиком ушедшие в прошлое
                var cleaned = await DeleteFullyPastGroupsAsync(
                    source.Type, source.Domain, context.CancellationToken);

                // ── Шаг 1: разбор постов через Vision ──
                var schedules = new List<PostSchedule>();

                foreach (var post in posts)
                {
                    if (post._bestPhotoUrl is null) continue;

                    // Год на афишах не печатают — считаем его от даты публикации
                    var postDate = DateTimeOffset.FromUnixTimeSeconds(post.DateUnix).LocalDateTime;

                    var extracted = await _vision.AnalyzeImageAsync(
                        post._bestPhotoUrl, post.Text, context.CancellationToken);

                    if (extracted is not { IsSchedule: true } || extracted.Games is not { Count: > 0 })
                    {
                        skipped++;
                        _logger.LogDebug("   🖼️ Пост {PostId}: не расписание, пропущен", post.Id);
                        continue;
                    }

                    var games = new List<PostGame>();

                    foreach (var game in extracted.Games)
                    {
                        if (!TryParseDateTime(game.Date, game.Time, postDate, out var start))
                        {
                            _logger.LogWarning("   ⚠️ Невалидная дата: {Date} {Time}", game.Date, game.Time);
                            failed++;
                            continue;
                        }

                        var title = string.IsNullOrWhiteSpace(game.Title)
                            ? source.TypeDescription
                            : game.Title;

                        if (start < DateTime.Today)
                        {
                            skipped++;
                            _logger.LogDebug("   ⏭️ Прошедшая игра пропущена: {Date:dd.MM.yyyy HH:mm} {Title}",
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
                    try
                    {
                        var payload = new
                        {
                            summary = game.Title,
                            description = BuildDescription(game),
                            address = game.Address ?? "",
                            city = game.City,
                            type = source.Type,
                            typeDescription = source.TypeDescription,
                            start = game.Start,
                            end = game.Start.AddHours(2),
                            category = source.Category,
                            sourceUrl = game.SourceUrl,
                            isAllDay = false
                        };

                        var json = JsonSerializer.Serialize(payload, JsonOpts);
                        using var content = new StringContent(json, Encoding.UTF8, "application/json");
                        using var resp = await _apiHttp.PostAsync("/events", content, context.CancellationToken);

                        if (resp.IsSuccessStatusCode)
                        {
                            pushed++;
                            _logger.LogInformation("   ✅ {Date:dd.MM HH:mm} {Title}{Merged}",
                                game.Start, game.Title,
                                game.Sources.Count > 1 ? $" (объединено анонсов: {game.Sources.Count})" : "");
                        }
                        else
                        {
                            failed++;
                            var body = await resp.Content.ReadAsStringAsync(context.CancellationToken);
                            _logger.LogWarning("   ❌ {Date:dd.MM HH:mm} HTTP {Status}: {Body}",
                                game.Start, (int)resp.StatusCode, body);
                        }
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        _logger.LogWarning(ex, "   ⚡ Ошибка отправки события");
                    }
                }

                // ── Шаг 4: уборка лишнего и устаревшего ──
                // Дубли могли остаться с прошлых запусков или от постов, которые Vision сейчас не разбирает;
                // перенесённые и отменённые игры тоже надо убрать.
                var removed = await CleanupPublishedEventsAsync(
                    source.Type, mergedGames, schedules, context.CancellationToken);

                _logger.LogInformation(
                    "🎉 VK {Domain}: {Pushed} отправлено, {Failed} ошибок, {Skipped} пропущено, {Merged} анонсов объединено, {Removed} событий убрано, {Cleaned} устаревших групп убрано",
                    source.Domain, pushed, failed, skipped, announcedTwice, removed, cleaned);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Ошибка обработки VK {Domain}", source.Domain);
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

        var existing = await LoadExistingEventsAsync(type, ct);
        if (existing is null)
        {
            _logger.LogWarning("VK {Type}: не удалось прочитать события для уборки", type);
            return removed;
        }

        var owners = games.ToDictionary(g => g.Start, g => g.SourceUrl);
        var analyzed = schedules.Select(s => s.SourceUrl).ToHashSet(StringComparer.Ordinal);

        foreach (var group in existing.GroupBy(e => e.Start))
        {
            List<ExistingEvent> stale;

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
                try
                {
                    // Удаляем по одному событию: у поста могут быть и другие, не дублирующиеся игры
                    using var del = await _apiHttp.DeleteAsync($"/events/{ev.Id}", ct);

                    if (del.IsSuccessStatusCode)
                    {
                        removed++;
                        _logger.LogInformation("   🧹 Убрано {Date:dd.MM HH:mm} {SourceUrl}",
                            ev.Start, ev.SourceUrl);
                    }
                    else
                    {
                        _logger.LogWarning("   ⚠️ Удаление {SourceUrl} — HTTP {Status}",
                            ev.SourceUrl, (int)del.StatusCode);
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
                {
                    _logger.LogWarning(ex, "   ⚡ Не удалось удалить событие {SourceUrl}", ev.SourceUrl);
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

        try
        {
            var existing = await LoadExistingEventsAsync(type, ct);
            if (existing is null)
            {
                _logger.LogWarning("VK {Domain}: не удалось прочитать события типа {Type}",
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
                try
                {
                    using var del = await _apiHttp.DeleteAsync(
                        $"/events/by-source?sourceUrl={Uri.EscapeDataString(url)}", ct);

                    if (del.IsSuccessStatusCode)
                    {
                        cleaned++;
                        _logger.LogInformation("   🧹 Удалена прошедшая группа: {SourceUrl}", url);
                    }
                    else
                    {
                        _logger.LogWarning("   ⚠️ Удаление {SourceUrl} — HTTP {Status}", url, (int)del.StatusCode);
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
                {
                    _logger.LogWarning(ex, "   ⚡ Не удалось удалить группу {SourceUrl}", url);
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or JsonException)
        {
            _logger.LogWarning(ex, "VK {Domain}: уборка прошедших событий прервана", domainPrefix);
        }

        return cleaned;
    }

    /// <summary>События типа из Calendar. null — прочитать не удалось.</summary>
    private async Task<List<ExistingEvent>?> LoadExistingEventsAsync(string type, CancellationToken ct)
    {
        try
        {
            using var resp = await _apiHttp.GetAsync($"/events?type={Uri.EscapeDataString(type)}", ct);
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogWarning("VK {Type}: чтение событий — HTTP {Status}", type, (int)resp.StatusCode);
                return null;
            }

            var body = await resp.Content.ReadAsStringAsync(ct);
            return JsonSerializer.Deserialize<List<ExistingEvent>>(body, ReadOpts) ?? [];
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or JsonException)
        {
            _logger.LogWarning(ex, "VK {Type}: не удалось прочитать события", type);
            return null;
        }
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

        var expectedYear = postDate.Year;
        if (result.Month < postDate.Month) expectedYear++;

        if (result.Year == expectedYear) return true;

        try
        {
            var fixedDate = new DateTime(expectedYear, result.Month, result.Day, result.Hour, result.Minute,
                0, DateTimeKind.Unspecified);
            _logger.LogInformation("   📅 Год исправлен: {Raw} → {Fixed} (пост от {PostDate:dd.MM.yyyy})",
                result.ToString("yyyy-MM-dd"), fixedDate.ToString("yyyy-MM-dd"), postDate);
            result = fixedDate;
        }
        catch (ArgumentOutOfRangeException)
        {
            _logger.LogWarning("   ⚠️ Год не исправлен: {Raw} → {Year} (несуществующая дата)",
                result.ToString("yyyy-MM-dd"), expectedYear);
        }

        return true;
    }
}
