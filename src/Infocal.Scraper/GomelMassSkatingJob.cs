namespace Infocal.Scraper;

/// <summary>
/// Quartz job that scrapes the Gomel ice palace mass skating schedule
/// and pushes events to the Calendar API.
/// </summary>
public class GomelMassSkatingJob(
    GomelMassSkatingScraperService scraper,
    ScheduleSync sync,
    ILogger<GomelMassSkatingJob> logger)
    : IJob
{
    public async Task Execute(IJobExecutionContext context)
    {
        logger.LogInformation("🔍 Поиск расписания массовых катаний Гомельского ледового дворца...");

        try
        {
            // Step 1: discover the latest schedule post URL
            var posts = await scraper.DiscoverSchedulePostsAsync(context.CancellationToken);
            if (posts.Count == 0)
            {
                logger.LogInformation("⏳ Расписание ещё не опубликовано");
                return;
            }

            var (url, title) = posts[0];
            logger.LogInformation("📄 Новый пост: {Title} ({Url})", title, url);

            // Step 2: parse
            var events = await scraper.ParseSchedulePostAsync(url, context.CancellationToken);
            if (events.Count == 0)
            {
                logger.LogWarning("❌ Не удалось извлечь события из поста");
                return;
            }

            var payloads = events.Select(ev => new EventPayload
            {
                Summary = ev.Title,
                Description = ev.Location,
                Address = ev.Address,
                City = "gomel",
                Type = "ice-palace",
                Start = ev.Start,
                End = ev.End,
                Category = "mass-skating",
                SourceUrl = url,
                IsAllDay = false
            }).ToList();

            var outcome = await sync.SyncAsync("ice-palace", payloads, ct: context.CancellationToken);

            if (outcome.Failed > 0)
                logger.LogWarning("⚠️  Не отправлено событий: {Failed}. Будет повторная попытка по расписанию.", outcome.Failed);

            logger.LogInformation("🎉 Готово! {Pushed}/{Total} отправлено, {Failed} ошибок, {Deleted} удалено",
                outcome.Pushed, payloads.Count, outcome.Failed, outcome.Deleted);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Ошибка при скрапинге");
        }
    }
}
