using UniHome.Domain.Accounts;

namespace UniHome.Application.Identity.Sessions;

/// <summary>
/// Proyección mínima de una cuenta para autorizar una petición autenticada.
/// Evita cargar el hash de contraseña y los datos de verificación en cada
/// validación de access token.
/// </summary>
public sealed record AccountAccessState(
    Guid AccountId,
    AccountStatus Status,
    bool IsEmailConfirmed);
