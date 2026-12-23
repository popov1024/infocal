using Infocal.Admin;
using Infocal.Contracts;

var builder = WebApplication.CreateBuilder(args);

var apiBase = builder.Configuration["CalendarApi:BaseUrl"] ?? "http://localhost:5223";
var apiKey = builder.Configuration["INFOCAL_API_KEY"] ?? "dev-key-change-me";

builder.Services.AddHttpClient<CalendarApiClient>(client =>
{
    client.BaseAddress = new Uri(apiBase);
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
});

var app = builder.Build();

// ── List ──
app.MapGet("/", async (CalendarApiClient api, CancellationToken ct) =>
{
    var events = await api.GetEventsAsync(ct);
    if (events is null) return ApiError();
    return Results.Content(Pages.BuildListPage(events), "text/html; charset=utf-8");
});

// ── Create form ──
app.MapGet("/create", async (CalendarApiClient api, CancellationToken ct) =>
{
    var (cats, cities, types) = await LoadReferenceDataAsync(api, ct);
    if (cats is null || cities is null || types is null) return ApiError();
    return Results.Content(Pages.BuildFormPage(null, cats, cities, types), "text/html; charset=utf-8");
});

app.MapPost("/create", async (HttpContext ctx, CalendarApiClient api, CancellationToken ct) =>
{
    var form = await ctx.Request.ReadFormAsync(ct);
    var payload = FormToEvent(form);
    var created = await api.CreateEventAsync(payload, ct);
    return Results.Redirect(created ? "/" : "/create");
});

// ── Edit ──
app.MapGet("/{id:guid}/edit", async (Guid id, CalendarApiClient api, CancellationToken ct) =>
{
    var ev = await api.GetEventAsync(id, ct);
    if (ev is null) return Results.NotFound();

    var (cats, cities, types) = await LoadReferenceDataAsync(api, ct);
    if (cats is null || cities is null || types is null) return ApiError();

    return Results.Content(Pages.BuildFormPage(ev, cats, cities, types), "text/html; charset=utf-8");
});

app.MapPost("/{id:guid}/edit", async (Guid id, HttpContext ctx, CalendarApiClient api, CancellationToken ct) =>
{
    var form = await ctx.Request.ReadFormAsync(ct);
    var payload = FormToEvent(form);
    var updated = await api.UpdateEventAsync(id, payload, ct);
    return Results.Redirect(updated ? "/" : $"/{id}/edit");
});

// ── Delete ──
app.MapPost("/{id:guid}/delete", async (Guid id, CalendarApiClient api, CancellationToken ct) =>
{
    await api.DeleteEventAsync(id, ct);
    return Results.Redirect("/");
});

// ── Categories ──
app.MapGet("/categories", async (CalendarApiClient api, CancellationToken ct) =>
{
    var cats = await api.GetCategoriesAsync(ct);
    if (cats is null) return ApiError();
    return Results.Content(Pages.BuildCatListPage(cats), "text/html; charset=utf-8");
});

app.MapPost("/categories", async (HttpContext ctx, CalendarApiClient api, CancellationToken ct) =>
{
    var form = await ctx.Request.ReadFormAsync(ct);
    var cat = new CategoryDto
    {
        Slug = form["slug"].FirstOrDefault() ?? "",
        Name = form["name"].FirstOrDefault() ?? "",
        Icon = form["icon"].FirstOrDefault() ?? "",
        Color = form["color"].FirstOrDefault() ?? "#1565C0"
    };
    if (!string.IsNullOrWhiteSpace(cat.Slug))
        await api.UpsertCategoryAsync(cat, ct);
    return Results.Redirect("/categories");
});

app.MapPost("/categories/{slug}/delete", async (string slug, CalendarApiClient api, CancellationToken ct) =>
{
    await api.DeleteCategoryAsync(slug, ct);
    return Results.Redirect("/categories");
});

// ── Cities ──
app.MapGet("/cities", async (CalendarApiClient api, CancellationToken ct) =>
{
    var cities = await api.GetCitiesAsync(ct);
    if (cities is null) return ApiError();
    return Results.Content(Pages.BuildCityListPage(cities), "text/html; charset=utf-8");
});

app.MapPost("/cities", async (HttpContext ctx, CalendarApiClient api, CancellationToken ct) =>
{
    var form = await ctx.Request.ReadFormAsync(ct);
    var city = new CityDto
    {
        Slug = form["slug"].FirstOrDefault() ?? "",
        Name = form["name"].FirstOrDefault() ?? ""
    };
    if (!string.IsNullOrWhiteSpace(city.Slug))
        await api.UpsertCityAsync(city, ct);
    return Results.Redirect("/cities");
});

app.MapPost("/cities/{slug}/delete", async (string slug, CalendarApiClient api, CancellationToken ct) =>
{
    await api.DeleteCityAsync(slug, ct);
    return Results.Redirect("/cities");
});

// ── Types ──
app.MapGet("/types", async (CalendarApiClient api, CancellationToken ct) =>
{
    var (cats, _, types) = await LoadReferenceDataAsync(api, ct);
    if (cats is null || types is null) return ApiError();
    return Results.Content(Pages.BuildTypeListPage(types, cats), "text/html; charset=utf-8");
});

app.MapPost("/types", async (HttpContext ctx, CalendarApiClient api, CancellationToken ct) =>
{
    var form = await ctx.Request.ReadFormAsync(ct);
    var type = new TypeDto
    {
        Slug = form["slug"].FirstOrDefault() ?? "",
        Name = form["name"].FirstOrDefault() ?? "",
        CategorySlug = form["categorySlug"].FirstOrDefault() ?? ""
    };
    if (!string.IsNullOrWhiteSpace(type.Slug))
        await api.UpsertTypeAsync(type, ct);
    return Results.Redirect("/types");
});

app.MapPost("/types/{slug}/delete", async (string slug, CalendarApiClient api, CancellationToken ct) =>
{
    await api.DeleteTypeAsync(slug, ct);
    return Results.Redirect("/types");
});

app.Run();
return;

// ── Helpers ──

static async Task<(List<CategoryDto>? Cats, List<CityDto>? Cities, List<TypeDto>? Types)> LoadReferenceDataAsync(
    CalendarApiClient api, CancellationToken ct)
{
    var cats = await api.GetCategoriesAsync(ct);
    var cities = await api.GetCitiesAsync(ct);
    var types = await api.GetTypesAsync(ct);
    return (cats, cities, types);
}

static IResult ApiError()
    => Results.Content(Pages.BuildErrorPage("Calendar API недоступен. Попробуйте позже."),
        "text/html; charset=utf-8", statusCode: 502);

static EventPayload FormToEvent(IFormCollection form) => new()
{
    Summary = form["summary"].FirstOrDefault() ?? "",
    Description = form["description"].FirstOrDefault() ?? "",
    Address = form["address"].FirstOrDefault() ?? "",
    Category = form["category"].FirstOrDefault() ?? "",
    Type = form["type"].FirstOrDefault() ?? "",
    City = form["city"].FirstOrDefault() ?? "",
    Start = DateTime.TryParse(form["start"].FirstOrDefault(), out var s) ? s : DateTime.UtcNow,
    End = DateTime.TryParse(form["end"].FirstOrDefault(), out var e) ? e : DateTime.UtcNow,
    IsAllDay = form["isAllDay"].Count > 0,
    SourceUrl = form["sourceUrl"].FirstOrDefault() ?? "",
};
