using UniHome.Application.Visits.Abstractions;
using UniHome.Domain.Visits;

namespace UniHome.IntegrationTests.TestSupport;

public sealed class InMemoryVisitScheduleRepository : IVisitScheduleRepository
{
    private readonly Dictionary<Guid, LandlordVisitSchedule> _items = new();
    private readonly Lock _gate = new();

    public Task<LandlordVisitSchedule?> FindAsync(Guid landlordAccountId, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_items.GetValueOrDefault(landlordAccountId));
        }
    }

    public Task SaveAsync(LandlordVisitSchedule schedule, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _items[schedule.LandlordAccountId] = schedule;
        }

        return Task.CompletedTask;
    }
}

/// <summary>
/// Emula M15-001: el candado reproduce el índice único parcial
/// (arrendador + fecha + hora entre visitas activas) y el CAS por estado.
/// Guarda copias para que un objeto mutado fuera no cambie el "almacenamiento".
/// </summary>
public sealed class InMemoryVisitRequestRepository : IVisitRequestRepository
{
    private readonly Dictionary<Guid, VisitRequest> _items = new();
    private readonly Lock _gate = new();

    public IReadOnlyList<VisitRequest> All
    {
        get
        {
            lock (_gate)
            {
                return _items.Values.Select(Copy).ToArray();
            }
        }
    }

    public void Seed(VisitRequest visit)
    {
        lock (_gate)
        {
            _items[visit.Id] = Copy(visit);
        }
    }

    public Task<bool> TryAddAsync(VisitRequest visit, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (visit.IsActive && _items.Values.Any(existing =>
                    existing.IsActive &&
                    existing.LandlordAccountId == visit.LandlordAccountId &&
                    existing.Date == visit.Date &&
                    existing.Hour == visit.Hour))
            {
                return Task.FromResult(false);
            }

            _items[visit.Id] = Copy(visit);
            return Task.FromResult(true);
        }
    }

    public Task<VisitRequest?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_items.TryGetValue(id, out var visit) ? Copy(visit) : null);
        }
    }

    public Task<bool> TryUpdateStatusAsync(
        VisitRequest visit,
        VisitStatus expectedStatus,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!_items.TryGetValue(visit.Id, out var current) || current.Status != expectedStatus)
            {
                return Task.FromResult(false);
            }

            _items[visit.Id] = Copy(visit);
            return Task.FromResult(true);
        }
    }

    public Task<long> CountPendingByStudentAsync(Guid studentAccountId, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult((long)_items.Values.Count(visit =>
                visit.StudentAccountId == studentAccountId && visit.Status == VisitStatus.Pendiente));
        }
    }

    public Task<IReadOnlyList<VisitSlotKey>> ListActiveSlotsAsync(
        Guid landlordAccountId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            IReadOnlyList<VisitSlotKey> slots = _items.Values
                .Where(visit => visit.IsActive &&
                                visit.LandlordAccountId == landlordAccountId &&
                                visit.Date >= from &&
                                visit.Date <= to)
                .Select(visit => new VisitSlotKey(visit.Date, visit.Hour))
                .ToArray();
            return Task.FromResult(slots);
        }
    }

    public Task<IReadOnlyList<VisitRequest>> ListAsync(
        Guid accountId,
        VisitListRole role,
        VisitCursor? after,
        int limit,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var query = _items.Values.Where(visit => role == VisitListRole.Arrendador
                ? visit.LandlordAccountId == accountId
                : visit.StudentAccountId == accountId);

            if (after is not null)
            {
                var afterKey = after.Id.ToString("N");
                query = query.Where(visit =>
                    visit.CreatedAt < after.CreatedAt ||
                    (visit.CreatedAt == after.CreatedAt &&
                     string.CompareOrdinal(visit.Id.ToString("N"), afterKey) < 0));
            }

            IReadOnlyList<VisitRequest> page = query
                .OrderByDescending(visit => visit.CreatedAt)
                .ThenByDescending(visit => visit.Id.ToString("N"), StringComparer.Ordinal)
                .Take(limit)
                .Select(Copy)
                .ToArray();
            return Task.FromResult(page);
        }
    }

    public Task<long> CancelActiveForAccountAsync(
        Guid accountId,
        string reason,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var affected = _items.Values
                .Where(visit => visit.IsActive &&
                                (visit.StudentAccountId == accountId || visit.LandlordAccountId == accountId))
                .ToArray();

            foreach (var visit in affected)
            {
                _items[visit.Id] = VisitRequest.Restore(
                    visit.Id, visit.UnitId, visit.LandlordAccountId, visit.StudentAccountId,
                    visit.Date, visit.Hour, visit.Note, VisitStatus.Cancelada, reason,
                    visit.CreatedAt, now);
            }

            return Task.FromResult((long)affected.Length);
        }
    }

    private static VisitRequest Copy(VisitRequest visit) =>
        VisitRequest.Restore(
            visit.Id, visit.UnitId, visit.LandlordAccountId, visit.StudentAccountId,
            visit.Date, visit.Hour, visit.Note, visit.Status, visit.CancelReason,
            visit.CreatedAt, visit.UpdatedAt);
}
