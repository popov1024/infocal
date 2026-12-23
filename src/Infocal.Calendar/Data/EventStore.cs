using Infocal.Calendar.Models;
using Infocal.Contracts;

namespace Infocal.Calendar.Data;

/// <summary>
/// Business-logic wrapper around EF Core DbContext for calendar events.
/// All read/write operations go through here.
/// Category and City are stored as slugs; *_Description are denormalized names.
/// </summary>
public class EventStore(AppDbContext db)
{
    // ── Read ──

    public async Task<IReadOnlyList<EventItem>> GetAllAsync(
        string[]? categories = null, string[]? cities = null, string[]? types = null,
        DateTime? from = null, CancellationToken ct = default)
    {
        IQueryable<EventItem> query = db.Events.AsNoTracking();

        if (from is not null)
            query = query.Where(e => e.Start >= from);

        if (categories is { Length: > 0 })
        {
            var slugs = await ResolveSlugsAsync(db.Categories, categories, ct);
            query = query.Where(e => slugs.Contains(e.Category));
        }

        if (cities is { Length: > 0 })
        {
            var slugs = await ResolveSlugsAsync(db.Cities, cities, ct);
            query = query.Where(e => slugs.Contains(e.City));
        }

        if (types is { Length: > 0 })
        {
            var slugs = await ResolveSlugsAsync(db.Types, types, ct);
            query = query.Where(e => slugs.Contains(e.Type));
        }

        return await query.OrderBy(e => e.Start).ToListAsync(ct);
    }

    public async Task<EventItem?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => await db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, ct);

    public async Task<IReadOnlyList<CategoryEntity>> GetCategoriesAsync(CancellationToken ct = default)
        => await db.Categories.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct);

    public async Task<IReadOnlyList<CityEntity>> GetCitiesAsync(CancellationToken ct = default)
        => await db.Cities.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct);

    public async Task<IReadOnlyList<TypeEntity>> GetTypesAsync(CancellationToken ct = default)
        => await db.Types.AsNoTracking().OrderBy(t => t.Name).ToListAsync(ct);

    // ── Write ──

    public async Task<EventItem> UpsertAsync(EventItem e, CancellationToken ct = default)
    {
        await ApplyReferencesAsync(e, ct);

        // Upsert: find existing by SourceUrl + Start
        var existing = await db.Events
            .FirstOrDefaultAsync(ev => ev.SourceUrl == e.SourceUrl && ev.Start == e.Start, ct);

        if (existing is not null)
        {
            existing.Summary = e.Summary;
            existing.Description = e.Description;
            existing.Address = e.Address;
            existing.End = e.End;
            existing.Category = e.Category;
            existing.CategoryDescription = e.CategoryDescription;
            existing.Type = e.Type;
            existing.TypeDescription = e.TypeDescription;
            existing.City = e.City;
            existing.CityDescription = e.CityDescription;
            existing.IsAllDay = e.IsAllDay;
        }
        else
        {
            e.Id = Guid.NewGuid();
            db.Events.Add(e);
        }

        await db.SaveChangesAsync(ct);
        return existing ?? e;
    }

    /// <summary>Обновляет событие по id (ручная правка из админки), а не по паре SourceUrl+Start.</summary>
    public async Task<EventItem?> UpdateAsync(Guid id, EventPayload payload, CancellationToken ct = default)
    {
        var existing = await db.Events.FindAsync([id], ct);
        if (existing is null) return null;

        existing.Summary = payload.Summary;
        existing.Description = payload.Description;
        existing.Address = payload.Address;
        existing.Start = payload.Start;
        existing.End = payload.End;
        existing.IsAllDay = payload.IsAllDay;
        existing.SourceUrl = payload.SourceUrl;
        existing.Category = payload.Category;
        existing.Type = payload.Type;
        existing.City = payload.City;

        await ApplyReferencesAsync(existing, ct);
        await db.SaveChangesAsync(ct);
        return existing;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var ev = await db.Events.FindAsync([id], ct);
        if (ev is null) return false;
        db.Events.Remove(ev);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<int> DeleteBySourceUrlAsync(string sourceUrl, CancellationToken ct = default)
    {
        var deleted = await db.Events
            .Where(e => e.SourceUrl == sourceUrl)
            .ExecuteDeleteAsync(ct);
        return deleted;
    }

    // ── Category CRUD ──

    public async Task UpsertCategoryAsync(CategoryEntity cat, CancellationToken ct = default)
    {
        var existing = await db.Categories.FindAsync([cat.Slug], ct);
        if (existing is not null)
        {
            existing.Name = cat.Name;
            existing.Icon = cat.Icon;
            existing.Color = cat.Color;
        }
        else
        {
            db.Categories.Add(cat);
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<bool> DeleteCategoryAsync(string slug, CancellationToken ct = default)
    {
        var cat = await db.Categories.FindAsync([slug], ct);
        if (cat is null) return false;
        db.Categories.Remove(cat);
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ── City CRUD ──

    public async Task UpsertCityAsync(CityEntity city, CancellationToken ct = default)
    {
        var existing = await db.Cities.FindAsync([city.Slug], ct);
        if (existing is not null)
        {
            existing.Name = city.Name;
        }
        else
        {
            db.Cities.Add(city);
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<bool> DeleteCityAsync(string slug, CancellationToken ct = default)
    {
        var city = await db.Cities.FindAsync([slug], ct);
        if (city is null) return false;
        db.Cities.Remove(city);
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ── Type CRUD ──

    public async Task UpsertTypeAsync(TypeEntity type, CancellationToken ct = default)
    {
        var existing = await db.Types.FindAsync([type.Slug], ct);
        if (existing is not null)
        {
            existing.Name = type.Name;
            existing.CategorySlug = type.CategorySlug;
        }
        else
        {
            db.Types.Add(type);
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<bool> DeleteTypeAsync(string slug, CancellationToken ct = default)
    {
        var type = await db.Types.FindAsync([slug], ct);
        if (type is null) return false;
        db.Types.Remove(type);
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ── Slug resolution ──

    /// <summary>
    /// Резолвит slug/название для Category, City и Type и заполняет денормализованные
    /// описания. Справочники малы, поэтому каждый загружается одним запросом.
    /// </summary>
    private async Task ApplyReferencesAsync(EventItem e, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(e.Category))
        {
            var lookup = await LoadLookupAsync(db.Categories, ct);
            e.Category = lookup.ResolveSlug(e.Category);
            e.CategoryDescription = lookup.NameFor(e.Category);
        }
        else
        {
            e.CategoryDescription = "";
        }

        if (!string.IsNullOrWhiteSpace(e.City))
        {
            var lookup = await LoadLookupAsync(db.Cities, ct);
            e.City = lookup.ResolveSlug(e.City);
            e.CityDescription = lookup.NameFor(e.City);
        }
        else
        {
            e.CityDescription = "";
        }

        if (!string.IsNullOrWhiteSpace(e.Type))
        {
            var lookup = await LoadLookupAsync(db.Types, ct);
            e.Type = lookup.ResolveSlug(e.Type);
            e.TypeDescription = lookup.NameFor(e.Type);
        }
        else
        {
            e.TypeDescription = "";
        }
    }

    private static async Task<List<string>> ResolveSlugsAsync<T>(
        DbSet<T> set, string[] ids, CancellationToken ct) where T : class, ISlugEntity
    {
        var lookup = await LoadLookupAsync(set, ct);
        List<string> result = [with(capacity: ids.Length)];
        foreach (var id in ids)
            result.Add(lookup.ResolveSlug(id));
        return [.. result.Distinct()];
    }

    private static async Task<Lookup> LoadLookupAsync<T>(
        DbSet<T> set, CancellationToken ct) where T : class, ISlugEntity
    {
        var rows = await set.AsNoTracking().ToListAsync(ct);
        var slugs = new Dictionary<string, string>(StringComparer.Ordinal);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            slugs[row.Slug] = row.Slug;
            slugs.TryAdd(row.Name, row.Slug);
            names[row.Slug] = row.Name;
        }

        return new Lookup(slugs, names);
    }

    private sealed record Lookup(
        Dictionary<string, string> Slugs,
        Dictionary<string, string> NamesBySlug)
    {
        public string ResolveSlug(string id)
            => Slugs.TryGetValue(id, out var slug) ? slug : id.ToLowerInvariant().Replace(' ', '-');

        public string NameFor(string slug)
            => NamesBySlug.GetValueOrDefault(slug, slug);
    }
}
