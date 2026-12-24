using System.Text.Json;
using Infocal.Contracts;

namespace Infocal.Scraper.Services;

/// <summary>
/// Типизированный клиент Calendar API. Все джобы ходят в Calendar только через него.
/// </summary>
public sealed class CalendarApiClient(HttpClient http, ILogger<CalendarApiClient> logger)
{
    /// <summary>
    /// Ждёт готовности Calendar по /health с шагом 2 секунды.
    /// false — не дождались за отведённое время.
    /// </summary>
    public async Task<bool> WaitUntilReadyAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        var deadline = DateTime.UtcNow + timeout;
        var attempt = 0;

        while (true)
        {
            attempt++;
            try
            {
                using var resp = await http.GetAsync("/health", ct);
                if (resp.IsSuccessStatusCode)
                {
                    logger.LogInformation("Calendar готов (попытка {Attempt})", attempt);
                    return true;
                }

                logger.LogDebug("Calendar ещё не готов (попытка {Attempt}): HTTP {Status}",
                    attempt, (int)resp.StatusCode);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
            {
                logger.LogDebug(ex, "Calendar ещё не готов (попытка {Attempt})", attempt);
            }

            if (DateTime.UtcNow >= deadline)
                return false;

            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
    }

    public async Task<bool> UpsertAsync(EventPayload payload, CancellationToken ct = default)
    {
        try
        {
            using var content = JsonContent.Create(payload, options: JsonDefaults.Write);
            using var resp = await http.PostAsync("/events", content, ct);
            if (resp.IsSuccessStatusCode) return true;

            var body = await resp.Content.ReadAsStringAsync(ct);
            logger.LogWarning("Calendar POST /events — HTTP {Status}: {Body}",
                (int)resp.StatusCode, Truncate(body));
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            logger.LogWarning(ex, "Calendar POST /events — ошибка сети");
            return false;
        }
    }

    public async Task<bool> DeleteBySourceAsync(string sourceUrl, CancellationToken ct = default)
    {
        try
        {
            using var resp = await http.DeleteAsync(
                $"/events/by-source?sourceUrl={Uri.EscapeDataString(sourceUrl)}", ct);
            if (resp.IsSuccessStatusCode) return true;

            logger.LogWarning("Calendar DELETE /events/by-source ({SourceUrl}) — HTTP {Status}",
                sourceUrl, (int)resp.StatusCode);
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            logger.LogWarning(ex, "Calendar DELETE /events/by-source — ошибка сети");
            return false;
        }
    }

    public async Task<bool> DeleteByIdAsync(Guid id, CancellationToken ct = default)
    {
        try
        {
            using var resp = await http.DeleteAsync($"/events/{id}", ct);
            if (resp.IsSuccessStatusCode) return true;

            logger.LogWarning("Calendar DELETE /events/{Id} — HTTP {Status}", id, (int)resp.StatusCode);
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            logger.LogWarning(ex, "Calendar DELETE /events/{Id} — ошибка сети", id);
            return false;
        }
    }

    /// <summary>События типа из Calendar. null — прочитать не удалось.</summary>
    public async Task<IReadOnlyList<EventResponse>?> GetByTypeAsync(string type, CancellationToken ct = default)
    {
        try
        {
            using var resp = await http.GetAsync($"/events?type={Uri.EscapeDataString(type)}", ct);
            if (!resp.IsSuccessStatusCode)
            {
                logger.LogWarning("Calendar GET /events?type={Type} — HTTP {Status}", type, (int)resp.StatusCode);
                return null;
            }

            var body = await resp.Content.ReadAsStringAsync(ct);
            return JsonSerializer.Deserialize<List<EventResponse>>(body, JsonDefaults.Read) ?? [];
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or JsonException)
        {
            logger.LogWarning(ex, "Calendar GET /events?type={Type} — не удалось прочитать события", type);
            return null;
        }
    }

    private static string Truncate(string body)
        => body.Length <= 500 ? body : body[..500];
}
