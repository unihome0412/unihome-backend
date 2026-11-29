namespace UniHome.Application.Identity.Sessions;

/// <summary>
/// Proyección mínima de una sesión de refresh para decidir si un access token
/// puede continuar. No contiene hashes, motivos de revocación ni el historial de
/// tokens rotados: la validación por petición no debe transferir un documento
/// que crece con cada rotación.
/// </summary>
public sealed record SessionAccessState(
    Guid SessionId,
    Guid AccountId,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? RevokedAt);
