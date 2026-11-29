using UniHome.Application.Abstractions.RateLimiting;
using UniHome.Application.Abstractions.Storage;

namespace UniHome.IntegrationTests.TestSupport;

public sealed class ControllableRateLimiterReadinessProbe : IRateLimiterReadinessProbe
{
    public RateLimiterReadiness Next { get; set; } = RateLimiterReadiness.Ready();

    public Task<RateLimiterReadiness> CheckReadinessAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Next);
}

public sealed class ControllableStorageReadinessProbe : IStorageReadinessProbe
{
    public StorageReadiness Next { get; set; } = StorageReadiness.Ready();

    public Task<StorageReadiness> CheckAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Next);
}
