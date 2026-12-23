namespace Infocal.Calendar.Models;

/// <summary>
/// Event type (subcategory) reference entity. Slug is the primary key.
/// E.g. "wow-quiz" → "ВАУ КВИЗ", "ice-palace" → "Ледовый дворец"
/// </summary>
public class TypeEntity : ISlugEntity
{
    public string Slug { get; init; } = "";

    public string Name { get; set; } = "";

    public string CategorySlug { get; set; } = "";

    public CategoryEntity Category { get; init; } = null!;
}
