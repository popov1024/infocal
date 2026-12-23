namespace Infocal.Scraper;

/// <summary>
/// Quartz job that scrapes WowQuiz schedule for Gomel
/// and pushes events to the Calendar API.
/// </summary>
public class WowQuizJob(
    WowQuizScraperService scraper,
    ScheduleSync sync,
    ILogger<WowQuizJob> logger)
    : IJob
{
    private const string SourceUrl = "https://gomel.wowquiz.ru/schedule";

    public async Task Execute(IJobExecutionContext context)
    {
        logger.LogInformation("🧠 Поиск расписания WowQuiz Гомель...");

        try
        {
            var games = await scraper.GetScheduleAsync(context.CancellationToken);
            if (games.Count == 0)
            {
                logger.LogInformation("⏳ Нет предстоящих игр WowQuiz");
                return;
            }

            logger.LogInformation("📄 Найдено {Count} предстоящих игр", games.Count);

            var payloads = games.Select(game =>
            {
                // Duration: assume 2 hours for quiz games
                var title = game.Theme is { Length: > 0 }
                    ? $"ВАУ КВИЗ: {game.Title} — {game.Theme}"
                    : $"ВАУ КВИЗ: {game.Title}";

                return new EventPayload
                {
                    Summary = title,
                    Description = game.Bar?.Title ?? "",
                    Address = game.Bar?.Address ?? "",
                    City = "gomel",
                    Type = "wow-quiz",
                    Start = game.Date,
                    End = game.Date.AddHours(2),
                    Category = "quiz",
                    SourceUrl = SourceUrl,
                    IsAllDay = false
                };
            }).ToList();

            var outcome = await sync.SyncAsync("wow-quiz", payloads, ct: context.CancellationToken);

            if (outcome.Failed > 0)
                logger.LogWarning("⚠️ WowQuiz: не отправлено событий: {Failed}", outcome.Failed);

            logger.LogInformation("🎉 WowQuiz: {Pushed}/{Total} отправлено, {Failed} ошибок, {Deleted} удалено",
                outcome.Pushed, payloads.Count, outcome.Failed, outcome.Deleted);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Ошибка при скрапинге WowQuiz");
        }
    }
}
