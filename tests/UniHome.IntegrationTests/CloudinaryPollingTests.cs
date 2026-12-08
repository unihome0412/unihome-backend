using UniHome.IntegrationTests.TestSupport;

namespace UniHome.IntegrationTests;

public sealed class CloudinaryPollingTests
{
    [Fact]
    public async Task PollUntilAsync_RetornaCuandoLaCondicionSeCumple()
    {
        var attempts = 0;

        await CloudinaryPolling.PollUntilAsync(
            _ =>
            {
                attempts++;
                return Task.FromResult(attempts >= 2);
            },
            TimeSpan.FromSeconds(2),
            CancellationToken.None);

        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task PollUntilAsync_AgotaPlazoMaximoYNoDeclaraExito()
    {
        await Assert.ThrowsAsync<TimeoutException>(() =>
            CloudinaryPolling.PollUntilAsync(
                _ => Task.FromResult(false),
                TimeSpan.FromMilliseconds(100),
                CancellationToken.None));
    }

    [Fact]
    public async Task PollUntilAsync_CancelacionExternaSePropaga()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CloudinaryPolling.PollUntilAsync(
                _ => Task.FromResult(false),
                TimeSpan.FromSeconds(1),
                cancellation.Token));
    }
}
