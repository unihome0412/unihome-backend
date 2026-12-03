namespace UniHome.Application.Devices.Abstractions;

/// <summary>Trabajo de notificación push pendiente de enviar en segundo plano.</summary>
public abstract record PushNotificationJob(Guid RecipientAccountId);

/// <summary>
/// Nuevo mensaje de chat para el otro participante. El nombre del remitente se
/// resuelve al enviar, fuera de la petición HTTP del chat.
/// </summary>
public sealed record ChatMessagePushJob(
    Guid RecipientAccountId,
    Guid SenderAccountId,
    Guid ConversationId,
    string MessagePreview) : PushNotificationJob(RecipientAccountId);

/// <summary>
/// Cola en memoria hacia el envío en segundo plano. <see cref="TryEnqueue"/>
/// nunca lanza ni espera: si la cola está llena o el push está apagado,
/// devuelve <c>false</c> y la operación que lo pidió sigue igual.
/// </summary>
public interface IPushNotificationQueue
{
    bool TryEnqueue(PushNotificationJob job);
}
