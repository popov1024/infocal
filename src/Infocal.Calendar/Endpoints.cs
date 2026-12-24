using Infocal.Calendar.Models;

namespace Infocal.Calendar;

public static class Endpoints
{
    public static void Map(WebApplication app, string apiKey)
    {
        // ── Health ──
        app.MapGet("/health", async (AppDbContext db, CancellationToken ct) =>
            await db.Database.CanConnectAsync(ct)
                ? Results.Ok(new { status = "ok" })
                : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable));

        // ── Home page ──
        app.MapGet("/", async (HttpContext ctx, EventStore store, CancellationToken ct) =>
        {
            var scheme = ctx.Request.Headers["X-Forwarded-Proto"].FirstOrDefault() ?? ctx.Request.Scheme;
            var host = ctx.Request.Headers["X-Forwarded-Host"].FirstOrDefault() ?? ctx.Request.Host.Value ?? "localhost";
            var baseUrl = $"{scheme}://{host}";
            var cities = await store.GetCitiesAsync(ct);
            var categories = await store.GetCategoriesAsync(ct);
            var types = await store.GetTypesAsync(ct);

            var html = HomePage.Build(baseUrl, host, cities, categories, types);
            return Results.Content(html, "text/html; charset=utf-8");
        });

        // ── iCalendar: catch-all path-based API ──
        //   /calendar.ics                       → all events
        //   /calendar/city/gomel,minsk.ics       → filter by cities
        //   /calendar/category/quiz.ics           → filter by categories
        //   /calendar/type/wow-quiz.ics           → filter by types
        //   /calendar/city/gomel/category/quiz.ics → combined (order free)
        app.MapGet("/calendar.ics", async (
            EventStore store, CancellationToken ct) =>
        {
            var from = DateTime.Today.AddDays(-1); // yesterday, today and upcoming
            var events = await store.GetAllAsync(from: from, ct: ct);
            var ics = CalendarService.GenerateIcs(events, "Все события", "Календарь событий");
            return Results.Text(ics, "text/calendar; charset=utf-8");
        });

        app.MapGet("/calendar/{**rest}", async (
            EventStore store,
            string? rest,
            CancellationToken ct) =>
        {
            var (cities, categories, types) = CalendarPath.Parse(rest);
            var from = DateTime.Today.AddDays(-1); // yesterday, today and upcoming
            var events = await store.GetAllAsync(categories, cities, types, from, ct);
            var name = await BuildCalendarName(store, categories, cities, types, ct);
            var color = await GetCalendarColor(store, categories, ct);
            var ics = CalendarService.GenerateIcs(events, name, "Календарь событий", color);
            return Results.Text(ics, "text/calendar; charset=utf-8");
        });

        // ── JSON API ──
        app.MapGet("/events", async (EventStore store, string[]? category, string[]? city, string[]? type, CancellationToken ct) =>
        {
            var events = await store.GetAllAsync(category, city, type, ct: ct);
            return Results.Ok(events.Select(ToResponse).ToList());
        });

        app.MapGet("/events/{id:guid}", async (EventStore store, Guid id, CancellationToken ct) =>
        {
            var ev = await store.GetByIdAsync(id, ct);
            return ev is null ? Results.NotFound() : Results.Ok(ToResponse(ev));
        });

        app.MapGet("/categories", async (EventStore store, CancellationToken ct) =>
            Results.Ok((await store.GetCategoriesAsync(ct)).Select(ToDto).ToList()));

        app.MapGet("/cities", async (EventStore store, CancellationToken ct) =>
            Results.Ok((await store.GetCitiesAsync(ct)).Select(ToDto).ToList()));

        app.MapGet("/types", async (EventStore store, CancellationToken ct) =>
            Results.Ok((await store.GetTypesAsync(ct)).Select(ToDto).ToList()));

        // ── Write endpoints (require API key) ──

        app.MapPost("/events", async (EventStore store, EventPayload payload, CancellationToken ct) =>
        {
            var result = await store.UpsertAsync(ToEntity(payload), ct);
            return Results.Ok(ToResponse(result));
        }).RequireApiKey(apiKey);

        app.MapPut("/events/{id:guid}", async (EventStore store, Guid id, EventPayload payload, CancellationToken ct) =>
        {
            var updated = await store.UpdateAsync(id, payload, ct);
            return updated is null ? Results.NotFound() : Results.Ok(ToResponse(updated));
        }).RequireApiKey(apiKey);

        app.MapDelete("/events/by-source", async (EventStore store, string sourceUrl, CancellationToken ct) =>
        {
            var deleted = await store.DeleteBySourceUrlAsync(sourceUrl, ct);
            return Results.Ok(new { deleted });
        }).RequireApiKey(apiKey);

        app.MapDelete("/events/{id:guid}", async (EventStore store, Guid id, CancellationToken ct) =>
        {
            var deleted = await store.DeleteAsync(id, ct);
            return deleted ? Results.NoContent() : Results.NotFound();
        }).RequireApiKey(apiKey);

        // ── Categories CRUD ──
        app.MapPost("/categories", async (EventStore store, CategoryDto dto, CancellationToken ct) =>
        {
            await store.UpsertCategoryAsync(new CategoryEntity
            {
                Slug = dto.Slug,
                Name = dto.Name,
                Icon = dto.Icon,
                Color = dto.Color
            }, ct);
            return Results.Ok(dto);
        }).RequireApiKey(apiKey);

        app.MapDelete("/categories/{slug}", async (EventStore store, string slug, CancellationToken ct) =>
        {
            var deleted = await store.DeleteCategoryAsync(slug, ct);
            return deleted ? Results.NoContent() : Results.NotFound();
        }).RequireApiKey(apiKey);

        // ── Cities CRUD ──
        app.MapPost("/cities", async (EventStore store, CityDto dto, CancellationToken ct) =>
        {
            await store.UpsertCityAsync(new CityEntity
            {
                Slug = dto.Slug,
                Name = dto.Name
            }, ct);
            return Results.Ok(dto);
        }).RequireApiKey(apiKey);

        app.MapDelete("/cities/{slug}", async (EventStore store, string slug, CancellationToken ct) =>
        {
            var deleted = await store.DeleteCityAsync(slug, ct);
            return deleted ? Results.NoContent() : Results.NotFound();
        }).RequireApiKey(apiKey);

        // ── Types CRUD ──
        app.MapPost("/types", async (EventStore store, TypeDto dto, CancellationToken ct) =>
        {
            await store.UpsertTypeAsync(new TypeEntity
            {
                Slug = dto.Slug,
                Name = dto.Name,
                CategorySlug = dto.CategorySlug
            }, ct);
            return Results.Ok(dto);
        }).RequireApiKey(apiKey);

        app.MapDelete("/types/{slug}", async (EventStore store, string slug, CancellationToken ct) =>
        {
            var deleted = await store.DeleteTypeAsync(slug, ct);
            return deleted ? Results.NoContent() : Results.NotFound();
        }).RequireApiKey(apiKey);
    }

    private static EventItem ToEntity(EventPayload p) => new()
    {
        Summary = p.Summary,
        Description = p.Description,
        Address = p.Address,
        Category = p.Category,
        Type = p.Type,
        City = p.City,
        Start = p.Start,
        End = p.End,
        IsAllDay = p.IsAllDay,
        SourceUrl = p.SourceUrl
    };

    private static EventResponse ToResponse(EventItem e) => new()
    {
        Id = e.Id,
        Summary = e.Summary,
        Description = e.Description,
        Address = e.Address,
        Category = e.Category,
        CategoryDescription = e.CategoryDescription,
        Type = e.Type,
        TypeDescription = e.TypeDescription,
        City = e.City,
        CityDescription = e.CityDescription,
        Start = e.Start,
        End = e.End,
        IsAllDay = e.IsAllDay,
        SourceUrl = e.SourceUrl
    };

    private static CategoryDto ToDto(CategoryEntity c) => new()
    {
        Slug = c.Slug,
        Name = c.Name,
        Icon = c.Icon,
        Color = c.Color
    };

    private static CityDto ToDto(CityEntity c) => new()
    {
        Slug = c.Slug,
        Name = c.Name
    };

    private static TypeDto ToDto(TypeEntity t) => new()
    {
        Slug = t.Slug,
        Name = t.Name,
        CategorySlug = t.CategorySlug
    };

    private static async Task<string> BuildCalendarName(
        EventStore store, string[]? categorySlugs, string[]? citySlugs, string[]? typeSlugs, CancellationToken ct)
    {
        List<string> parts = [with(capacity: 3)];

        if (citySlugs is { Length: > 0 })
        {
            var cities = await store.GetCitiesAsync(ct);
            var names = citySlugs
                .Select(s => cities.FirstOrDefault(c => c.Slug == s)?.Name ?? s)
                .Where(n => !string.IsNullOrWhiteSpace(n));
            parts.Add(string.Join("+", names));
        }

        if (categorySlugs is { Length: > 0 })
        {
            var cats = await store.GetCategoriesAsync(ct);
            var names = categorySlugs
                .Select(s => cats.FirstOrDefault(c => c.Slug == s)?.Name ?? s)
                .Where(n => !string.IsNullOrWhiteSpace(n));
            parts.Add(string.Join("+", names));
        }

        if (typeSlugs is { Length: > 0 })
        {
            var types = await store.GetTypesAsync(ct);
            var names = typeSlugs
                .Select(s => types.FirstOrDefault(t => t.Slug == s)?.Name ?? s)
                .Where(n => !string.IsNullOrWhiteSpace(n));
            parts.Add(string.Join("+", names));
        }

        return parts.Count > 0 ? string.Join(" — ", parts) : "Все события";
    }

    private static async Task<string> GetCalendarColor(
        EventStore store, string[]? categorySlugs, CancellationToken ct)
    {
        if (categorySlugs is { Length: 1 })
        {
            var cats = await store.GetCategoriesAsync(ct);
            var cat = cats.FirstOrDefault(c => c.Slug == categorySlugs[0]);
            if (cat?.Color is { } color)
                return color;
        }
        return "#1565C0";
    }
}
