using Infocal.Contracts;

namespace Infocal.Scraper.Services;

/// <summary>Что делать с существующими событиями, если источник вернул пустое расписание.</summary>
public enum EmptySchedulePolicy
{
    /// <summary>Ничего не менять: пустой результат считается сбоем разбора.</summary>
    KeepExisting,

    /// <summary>Удалить только прошедшие события, будущие оставить.</summary>
    DeletePastOnly
}

public sealed record SyncOutcome(int Pushed, int Failed, int Deleted);

/// <summary>
/// Единая стратегия синхронизации источника с Calendar:
/// отправить желаемые события, затем удалить отсутствующие в источнике.
/// Удаление идёт только после полностью успешной отправки — сбой не стирает старое расписание.
/// </summary>
public sealed class ScheduleSync(CalendarApiClient api)
{
    public async Task<SyncOutcome> SyncAsync(
        string type,
        IReadOnlyList<EventPayload> desired,
        EmptySchedulePolicy emptyPolicy = EmptySchedulePolicy.KeepExisting,
        CancellationToken ct = default)
    {
        if (desired.Count == 0)
            return emptyPolicy == EmptySchedulePolicy.DeletePastOnly
                ? await DeletePastAsync(type, ct)
                : new SyncOutcome(0, 0, 0);

        var existing = await api.GetByTypeAsync(type, ct);

        int pushed = 0, failed = 0;
        foreach (var payload in desired)
        {
            if (await api.UpsertAsync(payload, ct))
                pushed++;
            else
                failed++;
        }

        var deleted = 0;
        if (existing is not null && failed == 0)
            deleted = await DeleteAbsentAsync(existing, desired, ct);

        return new SyncOutcome(pushed, failed, deleted);
    }

    private async Task<SyncOutcome> DeletePastAsync(string type, CancellationToken ct)
    {
        var existing = await api.GetByTypeAsync(type, ct);
        if (existing is null)
            return new SyncOutcome(0, 0, 0);

        var now = DateTime.Now;
        var deleted = 0;
        foreach (var ev in existing)
        {
            if (string.IsNullOrWhiteSpace(ev.SourceUrl) || ev.Start >= now)
                continue;

            if (await api.DeleteByIdAsync(ev.Id, ct))
                deleted++;
        }

        return new SyncOutcome(0, 0, deleted);
    }

    private async Task<int> DeleteAbsentAsync(
        IReadOnlyList<EventResponse> existing,
        IReadOnlyList<EventPayload> desired,
        CancellationToken ct)
    {
        var current = desired
            .Select(p => (SourceUrl: p.SourceUrl ?? "", p.Start))
            .ToHashSet();

        var deleted = 0;
        foreach (var ev in existing)
        {
            if (string.IsNullOrWhiteSpace(ev.SourceUrl))
                continue;

            if (current.Contains((ev.SourceUrl, ev.Start)))
                continue;

            if (await api.DeleteByIdAsync(ev.Id, ct))
                deleted++;
        }

        return deleted;
    }
}
