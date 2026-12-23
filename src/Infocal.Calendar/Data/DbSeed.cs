using Infocal.Calendar.Models;

namespace Infocal.Calendar.Data;

/// <summary>
/// Seeds reference tables (categories, cities).
/// Runs on startup when the database is empty.
/// </summary>
public static class DbSeed
{
    private static readonly (string Slug, string Name, string Icon, string Color)[] SeedCategories =
    [
        ("mass-skating", "Массовое катание", "⛸️", "#1565C0"),
        ("quiz", "Квиз", "🧠", "#7B1FA2")
    ];

    private static readonly (string Slug, string Name)[] SeedCities =
    [
        ("gomel", "Гомель")
    ];

    private static readonly (string Slug, string Name, string CategorySlug)[] SeedTypes =
    [
        ("ice-palace", "Ледовый дворец", "mass-skating"),
        ("wow-quiz", "ВАУ КВИЗ", "quiz"),
        ("mozgoboynya", "Мозгобойня", "quiz"),
        ("mindstorm", "MindStorm", "quiz"),
        ("smuzi", "Смузи", "quiz"),
        ("umapark", "УмаПарк", "quiz")
    ];

    public static async Task InitializeAsync(AppDbContext db, ILogger logger, CancellationToken ct = default)
    {
        await db.Database.EnsureCreatedAsync(ct);
        await DbSchema.UpgradeAsync(db, logger, ct);

        // ── Seed reference tables: check each slug individually ──

        foreach (var (slug, name, icon, color) in SeedCategories)
        {
            if (!await db.Categories.AnyAsync(c => c.Slug == slug))
            {
                db.Categories.Add(new CategoryEntity { Slug = slug, Name = name, Icon = icon, Color = color });
            }
        }

        foreach (var (slug, name) in SeedCities)
        {
            if (!await db.Cities.AnyAsync(c => c.Slug == slug))
            {
                db.Cities.Add(new CityEntity { Slug = slug, Name = name });
            }
        }

        foreach (var (slug, name, categorySlug) in SeedTypes)
        {
            if (!await db.Types.AnyAsync(t => t.Slug == slug))
            {
                db.Types.Add(new TypeEntity { Slug = slug, Name = name, CategorySlug = categorySlug });
            }
        }

        await db.SaveChangesAsync();
    }
}
