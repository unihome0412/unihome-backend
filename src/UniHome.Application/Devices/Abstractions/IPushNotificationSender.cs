namespace UniHome.Application.Devices.Abstractions;

/// <summary>Mensaje push ya resuelto para un token concreto.</summary>
public sealed record PushMessage(
    string Token,
    string Title,
    string Body,
    IReadOnlyDictionary<string, string> Data);

/// <summary>
/// Resultado de un envío. <see cref="UnregisteredTokens"/> son los tokens que
/// el proveedor reportó como desinstalados (<c>DeviceNotRegistered</c>) y deben
/// borrarse.
/// </summary>
public sealed record PushSendResult(IReadOnlyList<string> UnregisteredTokens)
{
    public static PushSendResult Empty { get; } = new([]);
}

/// <summary>Puerto hacia el proveedor de push (Expo en producción).</summary>
public interface IPushNotificationSender
{
    Task<PushSendResult> SendAsync(
        IReadOnlyList<PushMessage> messages,
        CancellationToken cancellationToken = default);
}
