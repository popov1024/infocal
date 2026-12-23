using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Infocal.Contracts;

namespace Infocal.Admin;

/// <summary>Типизированный клиент Calendar API для админки.</summary>
public class CalendarApiClient(HttpClient http, ILogger<CalendarApiClient> logger)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    // ── Events ──

    public async Task<List<EventResponse>?> GetEventsAsync(CancellationToken ct = default)
        => await GetListAsync<EventResponse>("/events", ct);

    public async Task<EventResponse?> GetEventAsync(Guid id, CancellationToken ct = default)
    {
        try
        {
            using var resp = await http.GetAsync($"/events/{id}", ct);
            if (resp.StatusCode == HttpStatusCode.NotFound) return null;
            if (!resp.IsSuccessStatusCode)
            {
                logger.LogWarning("Calendar GET /events/{Id} — HTTP {Status}", id, (int)resp.StatusCode);
                return null;
            }

            return await resp.Content.ReadFromJsonAsync<EventResponse>(JsonOpts, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or JsonException)
        {
            logger.LogWarning(ex, "Calendar GET /events/{Id} — ошибка запроса", id);
            return null;
        }
    }

    public async Task<bool> CreateEventAsync(EventPayload payload, CancellationToken ct = default)
        => await SendContentAsync(HttpMethod.Post, "/events", payload, ct);

    public async Task<bool> UpdateEventAsync(Guid id, EventPayload payload, CancellationToken ct = default)
        => await SendContentAsync(HttpMethod.Put, $"/events/{id}", payload, ct);

    public async Task<bool> DeleteEventAsync(Guid id, CancellationToken ct = default)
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
            logger.LogWarning(ex, "Calendar DELETE /events/{Id} — ошибка запроса", id);
            return false;
        }
    }

    // ── Reference data ──

    public async Task<List<CategoryDto>?> GetCategoriesAsync(CancellationToken ct = default)
        => await GetListAsync<CategoryDto>("/categories", ct);

    public async Task<List<CityDto>?> GetCitiesAsync(CancellationToken ct = default)
        => await GetListAsync<CityDto>("/cities", ct);

    public async Task<List<TypeDto>?> GetTypesAsync(CancellationToken ct = default)
        => await GetListAsync<TypeDto>("/types", ct);

    public async Task<bool> UpsertCategoryAsync(CategoryDto category, CancellationToken ct = default)
        => await SendContentAsync(HttpMethod.Post, "/categories", category, ct);

    public async Task<bool> DeleteCategoryAsync(string slug, CancellationToken ct = default)
        => await DeleteAsync($"/categories/{Uri.EscapeDataString(slug)}", ct);

    public async Task<bool> UpsertCityAsync(CityDto city, CancellationToken ct = default)
        => await SendContentAsync(HttpMethod.Post, "/cities", city, ct);

    public async Task<bool> DeleteCityAsync(string slug, CancellationToken ct = default)
        => await DeleteAsync($"/cities/{Uri.EscapeDataString(slug)}", ct);

    public async Task<bool> UpsertTypeAsync(TypeDto type, CancellationToken ct = default)
        => await SendContentAsync(HttpMethod.Post, "/types", type, ct);

    public async Task<bool> DeleteTypeAsync(string slug, CancellationToken ct = default)
        => await DeleteAsync($"/types/{Uri.EscapeDataString(slug)}", ct);

    // ── Transport ──

    private async Task<List<T>?> GetListAsync<T>(string url, CancellationToken ct)
    {
        try
        {
            using var resp = await http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode)
            {
                logger.LogWarning("Calendar GET {Url} — HTTP {Status}", url, (int)resp.StatusCode);
                return null;
            }

            return await resp.Content.ReadFromJsonAsync<List<T>>(JsonOpts, ct) ?? [];
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or JsonException)
        {
            logger.LogWarning(ex, "Calendar GET {Url} — ошибка запроса", url);
            return null;
        }
    }

    private async Task<bool> SendContentAsync<T>(HttpMethod method, string url, T payload, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(method, url)
            {
                Content = JsonContent.Create(payload, options: JsonOpts)
            };
            using var resp = await http.SendAsync(request, ct);
            if (resp.IsSuccessStatusCode) return true;

            var body = await resp.Content.ReadAsStringAsync(ct);
            logger.LogWarning("Calendar {Method} {Url} — HTTP {Status}: {Body}",
                method, url, (int)resp.StatusCode, body.Length > 500 ? body[..500] : body);
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            logger.LogWarning(ex, "Calendar {Method} {Url} — ошибка запроса", method, url);
            return false;
        }
    }

    private async Task<bool> DeleteAsync(string url, CancellationToken ct)
    {
        try
        {
            using var resp = await http.DeleteAsync(url, ct);
            if (resp.IsSuccessStatusCode) return true;

            logger.LogWarning("Calendar DELETE {Url} — HTTP {Status}", url, (int)resp.StatusCode);
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            logger.LogWarning(ex, "Calendar DELETE {Url} — ошибка запроса", url);
            return false;
        }
    }
}
