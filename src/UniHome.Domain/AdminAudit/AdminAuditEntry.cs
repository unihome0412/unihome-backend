namespace UniHome.Domain.AdminAudit;

/// <summary>
/// Bloque 4 (auditoría): acciones administrativas sobre una cuenta que deben
/// quedar registradas. <see cref="CuentaEliminada"/> cubre tanto la
/// autoeliminación (única vía de borrado que existe hoy) como una futura ruta
/// administrativa de eliminación.
/// </summary>
public enum AdminAuditAction
{
    CuentaSuspendida,
    CuentaReactivada,
    CuentaEditada,
    CuentaEliminada
}

/// <summary>
/// Entrada de la bitácora de auditoría administrativa (M13). Nunca contiene
/// datos personales: <see cref="Detail"/> es texto libre pero quien lo genera
/// (<c>AdminAuditRecorder</c>) solo describe qué cambió (p. ej. "campos:
/// correo, nombre"), nunca valores reales como correos o nombres.
/// </summary>
public sealed class AdminAuditEntry
{
    public const int MaxDetailLength = 300;

    private AdminAuditEntry(
        Guid id,
        Guid actorAccountId,
        AdminAuditAction action,
        Guid targetAccountId,
        string? detail,
        string? traceId,
        DateTimeOffset createdAt)
    {
        Id = id;
        ActorAccountId = actorAccountId;
        Action = action;
        TargetAccountId = targetAccountId;
        Detail = detail;
        TraceId = traceId;
        CreatedAt = createdAt;
    }

    public Guid Id { get; }

    public Guid ActorAccountId { get; }

    public AdminAuditAction Action { get; }

    public Guid TargetAccountId { get; }

    public string? Detail { get; }

    public string? TraceId { get; }

    public DateTimeOffset CreatedAt { get; }

    public static AdminAuditEntry Create(
        Guid actorAccountId,
        AdminAuditAction action,
        Guid targetAccountId,
        string? detail,
        string? traceId,
        DateTimeOffset now)
    {
        if (actorAccountId == Guid.Empty)
        {
            throw new ArgumentException("El actor es obligatorio.", nameof(actorAccountId));
        }

        if (targetAccountId == Guid.Empty)
        {
            throw new ArgumentException("La cuenta objetivo es obligatoria.", nameof(targetAccountId));
        }

        if (!Enum.IsDefined(action))
        {
            throw new ArgumentException("La acción no es válida.", nameof(action));
        }

        if (detail is not null && detail.Length > MaxDetailLength)
        {
            throw new ArgumentException(
                $"El detalle no debe superar {MaxDetailLength} caracteres.",
                nameof(detail));
        }

        return new AdminAuditEntry(Guid.NewGuid(), actorAccountId, action, targetAccountId, detail, traceId, now);
    }

    public static AdminAuditEntry Restore(
        Guid id,
        Guid actorAccountId,
        AdminAuditAction action,
        Guid targetAccountId,
        string? detail,
        string? traceId,
        DateTimeOffset createdAt) =>
        new(id, actorAccountId, action, targetAccountId, detail, traceId, createdAt);
}
