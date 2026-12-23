namespace Infocal.Scraper;

/// <summary>
/// Quartz job: скрапит расписание квизов «Смузи» (Гомель)
/// и отправляет события в Calendar API.
/// </summary>
public class SmuziQuizJob(
    SmuziQuizScraperService scraper,
    ScheduleSync sync,
    ILogger<SmuziQuizJob> logger)
    : IJob
{
    public async Task Execute(IJobExecutionContext context)
    {
        logger.LogInformation("🥤 Поиск расписания Смузи Гомель...");

        try
        {
            var games = await scraper.GetUpcomingGamesAsync(context.CancellationToken);

            // null — источник недоступен: существующие события не трогаем
            if (games is null)
            {
                logger.LogError("Смузи: не удалось получить расписание, события не изменялись");
                return;
            }

            if (games.Count == 0)
            {
                logger.LogWarning("Смузи: расписание пустое, события не изменялись");
                return;
            }

            var payloads = games.Select(game => new EventPayload
            {
                // Префикс источника, как у «ВАУ КВИЗ:», — чтобы тип был виден в заголовке события
                Summary = $"Смузи: {game.Title}",
                Description = game.Description,
                Address = string.IsNullOrWhiteSpace(game.Venue)
                    ? game.Address
                    : string.IsNullOrWhiteSpace(game.Address)
                        ? game.Venue
                        : $"{game.Venue}, {game.Address}",
                City = "gomel",
                Type = "smuzi",
                Start = game.Start,
                End = game.Start.AddHours(2),
                Category = "quiz",
                SourceUrl = game.SourceUrl,
                IsAllDay = false
            }).ToList();

            var outcome = await sync.SyncAsync("smuzi", payloads, ct: context.CancellationToken);

            logger.LogInformation("🎉 Смузи: {Pushed} отправлено, {Deleted} удалено, {Failed} ошибок",
                outcome.Pushed, outcome.Deleted, outcome.Failed);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Ошибка при скрапинге Смузи");
        }
    }
}
