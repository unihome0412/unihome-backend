using System.Collections.Concurrent;
using UniHome.Application.Devices.Abstractions;

namespace UniHome.IntegrationTests.TestSupport;

/// <summary>
/// Sustituye la Expo Push API en pruebas: captura los mensajes en lugar de
/// enviarlos, para que ninguna prueba haga llamadas reales a exp.host.
/// </summary>
public sealed class CapturingPushNotificationSender : IPushNotificationSender
{
    public ConcurrentQueue<PushMessage> Sent { get; } = new();

    public Task<PushSendResult> SendAsync(
        IReadOnlyList<PushMessage> messages,
        CancellationToken cancellationToken = default)
    {
        foreach (var message in messages)
        {
            Sent.Enqueue(message);
        }

        return Task.FromResult(PushSendResult.Empty);
    }

    /// <summary>Espera a que el worker en segundo plano envíe un mensaje al token.</summary>
    public async Task<PushMessage?> WaitForTokenAsync(string token, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var match = Sent.FirstOrDefault(message => message.Token == token);
            if (match is not null)
            {
                return match;
            }

            await Task.Delay(25);
        }

        return null;
    }
}
