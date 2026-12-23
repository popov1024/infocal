namespace Infocal.Scraper;

/// <summary>
/// Quartz job: обновляет расписания, опубликованные картинками в VK-группах.
/// Вся логика — в <see cref="VkImageScheduleSyncService"/>.
/// </summary>
public class VkImageScheduleJob(
    VkImageScheduleSyncService sync,
    ILogger<VkImageScheduleJob> logger)
    : IJob
{
    public async Task Execute(IJobExecutionContext context)
    {
        try
        {
            await sync.RunAsync(context.CancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Ошибка обработки VK-расписаний");
        }
    }
}
