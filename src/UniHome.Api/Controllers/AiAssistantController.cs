using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using UniHome.Api.Configuration;
using UniHome.Api.Contracts.Ai;
using UniHome.Application.Abstractions.RateLimiting;
using UniHome.Application.Ai;

namespace UniHome.Api.Controllers;

/// <summary>
/// Asistentes con IA generativa ejecutados 100% en servidor (sin claves API en
/// el cliente móvil y sin enviar PII al proveedor externo).
/// </summary>
[ApiController]
[Route("api/v1")]
public sealed class AiAssistantController : AuthenticatedControllerBase
{
    private const long MaxRequestBytes = 8 * 1024;

    private readonly SearchAssistantService _searchAssistant;
    private readonly ListingDraftAssistantService _draftAssistant;
    private readonly IOptions<AuthRateLimitOptions> _rateLimitOptions;

    public AiAssistantController(
        SearchAssistantService searchAssistant,
        ListingDraftAssistantService draftAssistant,
        IOptions<AuthRateLimitOptions> rateLimitOptions)
    {
        _searchAssistant = searchAssistant;
        _draftAssistant = draftAssistant;
        _rateLimitOptions = rateLimitOptions;
    }

    /// <summary>
    /// EP-M04-IA: búsqueda inteligente en lenguaje natural para estudiantes
    /// (invitados o autenticados). Devuelve filtros interpretados y unidades reales.
    /// </summary>
    [HttpPost("exploracion/busqueda-ia")]
    [AllowAnonymous]
    [RequestSizeLimit(MaxRequestBytes)]
    [ProducesResponseType(typeof(BusquedaIaResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> SearchWithAi(
        [FromBody] BusquedaIaRequest request,
        CancellationToken cancellationToken)
    {
        if (Request.ContentLength is > MaxRequestBytes)
        {
            return CreateProblemResult(
                StatusCodes.Status413PayloadTooLarge,
                "La solicitud excede el tamaño permitido.");
        }

        Response.Headers.CacheControl = "no-store";

        var accountId = TryGetAccountId(out var parsedId) ? parsedId : (Guid?)null;
        var partitionKey = accountId is not null
            ? "acc:" + accountId.Value.ToString("N")
            : "ip:" + ClientIpHasher.Hash(
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                _rateLimitOptions.Value.IpHashSalt);

        var result = await _searchAssistant
            .SearchAsync(
                new AiSearchCommand(
                    request.Consulta,
                    request.UniversidadId,
                    request.Page,
                    request.PageSize,
                    accountId,
                    partitionKey),
                cancellationToken)
            .ConfigureAwait(false);

        return result.Status switch
        {
            AiAssistantStatus.Success => Ok(BusquedaIaResponse.FromView(result.Value!)),
            AiAssistantStatus.ValidationFailed => CreateValidationResult(result.ValidationErrors),
            AiAssistantStatus.RateLimited => CreateProblemResult(
                StatusCodes.Status429TooManyRequests,
                "Has realizado demasiadas búsquedas con IA. Intenta de nuevo en un minuto."),
            _ => CreateProblemResult(
                StatusCodes.Status503ServiceUnavailable,
                "El asistente de búsqueda con IA no está disponible en este momento.")
        };
    }

    /// <summary>
    /// EP-M05-IA: redacta propuestas claras de información de zona y reglas de
    /// convivencia para arrendadores autenticados.
    /// </summary>
    [HttpPost("asistente/redaccion-espacio")]
    [Authorize]
    [RequestSizeLimit(MaxRequestBytes)]
    [ProducesResponseType(typeof(RedaccionEspacioResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> GenerateListingDraft(
        [FromBody] RedaccionEspacioRequest request,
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
            return CreateProblemResult(
                StatusCodes.Status401Unauthorized,
                "La sesión no es válida.");
        }

        Response.Headers.CacheControl = "no-store";

        var result = await _draftAssistant
            .GenerateAsync(
                new ListingDraftCommand(
                    accountId,
                    request.TipoPropiedad,
                    request.Colonia,
                    request.UniversidadId,
                    request.NotasZona,
                    request.NotasReglas),
                cancellationToken)
            .ConfigureAwait(false);

        return result.Status switch
        {
            AiAssistantStatus.Success => Ok(RedaccionEspacioResponse.FromSuggestion(result.Value!)),
            AiAssistantStatus.ValidationFailed => CreateValidationResult(result.ValidationErrors),
            AiAssistantStatus.RateLimited => CreateProblemResult(
                StatusCodes.Status429TooManyRequests,
                "Has realizado demasiadas solicitudes al asistente de redacción. Intenta de nuevo en un minuto."),
            _ => CreateProblemResult(
                StatusCodes.Status503ServiceUnavailable,
                "El asistente de redacción con IA no está disponible en este momento.")
        };
    }
}
