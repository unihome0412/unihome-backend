using UniHome.Domain.AdminAudit;

namespace UniHome.Application.AdminAudit.Abstractions;

public interface IAdminAuditRepository
{
    /// <summary>
    /// Inserta la entrada. A diferencia de los demás repositorios, nunca lanza:
    /// un fallo de almacenamiento se registra como error en el adaptador y se
    /// descarta, porque la bitácora jamás debe bloquear ni revertir la acción
    /// administrativa que ya se completó.
    /// </summary>
    Task AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default);
}
