using UniHome.Application.Identity.Abstractions;
using UniHome.IntegrationTests.TestSupport;

namespace UniHome.IntegrationTests;

public sealed class SessionFallbackApiFactory : UniHomeApiFactory
{
    public ControllableSessionDenylist SessionDenylist { get; } = new();

    public ToggleableRefreshSessionRepository SessionRepository { get; }

    public SessionFallbackApiFactory()
    {
        SessionRepository = new ToggleableRefreshSessionRepository(Sessions);
    }

    protected override ISessionDenylist? SessionDenylistOverride => SessionDenylist;

    protected override IRefreshSessionRepository? RefreshSessionRepositoryOverride =>
        SessionRepository;
}
