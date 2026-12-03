using UniHome.Application.Common;
using UniHome.Application.Devices.Abstractions;
using UniHome.Domain.Devices;

namespace UniHome.Application.Devices;

/// <summary>
/// EP-M14-02: baja idempotente del token push. Solo borra si el token es de la
/// cuenta del JWT; si es de otra cuenta, no hace nada y responde igual.
/// </summary>
public sealed class UnregisterPushTokenService
{
    private readonly IDevicePushTokenRepository _tokens;

    public UnregisterPushTokenService(IDevicePushTokenRepository tokens)
    {
        _tokens = tokens;
    }

    public async Task<OperationResult<bool>> UnregisterAsync(
        Guid accountId,
        string? token,
        CancellationToken cancellationToken = default)
    {
        var trimmedToken = token?.Trim();

        if (!DevicePushToken.IsValidToken(trimmedToken))
        {
            return OperationResult<bool>.ValidationFailed(
                "token",
                "El token push es obligatorio y debe tener el formato ExponentPushToken[...].");
        }

        await _tokens.RemoveAsync(accountId, trimmedToken!, cancellationToken).ConfigureAwait(false);
        return OperationResult<bool>.Success(true);
    }
}
