namespace Infocal.Scraper;

/// <summary>
/// Quartz job: скрапит расписание квиза «УмаПарк» (Гомель) из текстовых постов VK
/// и отправляет события в Calendar API.
/// </summary>
public class UmaparkQuizJob(
    UmaparkQuizScraperService scraper,
    ScheduleSync sync,
    ILogger<UmaparkQuizJob> logger)
    : IJob
{
    private const string TypeSlug = "umapark";

    public async Task Execute(IJobExecutionContext context)
    {
        logger.LogInformation("🎩 Поиск расписания УмаПарк Гомель...");

        try
        {
            var games = await scraper.GetUpcomingGamesAsync(context.CancellationToken);

            // null — источник недоступен: существующие события не трогаем
            if (games is null)
            {
                logger.LogError("УмаПарк: не удалось получить расписание, события не изменялись");
                return;
            }

            var payloads = games.Select(game => new EventPayload
            {
                // Префикс источника, как у «ВАУ КВИЗ:» и «Смузи:», — чтобы тип был виден в заголовке события
                Summary = $"УмаПарк: {game.Title}",
                Description = game.Description,
                Address = string.IsNullOrWhiteSpace(game.Venue)
                    ? game.Address
                    : string.IsNullOrWhiteSpace(game.Address)
                        ? game.Venue
                        : $"{game.Venue}, {game.Address}",
                City = "gomel",
                Type = TypeSlug,
                Start = game.Start,
                // Игра идёт 2,5 часа — так написано в анонсах квиза
                End = game.Start.AddMinutes(150),
                Category = "quiz",
                SourceUrl = game.SourceUrl,
                IsAllDay = false
            }).ToList();

            // Пустой список — анонсов нет: убираем только прошедшие события,
            // будущие не трогаем, чтобы сбой разбора не стёр расписание
            var outcome = await sync.SyncAsync(
                TypeSlug, payloads, EmptySchedulePolicy.DeletePastOnly, context.CancellationToken);

            logger.LogInformation("🎉 УмаПарк: {Pushed} отправлено, {Deleted} удалено, {Failed} ошибок",
                outcome.Pushed, outcome.Deleted, outcome.Failed);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Ошибка при скрапинге УмаПарк");
        }
    }
}
