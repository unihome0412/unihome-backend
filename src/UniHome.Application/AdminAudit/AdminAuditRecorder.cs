using System.Diagnostics;
using UniHome.Application.AdminAudit.Abstractions;
using UniHome.Application.Identity.Abstractions;
using UniHome.Domain.AdminAudit;

namespace UniHome.Application.AdminAudit;

/// <summary>
/// Bloque 4 (auditoría): registra una acción administrativa después de que ya
/// se completó con éxito. <see cref="IAdminAuditRepository.AddAsync"/> nunca
/// lanza (ver su contrato): un fallo de la bitácora jamás debe revertir ni
/// bloquear la operación que ya ocurrió (suspender, reactivar, editar o
/// eliminar).
/// </summary>
public sealed class AdminAuditRecorder
{
    private readonly IAdminAuditRepository _repository;
    private readonly ISystemClock _clock;

    public AdminAuditRecorder(IAdminAuditRepository repository, ISystemClock clock)
    {
        _repository = repository;
        _clock = clock;
    }

    public Task RecordAsync(
        Guid actorAccountId,
        AdminAuditAction action,
        Guid targetAccountId,
        string? detail = null,
        CancellationToken cancellationToken = default)
    {
        var entry = AdminAuditEntry.Create(
            actorAccountId,
            action,
            targetAccountId,
            detail,
            Activity.Current?.Id,
            _clock.UtcNow);

        return _repository.AddAsync(entry, cancellationToken);
    }
}
