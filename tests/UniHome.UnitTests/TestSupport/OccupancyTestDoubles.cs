using UniHome.Application.OccupancyLinks.Abstractions;
using UniHome.Domain.OccupancyLinks;

namespace UniHome.UnitTests.TestSupport;

internal sealed class FakeOccupancyLinkRepository : IOccupancyLinkRepository
{
    private readonly object _gate = new();

    public List<OccupancyLink> Items { get; } = [];

    /// <summary>
    /// Resultados preparados para simular carreras entre la lectura inicial y
    /// la relectura posterior a una activación perdida.
    /// </summary>
    public Queue<OccupancyLink?> FindResults { get; } = new();

    public bool FailActivation { get; set; }

    public Exception? ActivationException { get; set; }

    public Task<OccupancyLink?> FindAsync(
        Guid tenantAccountId,
        Guid unitId,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (FindResults.Count > 0)
            {
                return Task.FromResult(FindResults.Dequeue());
            }

            return Task.FromResult(Items.SingleOrDefault(
                link => link.TenantAccountId == tenantAccountId && link.UnitId == unitId));
        }
    }

    public Task<bool> TryActivateAsync(
        OccupancyLink link,
        CancellationToken cancellationToken = default)
    {
        if (ActivationException is not null)
        {
            throw ActivationException;
        }

        if (FailActivation)
        {
            return Task.FromResult(false);
        }

        lock (_gate)
        {
            var existing = Items.SingleOrDefault(item =>
                item.TenantAccountId == link.TenantAccountId && item.UnitId == link.UnitId);

            if (existing is null)
            {
                Items.Add(link);
                return Task.FromResult(true);
            }

            if (existing.Status == OccupancyStatus.Activo)
            {
                return Task.FromResult(false);
            }

            existing.Reactivate(link.JoinedAt);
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
            var link = Items.SingleOrDefault(item =>
                item.TenantAccountId == tenantAccountId && item.UnitId == unitId);

            if (link is null || link.Status != OccupancyStatus.Activo)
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
            return Task.FromResult(Items.Any(
                link => link.TenantAccountId == tenantAccountId && link.Status == OccupancyStatus.Activo));
        }
    }

    public Task<IReadOnlyList<OccupancyLink>> ListActiveByUnitAsync(
        Guid unitId,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<OccupancyLink>>(Items
                .Where(link => link.UnitId == unitId && link.Status == OccupancyStatus.Activo)
                .OrderBy(link => link.JoinedAt)
                .ToArray());
        }
    }

    public Task<IReadOnlyList<OccupancyLink>> ListActiveByTenantAsync(
        Guid tenantAccountId,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<OccupancyLink>>(Items
                .Where(link => link.TenantAccountId == tenantAccountId && link.Status == OccupancyStatus.Activo)
                .OrderBy(link => link.JoinedAt)
                .ToArray());
        }
    }
}

internal sealed class FakeUnitInvitationRepository : IUnitInvitationRepository
{
    public List<UnitInvitation> Items { get; } = [];

    public Task<UnitInvitation?> FindLatestByUnitAsync(
        Guid unitId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Items
            .Where(invitation => invitation.UnitId == unitId)
            .OrderByDescending(invitation => invitation.CreatedAt)
            .FirstOrDefault());

    public Task<UnitInvitation?> FindByCodeAsync(
        string code,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Items.SingleOrDefault(
            invitation => string.Equals(invitation.Code, code, StringComparison.Ordinal)));

    public Task AddAsync(UnitInvitation invitation, CancellationToken cancellationToken = default)
    {
        if (Items.Any(item => string.Equals(item.Code, invitation.Code, StringComparison.Ordinal)))
        {
            throw new UniHome.Application.OccupancyLinks.Exceptions.DuplicateInvitationCodeException();
        }

        Items.Add(invitation);
        return Task.CompletedTask;
    }

    public Task ExpireActiveByUnitIdsAsync(
        IReadOnlyCollection<Guid> unitIds,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        for (var i = 0; i < Items.Count; i++)
        {
            var invitation = Items[i];

            if (unitIds.Contains(invitation.UnitId) && invitation.ExpiresAt > now)
            {
                Items[i] = UnitInvitation.Restore(
                    invitation.UnitId, invitation.Code, invitation.CreatedAt, now);
            }
        }

        return Task.CompletedTask;
    }
}

internal sealed class SequentialUnitInvitationCodeGenerator : IUnitInvitationCodeGenerator
{
    private readonly Queue<string> _codes;
    private int _counter;

    public SequentialUnitInvitationCodeGenerator(params string[] codes)
    {
        _codes = new Queue<string>(codes);
    }

    public string Generate() =>
        _codes.Count > 0 ? _codes.Dequeue() : $"CODE{++_counter:D4}";
}
