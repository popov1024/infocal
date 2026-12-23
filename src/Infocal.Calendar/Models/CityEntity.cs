namespace Infocal.Calendar.Models;

/// <summary>
/// City reference entity. Slug is the primary key.
/// </summary>
public class CityEntity : ISlugEntity
{
    public string Slug { get; init; } = "";
    public string Name { get; set; } = "";
}
