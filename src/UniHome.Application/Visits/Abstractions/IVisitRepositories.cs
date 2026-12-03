using UniHome.Domain.Visits;

namespace UniHome.Application.Visits.Abstractions;

/// <summary>Horario de visitas por arrendador (colección <c>horarios_visita</c>).</summary>
public interface IVisitScheduleRepository
{
    Task<LandlordVisitSchedule?> FindAsync(Guid landlordAccountId, CancellationToken cancellationToken = default);

    /// <summary>Reemplaza el horario completo del arrendador.</summary>
    Task SaveAsync(LandlordVisitSchedule schedule, CancellationToken cancellationToken = default);
}

/// <summary>Turno ocupado de un arrendador (fecha y hora locales).</summary>
public readonly record struct VisitSlotKey(DateOnly Date, int Hour);

/// <summary>Posición de paginación: la última visita devuelta.</summary>
public sealed record VisitCursor(DateTimeOffset CreatedAt, Guid Id);

public enum VisitListRole
{
    Estudiante,
    Arrendador
}

/// <summary>Solicitudes de visita (colección <c>visitas</c>).</summary>
public interface IVisitRequestRepository
{
    /// <summary>
    /// Inserta la visita. Devuelve <c>false</c>, sin insertar, si ya existe una
    /// visita activa del mismo arrendador en la misma fecha y hora (índice
    /// único parcial de M15-001).
    /// </summary>
    Task<bool> TryAddAsync(VisitRequest visit, CancellationToken cancellationToken = default);

    Task<VisitRequest?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Persiste el nuevo estado solo si en almacenamiento sigue en
    /// <paramref name="expectedStatus"/> (CAS). Devuelve <c>false</c> si otra
    /// petición lo cambió antes.
    /// </summary>
    Task<bool> TryUpdateStatusAsync(
        VisitRequest visit,
        VisitStatus expectedStatus,
        CancellationToken cancellationToken = default);

    Task<long> CountPendingByStudentAsync(Guid studentAccountId, CancellationToken cancellationToken = default);

    /// <summary>Turnos con visita activa del arrendador entre dos fechas locales (inclusive).</summary>
    Task<IReadOnlyList<VisitSlotKey>> ListActiveSlotsAsync(
        Guid landlordAccountId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken = default);

    /// <summary>Visitas de la cuenta en ese papel, más recientes primero, a partir del cursor.</summary>
    Task<IReadOnlyList<VisitRequest>> ListAsync(
        Guid accountId,
        VisitListRole role,
        VisitCursor? after,
        int limit,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Cancela todas las visitas activas donde la cuenta es estudiante o
    /// arrendador (suspensión o eliminación). Devuelve cuántas cambió.
    /// </summary>
    Task<long> CancelActiveForAccountAsync(
        Guid accountId,
        string reason,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);
}
