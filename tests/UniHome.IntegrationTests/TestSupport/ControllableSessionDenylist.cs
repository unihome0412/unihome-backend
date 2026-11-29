using UniHome.Application.Identity.Abstractions;

namespace UniHome.IntegrationTests.TestSupport;

/// <summary>
/// Denylist controlable para probar el camino rápido, la caída de Redis y la
/// recuperación. No simula HTTP: ejerce las decisiones reales del middleware JWT
/// y del validador de sesión.
/// </summary>
public sealed class ControllableSessionDenylist : ISessionDenylist
{
    private readonly object _gate = new();
    private readonly HashSet<Guid> _denied = [];

    public SessionDenialStatus Status { get; set; } = SessionDenialStatus.NotDenied;

    public bool FailWrites { get; set; }

    public int CheckCalls { get; private set; }

    public int DenyCalls { get; private set; }

    public Task DenyAsync(
        Guid sessionId,
        TimeSpan ttl,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            DenyCalls++;

            if (FailWrites || Status == SessionDenialStatus.Unavailable)
            {
                // La escritura se pierde; MongoDB sigue siendo autoritativo.
                return Task.CompletedTask;
            }

            _denied.Add(sessionId);
        }

        return Task.CompletedTask;
    }

    public Task<SessionDenialStatus> CheckAsync(
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            CheckCalls++;

            if (Status == SessionDenialStatus.Unavailable)
            {
                return Task.FromResult(SessionDenialStatus.Unavailable);
            }

            return Task.FromResult(
                _denied.Contains(sessionId)
                    ? SessionDenialStatus.Blocked
                    : SessionDenialStatus.NotDenied);
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            Status = SessionDenialStatus.NotDenied;
            FailWrites = false;
            _denied.Clear();
            CheckCalls = 0;
            DenyCalls = 0;
        }
    }
}
