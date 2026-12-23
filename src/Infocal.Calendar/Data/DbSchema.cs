namespace Infocal.Calendar.Data;

/// <summary>
/// Доводит схему существующей SQLite-БД до актуальной модели: EnsureCreated
/// не создаёт новые индексы и не меняет уникальность уже существующих.
/// </summary>
public static class DbSchema
{
    public static async Task UpgradeAsync(AppDbContext db, ILogger logger, CancellationToken ct = default)
    {
        // Перед созданием уникального индекса убираем уже накопившиеся дубли
        // (SourceUrl, Start), оставляя самую раннюю запись. NULL SourceUrl не трогаем:
        // SQLite считает NULL различными в уникальном индексе.
        var duplicates = await db.Database.ExecuteSqlRawAsync("""
            DELETE FROM "Events"
            WHERE "SourceUrl" IS NOT NULL
              AND "rowid" NOT IN (
                  SELECT MIN("rowid")
                  FROM "Events"
                  WHERE "SourceUrl" IS NOT NULL
                  GROUP BY "SourceUrl", "Start");
            """, ct);

        if (duplicates > 0)
            logger.LogWarning("Удалено дублей событий (SourceUrl, Start): {Count}", duplicates);

        // Старый EnsureCreated создал неуникальный индекс с тем же именем — пересоздаём.
        await db.Database.ExecuteSqlRawAsync("""
            DROP INDEX IF EXISTS "IX_Events_SourceUrl_Start";
            """, ct);

        await db.Database.ExecuteSqlRawAsync("""
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_Events_SourceUrl_Start"
            ON "Events" ("SourceUrl", "Start");
            """, ct);

        await db.Database.ExecuteSqlRawAsync("""
            CREATE INDEX IF NOT EXISTS "IX_Events_Type"
            ON "Events" ("Type");
            """, ct);
    }
}
