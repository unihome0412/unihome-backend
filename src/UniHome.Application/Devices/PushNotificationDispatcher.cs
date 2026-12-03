using System.Globalization;
using UniHome.Application.Devices.Abstractions;
using UniHome.Application.Identity.Abstractions;
using UniHome.Domain.Accounts;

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
    public const int MaxBodyLength = 140;
    private const string FallbackSenderName = "UniHome";

    private readonly IDevicePushTokenRepository _tokens;
    private readonly IAccountRepository _accounts;
    private readonly IPushNotificationSender _sender;

    public PushNotificationDispatcher(
        IDevicePushTokenRepository tokens,
        IAccountRepository accounts,
        IPushNotificationSender sender)
    {
        _tokens = tokens;
        _accounts = accounts;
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

        var body = job.MessagePreview.Length > MaxBodyLength
            ? job.MessagePreview[..MaxBodyLength]
            : job.MessagePreview;

        var data = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["conversationId"] = job.ConversationId.ToString("D", CultureInfo.InvariantCulture),
            ["otherName"] = senderName
        };

        return ($"Nuevo mensaje de {senderName}", body, data);
    }
}
