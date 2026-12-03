using UniHome.Application.Common;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Visits.Abstractions;
using UniHome.Domain.Visits;

namespace UniHome.Application.Visits;

/// <summary>
/// EP-M15 (<c>GET</c>/<c>PUT /mis-horarios-visita</c>): el arrendador consulta
/// y reemplaza su horario de visitas. El horario aplica a todas sus unidades;
/// cambiarlo no toca las visitas ya solicitadas.
/// </summary>
public sealed class VisitScheduleService
{
    private readonly IVisitScheduleRepository _schedules;
    private readonly ISystemClock _clock;

    public VisitScheduleService(IVisitScheduleRepository schedules, ISystemClock clock)
    {
        _schedules = schedules;
        _clock = clock;
    }

    public async Task<LandlordVisitSchedule> GetAsync(
        Guid landlordAccountId,
        CancellationToken cancellationToken = default) =>
        await _schedules.FindAsync(landlordAccountId, cancellationToken).ConfigureAwait(false)
        ?? LandlordVisitSchedule.Empty(landlordAccountId);

    public async Task<OperationResult<LandlordVisitSchedule>> ReplaceAsync(
        Guid landlordAccountId,
        IReadOnlyList<string?>? days,
        IReadOnlyList<string?>? slots,
        IReadOnlyDictionary<string, IReadOnlyList<string?>?>? slotsByDay,
        CancellationToken cancellationToken = default)
    {
        LandlordVisitSchedule schedule;

        try
        {
            schedule = LandlordVisitSchedule.Create(landlordAccountId, days, slots, slotsByDay, _clock.UtcNow);
        }
        catch (ArgumentException exception)
        {
            return OperationResult<LandlordVisitSchedule>.ValidationFailed(
                exception.ParamName ?? "horario",
                StripParamSuffix(exception));
        }

        await _schedules.SaveAsync(schedule, cancellationToken).ConfigureAwait(false);
        return OperationResult<LandlordVisitSchedule>.Success(schedule);
    }

    internal static string StripParamSuffix(ArgumentException exception)
    {
        var message = exception.Message;
        var suffix = exception.ParamName is null ? null : $" (Parameter '{exception.ParamName}')";
        return suffix is not null && message.EndsWith(suffix, StringComparison.Ordinal)
            ? message[..^suffix.Length]
            : message;
    }
}
