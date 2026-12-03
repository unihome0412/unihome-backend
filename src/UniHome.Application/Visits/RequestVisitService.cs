using UniHome.Application.Abstractions.RateLimiting;
using UniHome.Application.Common;
using UniHome.Application.Devices.Abstractions;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Visits.Abstractions;
using UniHome.Domain.Visits;

namespace UniHome.Application.Visits;

/// <summary>
/// EP-M15 (<c>POST /unidades/{unitId}/visitas</c>): un estudiante solicita un
/// turno de visita. La ocupación es por arrendador + fecha + hora, sin importar
/// la unidad, y la garantiza el índice único parcial de M15-001 (dos
/// solicitudes simultáneas: una gana y la otra recibe 409).
/// </summary>
public sealed class RequestVisitService
{
    /// <summary>
    /// Límite por cuenta (no por IP), igual de provisional que los de chat y
    /// <c>Auth:RateLimit</c>. Cuenta intentos, no solo solicitudes aceptadas.
    /// </summary>
    public const int RequestsPerWindow = 10;
    public const int WindowSeconds = 600;

    /// <summary>
    /// Máximo de solicitudes Pendiente por estudiante. Es un límite «suave»:
    /// se cuenta antes de insertar, así que dos solicitudes simultáneas del
    /// mismo estudiante podrían dejarlo en 6. El rate limit lo hace improbable.
    /// </summary>
    public const int MaxPendingPerStudent = 5;

    private const string RateLimitKeyPrefix = "unihome:rl:visit-request:";

    private readonly VisitableUnitResolver _resolver;
    private readonly IVisitScheduleRepository _schedules;
    private readonly IVisitRequestRepository _visits;
    private readonly VisitViewAssembler _views;
    private readonly IDistributedRateLimiter _rateLimiter;
    private readonly IPushNotificationQueue _push;
    private readonly ISystemClock _clock;

    public RequestVisitService(
        VisitableUnitResolver resolver,
        IVisitScheduleRepository schedules,
        IVisitRequestRepository visits,
        VisitViewAssembler views,
        IDistributedRateLimiter rateLimiter,
        IPushNotificationQueue push,
        ISystemClock clock)
    {
        _resolver = resolver;
        _schedules = schedules;
        _visits = visits;
        _views = views;
        _rateLimiter = rateLimiter;
        _push = push;
        _clock = clock;
    }

    public async Task<OperationResult<VisitItemView>> RequestAsync(
        Guid studentAccountId,
        Guid unitId,
        string? fechaIso,
        string? time,
        string? note,
        CancellationToken cancellationToken = default)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        if (!VisitCalendar.TryParseDate(fechaIso, out var date))
        {
            errors["fechaIso"] = ["La fecha debe tener el formato YYYY-MM-DD."];
        }

        if (!VisitCalendar.TryParseSlot(time, out var hour))
        {
            errors["time"] = ["El turno debe empezar en hora exacta entre 09:00 y 18:00 (\"HH:00\")."];
        }

        if (note is not null && note.Trim().Length > VisitRequest.MaxNoteLength)
        {
            errors["note"] = [$"La nota no debe superar {VisitRequest.MaxNoteLength} caracteres."];
        }

        if (errors.Count > 0)
        {
            return OperationResult<VisitItemView>.ValidationFailed(errors);
        }

        // Fail-open como el chat: si Redis no está disponible no se bloquean
        // las visitas; la unicidad del turno no depende de este límite.
        var rateLimit = await _rateLimiter
            .CheckAndIncrementAsync(
                RateLimitKeyPrefix + studentAccountId.ToString("N"),
                RequestsPerWindow,
                TimeSpan.FromSeconds(WindowSeconds),
                cancellationToken)
            .ConfigureAwait(false);

        if (!rateLimit.IsAllowed && !rateLimit.IsServiceUnavailable)
        {
            return OperationResult<VisitItemView>.RateLimited();
        }

        var resolved = await _resolver.ResolveAsync(unitId, cancellationToken).ConfigureAwait(false);

        if (resolved is null)
        {
            return OperationResult<VisitItemView>.NotFound();
        }

        var (unit, owner) = resolved.Value;

        if (owner.Id == studentAccountId)
        {
            return OperationResult<VisitItemView>.Unprocessable(VisitErrorCodes.OwnUnit);
        }

        var now = _clock.UtcNow;

        if (VisitCalendar.ToUtc(date, hour) <= now)
        {
            return OperationResult<VisitItemView>.Unprocessable(VisitErrorCodes.PastSlot);
        }

        var lastDay = VisitCalendar.LocalToday(now).AddDays(VisitCalendar.BookingWindowDays - 1);
        var schedule = await _schedules.FindAsync(owner.Id, cancellationToken).ConfigureAwait(false);

        if (date > lastDay || schedule is null || !schedule.Allows(date.DayOfWeek, hour))
        {
            return OperationResult<VisitItemView>.Unprocessable(VisitErrorCodes.OutsideSchedule);
        }

        var pending = await _visits.CountPendingByStudentAsync(studentAccountId, cancellationToken).ConfigureAwait(false);

        if (pending >= MaxPendingPerStudent)
        {
            return OperationResult<VisitItemView>.Unprocessable(VisitErrorCodes.PendingLimit);
        }

        var visit = VisitRequest.Create(unit.Id, owner.Id, studentAccountId, date, hour, note, now);

        if (!await _visits.TryAddAsync(visit, cancellationToken).ConfigureAwait(false))
        {
            return OperationResult<VisitItemView>.Conflict(VisitErrorCodes.SlotTaken);
        }

        _push.TryEnqueue(new VisitPushJob(owner.Id, visit.Id, VisitPushKind.NuevaSolicitud));

        var view = (await _views.BuildAsync(studentAccountId, [visit], cancellationToken).ConfigureAwait(false))[0];
        return OperationResult<VisitItemView>.Success(view);
    }
}
