namespace UniHome.Application.Identity.Abstractions;

/// <summary>
/// Resultado de consultar la denylist de sesiones. MongoDB es la fuente
/// autoritativa; la denylist solo permite denegar antes cuando ya contiene el
/// bloqueo. <see cref="NotDenied"/> y <see cref="Unavailable"/> obligan a
/// validar la sesión durable; una clave ausente no es prueba de sesión válida.
/// </summary>
public enum SessionDenialStatus
{
    /// <summary>La denylist respondió y el sid no está bloqueado.</summary>
    NotDenied,

    /// <summary>La denylist respondió y el sid está bloqueado.</summary>
    Blocked,

    /// <summary>No fue posible consultar la denylist (Redis no disponible).</summary>
    Unavailable
}

/// <summary>
/// Denylist complementaria de tokens de acceso ya emitidos, por <c>sid</c>
/// (identificador de la sesión de refresh que los originó). La revocación
/// durable vive en <see cref="IRefreshSessionRepository"/> y se consulta en
/// cada petición; esta denylist solo evita llegar a MongoDB cuando ya conoce
/// un bloqueo.
/// </summary>
public interface ISessionDenylist
{
    /// <summary>
    /// Deniega <paramref name="sessionId"/> por <paramref name="ttl"/>. El TTL
    /// debe ser al menos la vigencia restante del token de acceso: pasado ese
    /// tiempo el propio token ya expiró y la entrada deja de ser necesaria.
    /// </summary>
    Task DenyAsync(Guid sessionId, TimeSpan ttl, CancellationToken cancellationToken = default);

    /// <summary>
    /// Consulta el estado del <paramref name="sessionId"/>. No devuelve un
    /// booleano porque <see cref="SessionDenialStatus.Unavailable"/> no debe
    /// confundirse con una sesión válida: en ambos casos no bloqueados se
    /// consulta la sesión durable en MongoDB.
    /// </summary>
    Task<SessionDenialStatus> CheckAsync(
        Guid sessionId,
        CancellationToken cancellationToken = default);
}
