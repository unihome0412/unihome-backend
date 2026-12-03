using UniHome.Domain.Devices;

namespace UniHome.Application.Devices.Abstractions;

public interface IDevicePushTokenRepository
{
    /// <summary>
    /// Inserta o reemplaza por <see cref="DevicePushToken.Token"/>. Si el token
    /// estaba ligado a otra cuenta, queda reasignado a la nueva.
    /// </summary>
    Task UpsertAsync(DevicePushToken pushToken, CancellationToken cancellationToken = default);

    /// <summary>Borra el token solo si pertenece a la cuenta; no falla si no existe.</summary>
    Task RemoveAsync(Guid accountId, string token, CancellationToken cancellationToken = default);

    Task RemoveAllForAccountAsync(Guid accountId, CancellationToken cancellationToken = default);

    /// <summary>Borra los tokens indicados sin importar la cuenta (p. ej. <c>DeviceNotRegistered</c>).</summary>
    Task RemoveTokensAsync(IReadOnlyCollection<string> tokens, CancellationToken cancellationToken = default);

    /// <summary>Tokens de la cuenta, del más reciente al más antiguo por <see cref="DevicePushToken.UpdatedAt"/>.</summary>
    Task<IReadOnlyList<DevicePushToken>> ListByAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default);
}
