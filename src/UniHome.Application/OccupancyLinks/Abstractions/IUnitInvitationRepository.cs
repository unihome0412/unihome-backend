using UniHome.Domain.OccupancyLinks;

namespace UniHome.Application.OccupancyLinks.Abstractions;

public interface IUnitInvitationRepository
{
    /// <summary>Invitación más reciente de la unidad, vigente o no.</summary>
    Task<UnitInvitation?> FindLatestByUnitAsync(
        Guid unitId,
        CancellationToken cancellationToken = default);

    Task<UnitInvitation?> FindByCodeAsync(
        string code,
        CancellationToken cancellationToken = default);

    Task AddAsync(UnitInvitation invitation, CancellationToken cancellationToken = default);

    /// <summary>
    /// Bloque 4: vence de inmediato las invitaciones vigentes de estas unidades
    /// (p. ej. al suspender/eliminar al propietario), sin reescribir las que ya
    /// estaban vencidas. No reactiva nada al revertir: solo avanza
    /// <c>expiresAt</c>, nunca lo retrocede.
    /// </summary>
    Task ExpireActiveByUnitIdsAsync(
        IReadOnlyCollection<Guid> unitIds,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);
}
