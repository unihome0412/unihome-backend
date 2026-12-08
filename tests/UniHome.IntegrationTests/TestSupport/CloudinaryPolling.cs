namespace UniHome.IntegrationTests.TestSupport;


/// <summary>
/// Sondeo acotado y cancelable para verificaciones de integración. No se usa
/// en el camino productivo de la API.
/// </summary>
internal static class CloudinaryPolling
{
    internal static async Task PollUntilAsync(
        Func<CancellationToken, Task<bool>> condition,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(condition);
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken);
        deadline.CancelAfter(timeout);

        try
        {
            while (true)
            {
                deadline.Token.ThrowIfCancellationRequested();

                if (await condition(deadline.Token))
                {
                    return;
                }

                await Task.Delay(
                    TimeSpan.FromMilliseconds(100),
                    deadline.Token);
            }
        }
        catch (OperationCanceledException)
            when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(
                "El plazo máximo de propagación de Cloudinary se agotó.");
        }
    }
}
