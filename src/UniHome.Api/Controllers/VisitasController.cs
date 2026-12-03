using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UniHome.Api.Contracts.Visits;
using UniHome.Application.Visits;
using UniHome.Application.Visits.Abstractions;
using UniHome.Domain.Visits;

namespace UniHome.Api.Controllers;

/// <summary>
/// EP-M15: horarios y solicitudes de visita a unidades. La cuenta siempre sale
/// del claim <c>sub</c>; una visita ajena responde 404. Todas las respuestas
/// llevan <c>Cache-Control: no-store</c> porque incluyen nombres (y, al
/// arrendador de una visita confirmada, el correo del estudiante).
/// </summary>
[ApiController]
[Authorize]
public sealed class VisitasController : AuthenticatedControllerBase
{
    private const long MaxRequestBytes = 8 * 1024;
    private const string NotFoundUnit = "La unidad no existe.";
    private const string NotFoundVisit = "La visita no existe.";
    private const string Forbidden = "La cuenta no está autorizada para esta operación.";

    private readonly VisitScheduleService _schedules;
    private readonly GetUnitVisitAvailabilityService _availability;
    private readonly RequestVisitService _request;
    private readonly ListVisitsService _list;
    private readonly ChangeVisitStatusService _changeStatus;

    public VisitasController(
        VisitScheduleService schedules,
        GetUnitVisitAvailabilityService availability,
        RequestVisitService request,
        ListVisitsService list,
        ChangeVisitStatusService changeStatus)
    {
        _schedules = schedules;
        _availability = availability;
        _request = request;
        _list = list;
        _changeStatus = changeStatus;
    }

    /// <summary>EP-M15-01: horario de visitas de la cuenta (como arrendador).</summary>
    [HttpGet("api/v1/mis-horarios-visita")]
    [ProducesResponseType(typeof(LandlordVisitScheduleResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> GetMySchedule(CancellationToken cancellationToken)
    {
        if (!TryGetAccountId(out var accountId))
        {
            return CreateProblemResult(StatusCodes.Status401Unauthorized, "La sesión no es válida.");
        }

        Response.Headers.CacheControl = "no-store";
        var schedule = await _schedules.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        return Ok(LandlordVisitScheduleResponse.FromDomain(schedule));
    }

    /// <summary>EP-M15-02: reemplaza el horario de visitas; aplica a todas las unidades de la cuenta.</summary>
    [HttpPut("api/v1/mis-horarios-visita")]
    [RequestSizeLimit(MaxRequestBytes)]
    [ProducesResponseType(typeof(LandlordVisitScheduleResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> ReplaceMySchedule(
        [FromBody] LandlordVisitScheduleRequest request,
        CancellationToken cancellationToken)
    {
        if (Request.ContentLength is > MaxRequestBytes)
        {
            return CreateProblemResult(StatusCodes.Status413PayloadTooLarge, "La solicitud excede el tamaño permitido.");
        }

        if (!TryGetAccountId(out var accountId))
        {
            return CreateProblemResult(StatusCodes.Status401Unauthorized, "La sesión no es válida.");
        }

        Response.Headers.CacheControl = "no-store";

        var slotsByDay = request.SlotsByDay?.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<string?>?)pair.Value,
            StringComparer.Ordinal);

        var result = await _schedules
            .ReplaceAsync(accountId, request.Days, request.Slots, slotsByDay, cancellationToken)
            .ConfigureAwait(false);

        return ToActionResult(
            result,
            value => Ok(LandlordVisitScheduleResponse.FromDomain(value)),
            notFoundDetail: NotFoundUnit,
            forbiddenDetail: Forbidden,
            conflictDetail: "No se pudo completar la operación.");
    }

    /// <summary>EP-M15-03: turnos libres del dueño de la unidad para los próximos 14 días.</summary>
    [HttpGet("api/v1/unidades/{unitId:guid}/horarios-visita")]
    [ProducesResponseType(typeof(UnitVisitAvailabilityResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> GetUnitAvailability(Guid unitId, CancellationToken cancellationToken)
    {
        if (!TryGetAccountId(out _))
        {
            return CreateProblemResult(StatusCodes.Status401Unauthorized, "La sesión no es válida.");
        }

        Response.Headers.CacheControl = "no-store";
        var result = await _availability.GetAsync(unitId, cancellationToken).ConfigureAwait(false);

        return ToActionResult(
            result,
            value => Ok(UnitVisitAvailabilityResponse.FromView(value)),
            notFoundDetail: NotFoundUnit,
            forbiddenDetail: Forbidden,
            conflictDetail: "No se pudo completar la operación.");
    }

    /// <summary>EP-M15-04: el estudiante solicita un turno de visita.</summary>
    [HttpPost("api/v1/unidades/{unitId:guid}/visitas")]
    [RequestSizeLimit(MaxRequestBytes)]
    [ProducesResponseType(typeof(VisitRequestItemResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> RequestVisit(
        Guid unitId,
        [FromBody] CreateVisitRequest request,
        CancellationToken cancellationToken)
    {
        if (Request.ContentLength is > MaxRequestBytes)
        {
            return CreateProblemResult(StatusCodes.Status413PayloadTooLarge, "La solicitud excede el tamaño permitido.");
        }

        if (!TryGetAccountId(out var accountId))
        {
            return CreateProblemResult(StatusCodes.Status401Unauthorized, "La sesión no es válida.");
        }

        Response.Headers.CacheControl = "no-store";

        var result = await _request
            .RequestAsync(accountId, unitId, request.FechaIso, request.Time, request.Note, cancellationToken)
            .ConfigureAwait(false);

        return ToActionResult(
            result,
            value => StatusCode(StatusCodes.Status201Created, VisitRequestItemResponse.FromView(value)),
            notFoundDetail: NotFoundUnit,
            forbiddenDetail: Forbidden,
            conflictDetail: "El horario ya no está disponible.",
            unprocessableDetail: "La solicitud de visita no cumple una regla de negocio.");
    }

    /// <summary>EP-M15-05: visitas de la cuenta como estudiante o arrendador, paginadas con cursor.</summary>
    [HttpGet("api/v1/visitas")]
    [ProducesResponseType(typeof(VisitListResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> List(
        [FromQuery(Name = "rol")] string? rol,
        [FromQuery(Name = "cursor")] string? cursor,
        [FromQuery(Name = "limite")] int? limite,
        CancellationToken cancellationToken)
    {
        if (!TryGetAccountId(out var accountId))
        {
            return CreateProblemResult(StatusCodes.Status401Unauthorized, "La sesión no es válida.");
        }

        Response.Headers.CacheControl = "no-store";

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        VisitListRole role = default;

        switch (rol)
        {
            case "estudiante":
                role = VisitListRole.Estudiante;
                break;
            case "arrendador":
                role = VisitListRole.Arrendador;
                break;
            default:
                errors["rol"] = ["rol debe ser 'estudiante' o 'arrendador'."];
                break;
        }

        VisitCursor? after = null;

        if (cursor is not null && !VisitCursorCodec.TryDecode(cursor, out after))
        {
            errors["cursor"] = ["El cursor no es válido."];
        }

        if (limite is < 1 or > ListVisitsService.MaxLimit)
        {
            errors["limite"] = [$"limite debe estar entre 1 y {ListVisitsService.MaxLimit}."];
        }

        if (errors.Count > 0)
        {
            return CreateValidationResult(errors);
        }

        var page = await _list.ListAsync(accountId, role, after, limite, cancellationToken).ConfigureAwait(false);
        return Ok(VisitListResponse.FromPage(page));
    }

    /// <summary>EP-M15-06: confirma, rechaza o cancela una visita según el papel de la cuenta en ella.</summary>
    [HttpPatch("api/v1/visitas/{requestId:guid}/estado")]
    [RequestSizeLimit(MaxRequestBytes)]
    [ProducesResponseType(typeof(VisitRequestItemResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> ChangeStatus(
        Guid requestId,
        [FromBody] ChangeVisitStatusRequest request,
        CancellationToken cancellationToken)
    {
        if (Request.ContentLength is > MaxRequestBytes)
        {
            return CreateProblemResult(StatusCodes.Status413PayloadTooLarge, "La solicitud excede el tamaño permitido.");
        }

        if (!TryGetAccountId(out var accountId))
        {
            return CreateProblemResult(StatusCodes.Status401Unauthorized, "La sesión no es válida.");
        }

        Response.Headers.CacheControl = "no-store";

        // Solo los cuatro nombres exactos; nunca valores numéricos.
        VisitStatus? target = request.Status switch
        {
            nameof(VisitStatus.Pendiente) => VisitStatus.Pendiente,
            nameof(VisitStatus.Confirmada) => VisitStatus.Confirmada,
            nameof(VisitStatus.Rechazada) => VisitStatus.Rechazada,
            nameof(VisitStatus.Cancelada) => VisitStatus.Cancelada,
            _ => null
        };

        var result = await _changeStatus
            .ChangeAsync(accountId, requestId, target, request.CancelReason, cancellationToken)
            .ConfigureAwait(false);

        return ToActionResult(
            result,
            value => Ok(VisitRequestItemResponse.FromView(value)),
            notFoundDetail: NotFoundVisit,
            forbiddenDetail: Forbidden,
            conflictDetail: "La visita no admite ese cambio de estado.");
    }
}
