using UniHome.Application.Identity.Abstractions;
using UniHome.IntegrationTests.TestSupport;

namespace UniHome.IntegrationTests;

/// <summary>
/// Instancia de API que comparte cuentas y sesiones con otras instancias, pero
/// mantiene su propia denylist local. Permite simular un reinicio de la API o
/// dos réplicas con estados de Redis diferentes sobre el mismo Mongo durable.
/// </summary>
public sealed class SharedStateApiFactory : UniHomeApiFactory
{
    private readonly InMemoryAccountRepository _accounts;

    public SharedStateApiFactory(
        InMemoryAccountRepository accounts,
        InMemoryRefreshSessionRepository sessions)
    {
        _accounts = accounts;
        SessionStore = new ToggleableRefreshSessionRepository(sessions);
    }

    public ControllableSessionDenylist SessionDenylist { get; } = new();

    /// <summary>Contador de lecturas de sesión realizadas por esta instancia.</summary>
    public ToggleableRefreshSessionRepository SessionStore { get; }

    protected override IAccountRepository? AccountRepositoryOverride => _accounts;

    protected override IRefreshSessionRepository? RefreshSessionRepositoryOverride =>
        SessionStore;

    protected override ISessionDenylist? SessionDenylistOverride => SessionDenylist;
}
