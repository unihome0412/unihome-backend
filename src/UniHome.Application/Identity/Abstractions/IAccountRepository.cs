using UniHome.Application.Identity.Sessions;
using UniHome.Domain.Accounts;

namespace UniHome.Application.Identity.Abstractions;

/// <summary>
/// Puerto de persistencia de cuentas. La unicidad del correo normalizado es
/// responsabilidad del adaptador (índice único), no solo de una comprobación previa.
/// </summary>
public interface IAccountRepository
{
    Task AddAsync(Account account, CancellationToken cancellationToken = default);

    Task<Account?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lectura mínima por clave primaria para autorizar una petición autenticada.
    /// Proyecta solo estado y confirmación de correo, sin hash de contraseña ni
    /// datos de verificación. Devuelve null si la cuenta no existe.
    /// </summary>
    Task<AccountAccessState?> FindAccessStateAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<Account?> FindByEmailAsync(EmailAddress email, CancellationToken cancellationToken = default);

    Task UpdateAsync(Account account, CancellationToken cancellationToken = default);

    /// <summary>
    /// Cambia el hash de contraseña de una cuenta activa y confirmada solo si el
    /// hash actual coincide con <paramref name="expectedPasswordHash"/>. Es una
    /// actualización atómica de un documento, no una transacción multi-documento.
    /// Devuelve false si la cuenta no existe, no está habilitada o el hash cambió
    /// de forma concurrente.
    /// </summary>
    Task<bool> TryChangePasswordAsync(
        Guid accountId,
        string expectedPasswordHash,
        string newPasswordHash,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// EP-M13 (HU-073): cuentas no eliminadas cuyo nombre o correo contiene
    /// <paramref name="query"/> (sin distinguir mayúsculas), o todas si es
    /// nulo o vacío. La paginación por categoría la aplica el servicio de
    /// aplicación, porque la categoría depende de las unidades de la cuenta.
    /// </summary>
    Task<IReadOnlyList<Account>> SearchAsync(
        string? query,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Bloque 4: de la lista dada, los ids que están <c>Suspended</c> o
    /// <c>Deleted</c>, para excluir del contenido público las unidades y
    /// propiedades de esas cuentas sin consultar una por una.
    /// </summary>
    Task<IReadOnlySet<Guid>> ListBlockedIdsAsync(
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken = default);
}
