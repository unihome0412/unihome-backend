using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using UniHome.Application.Devices;

namespace UniHome.Infrastructure.Push;

/// <summary>
/// Consume <see cref="PushNotificationQueue"/> y envía cada aviso con
/// <see cref="PushNotificationDispatcher"/>. Un error al enviar se registra
/// (sin token ni contenido) y el worker sigue con el siguiente aviso; no hay
/// reintento ni confirmación persistente. El mensaje/visita que originó el
/// aviso ya está persistido, por lo que la pérdida de un push no pierde la
/// operación de negocio.
/// </summary>
public sealed class PushNotificationWorker : BackgroundService
{
    private readonly PushNotificationQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PushNotificationWorker> _logger;

    public PushNotificationWorker(
        PushNotificationQueue queue,
        IServiceScopeFactory scopeFactory,
        ILogger<PushNotificationWorker> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var job in _queue.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var dispatcher = scope.ServiceProvider.GetRequiredService<PushNotificationDispatcher>();
                    await dispatcher.DispatchAsync(job, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
#pragma warning disable CA1031 // Un aviso push fallido nunca debe detener el worker.
                catch (Exception exception)
#pragma warning restore CA1031
                {
                    _logger.LogWarning(
                        "No se pudo enviar una notificación push. Trabajo={JobType} Tipo={ExceptionType}",
                        job.GetType().Name,
                        exception.GetType().FullName);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Apagado normal del host.
        }
    }
}
