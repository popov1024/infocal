namespace Infocal.Scraper;

/// <summary>
/// Quartz job that scrapes MozgoBoynya (Мозгобойня) schedule for Gomel
/// and pushes events to the Calendar API.
/// </summary>
public class MozgoBoynyaJob(
    MozgoBoynyaScraperService scraper,
    ScheduleSync sync,
    ILogger<MozgoBoynyaJob> logger)
    : IJob
{
    private const string SourceUrl = "https://gom.mzgb.by";

    public async Task Execute(IJobExecutionContext context)
    {
        logger.LogInformation("🧠 Поиск расписания Мозгобойни Гомель...");

        try
        {
            var games = await scraper.GetScheduleAsync(context.CancellationToken);
            if (games.Count == 0)
            {
                logger.LogInformation("⏳ Нет предстоящих игр Мозгобойни");
                return;
            }

            logger.LogInformation("📄 Найдено {Count} игр", games.Count);

            var payloads = new List<EventPayload>();
            foreach (var game in games)
            {
                var start = game.GetStartLocal();
                var end = game.GetEndLocal();

                if (start is null)
                {
                    logger.LogWarning("   ⚠️ Пропуск игры #{Id}: не удалось разобрать дату/время (date={Date}, time={Time})",
                        game.Id, game.CalendarDate, game.EventTime);
                    continue;
                }

                var gameName = game.Game?.Name ?? "";
                var isMusic = game.Game?.TypeId == 2;

                var title = isMusic
                    ? $"Туц Туц Квиз: {gameName}"
                    : $"Мозгобойня: {gameName}";

                if (game.IsOnline)
                {
                    title = isMusic
                        ? $"Туц Туц Квиз Онлайн: {gameName}"
                        : $"Мозгобойня Онлайн: {gameName}";
                }

                // Build location with price and registration info for iCal DESCRIPTION
                var location = game.Venue?.Name ?? "";
                if (!game.IsFree && game.Price > 0)
                    location += $"\nСтоимость: {game.Price} {game.Currency}";
                if (!string.IsNullOrWhiteSpace(game.RegistrationText))
                {
                    var regInfo = game.RegistrationText;
                    if (!string.IsNullOrWhiteSpace(game.RegistrationStart))
                        regInfo += $": {game.RegistrationStart}";
                    location += $"\n{regInfo}";
                }

                payloads.Add(new EventPayload
                {
                    Summary = title,
                    Description = game.IsOnline ? "Online" : location,
                    Address = game.IsOnline ? "" : game.Venue?.Address ?? "",
                    City = "gomel",
                    Type = "mozgoboynya",
                    Start = start.Value,
                    End = end!.Value,
                    Category = "quiz",
                    SourceUrl = SourceUrl,
                    IsAllDay = false
                });
            }

            var outcome = await sync.SyncAsync("mozgoboynya", payloads, ct: context.CancellationToken);

            if (outcome.Failed > 0)
                logger.LogWarning("⚠️ Мозгобойня: не отправлено событий: {Failed}", outcome.Failed);

            logger.LogInformation("🎉 Мозгобойня: {Pushed}/{Total} отправлено, {Failed} ошибок, {Deleted} удалено",
                outcome.Pushed, payloads.Count, outcome.Failed, outcome.Deleted);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Ошибка при скрапинге Мозгобойни");
        }
    }
}
