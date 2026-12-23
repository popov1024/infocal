namespace Infocal.Contracts;

/// <summary>
/// Запись события, которую отправляют в Calendar (POST /events, PUT /events/{id}).
/// Category/City/Type допускают как slug, так и название — Calendar резолвит их сам.
/// </summary>
public sealed record EventPayload
{
    public string Summary { get; init; } = "";

    public string Description { get; init; } = "";

    public string Address { get; init; } = "";

    public string Category { get; init; } = "";

    public string Type { get; init; } = "";

    public string City { get; init; } = "";

    public DateTime Start { get; init; }

    public DateTime End { get; init; }

    public bool IsAllDay { get; init; }

    public string? SourceUrl { get; init; }
}

/// <summary>
/// Событие в ответах Calendar (GET /events, GET /events/{id}).
/// *_Description — денормализованные отображаемые названия.
/// </summary>
public sealed record EventResponse
{
    public Guid Id { get; init; }

    public string Summary { get; init; } = "";

    public string Description { get; init; } = "";

    public string Address { get; init; } = "";

    public string Category { get; init; } = "";

    public string CategoryDescription { get; init; } = "";

    public string Type { get; init; } = "";

    public string TypeDescription { get; init; } = "";

    public string City { get; init; } = "";

    public string CityDescription { get; init; } = "";

    public DateTime Start { get; init; }

    public DateTime End { get; init; }

    public bool IsAllDay { get; init; }

    public string? SourceUrl { get; init; }
}

public sealed record CategoryDto
{
    public string Slug { get; init; } = "";

    public string Name { get; init; } = "";

    public string? Icon { get; init; }

    public string? Color { get; init; }
}

public sealed record CityDto
{
    public string Slug { get; init; } = "";

    public string Name { get; init; } = "";
}

public sealed record TypeDto
{
    public string Slug { get; init; } = "";

    public string Name { get; init; } = "";

    public string CategorySlug { get; init; } = "";
}
