using System.Globalization;
using UniHome.Application.Devices.Abstractions;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Units.Abstractions;
using UniHome.Domain.Accounts;
using UniHome.Domain.Units;

namespace UniHome.Application.Devices;

/// <summary>
/// Resuelve un <see cref="PushNotificationJob"/> en mensajes concretos para los
/// tokens del destinatario, los envía y borra los que el proveedor reporta como
/// desinstalados. Corre fuera de la petición HTTP (ver
/// <c>PushNotificationWorker</c>), así que sus errores nunca afectan la
/// operación que originó la notificación.
/// </summary>
public sealed class PushNotificationDispatcher
{
    /// <summary>
    /// Cuerpo fijo del aviso de chat: el texto del mensaje nunca sale hacia
    /// Expo/FCM ni se muestra en la pantalla de bloqueo.
    /// </summary>
    public const string ChatMessageBody = "Toca para ver el mensaje";

    public const string VisitTitle = "Visitas";

    private const string FallbackSenderName = "UniHome";

    private readonly IDevicePushTokenRepository _tokens;
    private readonly IAccountRepository _accounts;
    private readonly IUnitRepository _units;
    private readonly IPushNotificationSender _sender;

    public PushNotificationDispatcher(
        IDevicePushTokenRepository tokens,
        IAccountRepository accounts,
        IUnitRepository units,
        IPushNotificationSender sender)
    {
        _tokens = tokens;
        _accounts = accounts;
        _units = units;
        _sender = sender;
    }

    public async Task DispatchAsync(PushNotificationJob job, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);

        var recipient = await _accounts
            .FindByIdAsync(job.RecipientAccountId, cancellationToken)
            .ConfigureAwait(false);

        if (recipient is null || recipient.Status != AccountStatus.Active)
        {
            return;
        }

        var tokens = await _tokens
            .ListByAccountAsync(job.RecipientAccountId, cancellationToken)
            .ConfigureAwait(false);

        if (tokens.Count == 0)
        {
            return;
        }

        var (title, body, data) = job switch
        {
            ChatMessagePushJob chat => await BuildChatMessageAsync(chat, cancellationToken).ConfigureAwait(false),
            VisitPushJob visit => BuildVisitMessage(visit),
            _ => throw new NotSupportedException($"Trabajo push no soportado: {job.GetType().Name}.")
        };

        var messages = tokens
            .Select(token => new PushMessage(token.Token, title, body, data))
            .ToArray();

        var result = await _sender.SendAsync(messages, cancellationToken).ConfigureAwait(false);

        if (result.UnregisteredTokens.Count > 0)
        {
            await _tokens
                .RemoveTokensAsync(result.UnregisteredTokens, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Título legible de la unidad para la cabecera del chat en la app, armado
    /// solo con tipo y ocupación (nunca dirección ni ubicación exacta).
    /// </summary>
    public static string BuildUnitTitle(Unit unit)
    {
        ArgumentNullException.ThrowIfNull(unit);

        var type = unit.Type switch
        {
            UnitType.Habitacion => "Habitación",
            UnitType.Departamento => "Departamento",
            UnitType.Estudio => "Estudio",
            _ => "Unidad"
        };

        // Concordancia de género: "Habitación Compartida", "Departamento Compartido".
        var feminine = unit.Type == UnitType.Habitacion;
        var occupancy = unit.Occupancy switch
        {
            Occupancy.Individual => "Individual",
            Occupancy.Compartida => feminine ? "Compartida" : "Compartido",
            _ => null
        };

        return occupancy is null ? type : $"{type} {occupancy}";
    }

    /// <summary>
    /// M15: texto fijo por tipo de evento. Nunca incluye nombres, correo, la
    /// nota del estudiante ni el motivo de rechazo o cancelación: el aviso pasa
    /// por Expo/FCM y se ve en la pantalla de bloqueo.
    /// </summary>
    public static string BuildVisitBody(VisitPushKind kind) => kind switch
    {
        VisitPushKind.NuevaSolicitud => "Tienes una nueva solicitud de visita",
        VisitPushKind.CanceladaPorEstudiante => "Una visita fue cancelada",
        VisitPushKind.Confirmada => "Tu visita fue confirmada",
        VisitPushKind.Rechazada => "Tu solicitud de visita fue rechazada",
        VisitPushKind.CanceladaPorArrendador => "Tu visita fue cancelada",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Tipo de aviso de visita no soportado.")
    };

    private static (string Title, string Body, IReadOnlyDictionary<string, string> Data) BuildVisitMessage(
        VisitPushJob job)
    {
        var data = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["tipo"] = "visita",
            ["visitaId"] = job.VisitId.ToString("D", CultureInfo.InvariantCulture)
        };

        return (VisitTitle, BuildVisitBody(job.Kind), data);
    }

    private async Task<(string Title, string Body, IReadOnlyDictionary<string, string> Data)> BuildChatMessageAsync(
        ChatMessagePushJob job,
        CancellationToken cancellationToken)
    {
        var sender = await _accounts
            .FindByIdAsync(job.SenderAccountId, cancellationToken)
            .ConfigureAwait(false);

        // Solo el nombre visible; nunca correo ni teléfono (HU-070).
        var senderName = sender is null || sender.Status == AccountStatus.Deleted
            ? FallbackSenderName
            : sender.FullName;

        var data = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["conversationId"] = job.ConversationId.ToString("D", CultureInfo.InvariantCulture),
            ["otherName"] = senderName
        };

        var unit = await _units.FindByIdAsync(job.UnitId, cancellationToken).ConfigureAwait(false);
        if (unit is not null)
        {
            data["unitTitle"] = BuildUnitTitle(unit);
        }

        return ($"Nuevo mensaje de {senderName}", ChatMessageBody, data);
    }
}
