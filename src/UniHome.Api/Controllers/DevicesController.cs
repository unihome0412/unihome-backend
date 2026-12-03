using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UniHome.Api.Contracts.Devices;
using UniHome.Application.Devices;

namespace UniHome.Api.Controllers;

/// <summary>
/// M14: tokens de notificaciones push (ExpoPushToken) del teléfono. El
/// <c>accountId</c> sale siempre del JWT, nunca del body.
/// </summary>
[ApiController]
[Route("api/v1/dispositivos")]
public sealed class DevicesController : AuthenticatedControllerBase
{
    private const int MaxRequestBytes = 2 * 1024;

    private readonly RegisterPushTokenService _register;
    private readonly UnregisterPushTokenService _unregister;

    public DevicesController(
        RegisterPushTokenService register,
        UnregisterPushTokenService unregister)
    {
        _register = register;
        _unregister = unregister;
    }

    /// <summary>EP-M14-01: registra o reasigna el token push del teléfono a la cuenta de la sesión.</summary>
    [HttpPost("push-token")]
    [Authorize]
    [RequestSizeLimit(MaxRequestBytes)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> RegisterPushToken(
        [FromBody] RegistrarPushTokenRequest request,
        CancellationToken cancellationToken)
    {
        if (Request.ContentLength is > MaxRequestBytes)
        {
            return CreateProblemResult(
                StatusCodes.Status413PayloadTooLarge,
                "La solicitud excede el tamaño permitido.");
        }

        if (!TryGetAccountId(out var accountId))
        {
            return CreateProblemResult(StatusCodes.Status401Unauthorized, "La sesión no es válida.");
        }

        Response.Headers.CacheControl = "no-store";

        var result = await _register
            .RegisterAsync(accountId, request.Token, request.Plataforma, cancellationToken)
            .ConfigureAwait(false);

        return ToActionResult(
            result,
            _ => NoContent(),
            notFoundDetail: "El recurso no existe.",
            forbiddenDetail: "La operación no está permitida.",
            conflictDetail: "La operación entra en conflicto con otra.",
            rateLimitedDetail: "Demasiados registros de dispositivo. Intenta de nuevo en un minuto.");
    }

    /// <summary>EP-M14-02: baja idempotente del token push; solo afecta tokens de la propia cuenta.</summary>
    [HttpDelete("push-token")]
    [Authorize]
    [RequestSizeLimit(MaxRequestBytes)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> UnregisterPushToken(
        [FromBody] EliminarPushTokenRequest request,
        CancellationToken cancellationToken)
    {
        if (Request.ContentLength is > MaxRequestBytes)
        {
            return CreateProblemResult(
                StatusCodes.Status413PayloadTooLarge,
                "La solicitud excede el tamaño permitido.");
        }

        if (!TryGetAccountId(out var accountId))
        {
            return CreateProblemResult(StatusCodes.Status401Unauthorized, "La sesión no es válida.");
        }

        Response.Headers.CacheControl = "no-store";

        var result = await _unregister
            .UnregisterAsync(accountId, request.Token, cancellationToken)
            .ConfigureAwait(false);

        return ToActionResult(
            result,
            _ => NoContent(),
            notFoundDetail: "El recurso no existe.",
            forbiddenDetail: "La operación no está permitida.",
            conflictDetail: "La operación entra en conflicto con otra.");
    }
}
