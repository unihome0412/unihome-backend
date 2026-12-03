namespace UniHome.Application.Devices.Abstractions;

/// <summary>Trabajo de notificación push pendiente de enviar en segundo plano.</summary>
public abstract record PushNotificationJob(Guid RecipientAccountId);

/// <summary>
/// Nuevo mensaje de chat para el otro participante. A propósito no lleva el
/// texto del mensaje: el aviso push viaja por Expo y FCM, así que solo dice
/// quién escribió y en qué conversación. El nombre del remitente y el título de
/// la unidad se resuelven al enviar, fuera de la petición HTTP del chat.
/// </summary>
public sealed record ChatMessagePushJob(
    Guid RecipientAccountId,
    Guid SenderAccountId,
    Guid ConversationId,
    Guid UnitId) : PushNotificationJob(RecipientAccountId);

/// <summary>M15: qué pasó con la visita, para elegir el texto fijo del aviso.</summary>
public enum VisitPushKind
{
    /// <summary>Al arrendador: llegó una solicitud nueva.</summary>
    NuevaSolicitud,

    /// <summary>Al arrendador: el estudiante canceló.</summary>
    CanceladaPorEstudiante,

    /// <summary>Al estudiante: el arrendador confirmó.</summary>
    Confirmada,

    /// <summary>Al estudiante: el arrendador rechazó.</summary>
    Rechazada,

    /// <summary>Al estudiante: el arrendador canceló una visita confirmada.</summary>
    CanceladaPorArrendador
}

/// <summary>
/// M15: aviso de una visita. Solo lleva el id de la visita; el cuerpo es un
/// texto fijo sin nombres, correo, nota ni motivo.
/// </summary>
public sealed record VisitPushJob(
    Guid RecipientAccountId,
    Guid VisitId,
    VisitPushKind Kind) : PushNotificationJob(RecipientAccountId);

/// <summary>
/// Cola en memoria hacia el envío en segundo plano. <see cref="TryEnqueue"/>
/// nunca lanza ni espera: si la cola está llena o el push está apagado,
/// devuelve <c>false</c> y la operación que lo pidió sigue igual.
/// </summary>
public interface IPushNotificationQueue
{
    bool TryEnqueue(PushNotificationJob job);
}
