using UniHome.Application.Common;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Visits.Abstractions;
using UniHome.Domain.Visits;

namespace UniHome.Application.Visits;

/// <summary>
/// EP-M15 (<c>GET /unidades/{unitId}/horarios-visita</c>): turnos libres del
/// dueño de la unidad para hoy y los 13 días siguientes (hora de la Ciudad de
/// México). Quita los turnos con visita activa de cualquiera de sus unidades y
/// los que ya empezaron.
/// </summary>
public sealed class GetUnitVisitAvailabilityService
{
    private readonly VisitableUnitResolver _resolver;
    private readonly IVisitScheduleRepository _schedules;
    private readonly IVisitRequestRepository _visits;
    private readonly ISystemClock _clock;

    public GetUnitVisitAvailabilityService(
        VisitableUnitResolver resolver,
        IVisitScheduleRepository schedules,
        IVisitRequestRepository visits,
        ISystemClock clock)
    {
        _resolver = resolver;
        _schedules = schedules;
        _visits = visits;
        _clock = clock;
    }

    public async Task<OperationResult<VisitAvailabilityView>> GetAsync(
        Guid unitId,
        CancellationToken cancellationToken = default)
    {
        var resolved = await _resolver.ResolveAsync(unitId, cancellationToken).ConfigureAwait(false);

        if (resolved is null)
        {
            return OperationResult<VisitAvailabilityView>.NotFound();
        }

        var (unit, owner) = resolved.Value;
        var schedule = await _schedules.FindAsync(owner.Id, cancellationToken).ConfigureAwait(false);
        var now = _clock.UtcNow;

        if (schedule is null || schedule.IsEmpty)
        {
            return OperationResult<VisitAvailabilityView>.Success(
                new VisitAvailabilityView(unit.Id, VisitCalendar.TimeZoneId, []));
        }

        var today = VisitCalendar.LocalToday(now);
        var lastDay = today.AddDays(VisitCalendar.BookingWindowDays - 1);
        var occupied = (await _visits
                .ListActiveSlotsAsync(owner.Id, today, lastDay, cancellationToken)
                .ConfigureAwait(false))
            .ToHashSet();

        var days = new List<VisitAvailabilityDay>();

        for (var date = today; date <= lastDay; date = date.AddDays(1))
        {
            var free = schedule.HoursFor(date.DayOfWeek)
                .Where(hour => VisitCalendar.ToUtc(date, hour) > now)
                .Where(hour => !occupied.Contains(new VisitSlotKey(date, hour)))
                .Select(VisitCalendar.FormatSlot)
                .ToArray();

            if (free.Length > 0)
            {
                days.Add(new VisitAvailabilityDay(VisitCalendar.FormatDate(date), VisitCalendar.FormatDay(date), free));
            }
        }

        return OperationResult<VisitAvailabilityView>.Success(
            new VisitAvailabilityView(unit.Id, VisitCalendar.TimeZoneId, days));
    }
}
