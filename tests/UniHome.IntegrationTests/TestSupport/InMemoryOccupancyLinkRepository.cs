using UniHome.Application.OccupancyLinks.Abstractions;
using UniHome.Domain.OccupancyLinks;

namespace UniHome.IntegrationTests.TestSupport;

public sealed class InMemoryOccupancyLinkRepository : IOccupancyLinkRepository
{
    private readonly object _gate = new();
    private readonly Dictionary<(Guid Tenant, Guid Unit), OccupancyLink> _links = [];

    public bool FailActivation { get; set; }

    public Task<OccupancyLink?> FindAsync(
        Guid tenantAccountId,
        Guid unitId,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _links.TryGetValue((tenantAccountId, unitId), out var link);
            return Task.FromResult(link);
        }
    }

    public Task<bool> TryActivateAsync(
        OccupancyLink link,
        CancellationToken cancellationToken = default)
    {
        if (FailActivation)
        {
            return Task.FromResult(false);
        }

        lock (_gate)
        {
            if (_links.TryGetValue((link.TenantAccountId, link.UnitId), out var existing))
            {
                if (existing.Status == OccupancyStatus.Activo)
                {
                    return Task.FromResult(false);
                }

                existing.Reactivate(link.JoinedAt);
                return Task.FromResult(true);
            }

            _links[(link.TenantAccountId, link.UnitId)] = link;
            return Task.FromResult(true);
        }
    }

    public Task<bool> TryEndActiveAsync(
        Guid tenantAccountId,
        Guid unitId,
        OccupancyEndReason reason,
        DateTimeOffset endedAt,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!_links.TryGetValue((tenantAccountId, unitId), out var link) ||
                link.Status != OccupancyStatus.Activo)
            {
                return Task.FromResult(false);
            }

            link.End(reason, endedAt);
            return Task.FromResult(true);
        }
    }

    public Task<bool> HasActiveLinkAsync(
        Guid tenantAccountId,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_links.Values.Any(
                link => link.TenantAccountId == tenantAccountId &&
                        link.Status == OccupancyStatus.Activo));
        }
    }

    public Task<IReadOnlyList<OccupancyLink>> ListActiveByUnitAsync(
        Guid unitId,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            IReadOnlyList<OccupancyLink> items = _links.Values
                .Where(link => link.UnitId == unitId && link.Status == OccupancyStatus.Activo)
                .OrderBy(link => link.JoinedAt)
                .ToArray();
            return Task.FromResult(items);
        }
    }

    public Task<IReadOnlyList<OccupancyLink>> ListActiveByTenantAsync(
        Guid tenantAccountId,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            IReadOnlyList<OccupancyLink> items = _links.Values
                .Where(link => link.TenantAccountId == tenantAccountId && link.Status == OccupancyStatus.Activo)
                .OrderBy(link => link.JoinedAt)
                .ToArray();
            return Task.FromResult(items);
        }
    }
}
