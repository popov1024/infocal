namespace Infocal.Calendar.Models;

/// <summary>Справочная сущность с slug-ключом и отображаемым названием.</summary>
public interface ISlugEntity
{
    string Slug { get; }
    string Name { get; }
}
