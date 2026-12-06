using System.Threading.Channels;
using Microsoft.Extensions.Options;
using UniHome.Application.Devices.Abstractions;
using UniHome.Infrastructure.Configuration;

namespace UniHome.Infrastructure.Push;

/// <summary>
/// Cola acotada en memoria entre la petición HTTP y <see cref="PushNotificationWorker"/>.
/// Si está llena, el aviso se descarta: una notificación push es un aviso de
/// mejor esfuerzo, nunca una garantía de negocio (el mensaje ya quedó guardado).
/// Con <c>Push:Enabled = false</c> no encola nada.
///
/// Limitaciones conocidas y deliberadas de esta implementación: no es durable
/// (un reinicio pierde los trabajos pendientes), no deduplica (dos envíos del
/// mismo trabajo pueden generar dos avisos), no reintenta y no tiene
/// confirmación de procesamiento. No debe presentarse como entrega exactly-once.
/// </summary>
public sealed class PushNotificationQueue : IPushNotificationQueue
{
    private readonly Channel<PushNotificationJob> _channel;
    private readonly bool _enabled;

    public PushNotificationQueue(IOptions<PushOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _enabled = options.Value.Enabled;
        _channel = Channel.CreateBounded<PushNotificationJob>(
            new BoundedChannelOptions(Math.Max(1, options.Value.QueueCapacity))
            {
                // Con Wait, TryWrite devuelve false si está llena (no espera);
                // DropWrite devolvería true aunque descartara el aviso.
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false
            });
    }

    public ChannelReader<PushNotificationJob> Reader => _channel.Reader;

    public bool TryEnqueue(PushNotificationJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return _enabled && _channel.Writer.TryWrite(job);
    }
}
