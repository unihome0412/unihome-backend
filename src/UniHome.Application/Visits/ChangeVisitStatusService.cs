using UniHome.Application.Common;
using UniHome.Application.Devices.Abstractions;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Visits.Abstractions;
using UniHome.Domain.Visits;

namespace UniHome.Application.Visits;

/// <summary>
/// EP-M15 (<c>PATCH /visitas/{requestId}/estado</c>). El papel sale de la
/// propia visita: el arrendador confirma, rechaza o cancela una confirmada; el
/// estudiante cancela una pendiente o confirmada. Quien no participa en la
/// visita recibe 404 (no se revela que existe). La escritura es CAS sobre el
/// estado leído: si otra petición ganó, 409.
/// </summary>
public sealed class ChangeVisitStatusService
{
    private readonly IVisitRequestRepository _visits;
    private readonly VisitViewAssembler _views;
    private readonly IPushNotificationQueue _push;
    private readonly ISystemClock _clock;

    public ChangeVisitStatusService(
        IVisitRequestRepository visits,
        VisitViewAssembler views,
        IPushNotificationQueue push,
        ISystemClock clock)
    {
        _visits = visits;
        _views = views;
        _push = push;
        _clock = clock;
    }

    public async Task<OperationResult<VisitItemView>> ChangeAsync(
        Guid accountId,
        Guid requestId,
        VisitStatus? target,
        string? cancelReason,
        CancellationToken cancellationToken = default)
    {
        if (target is null || !Enum.IsDefined(target.Value))
        {
            return OperationResult<VisitItemView>.ValidationFailed(
                "status",
                "El estado debe ser Pendiente, Confirmada, Rechazada o Cancelada.");
        }

        if (cancelReason is not null && cancelReason.Trim().Length > VisitRequest.MaxReasonLength)
        {
            return OperationResult<VisitItemView>.ValidationFailed(
                "cancelReason",
                $"El motivo no debe superar {VisitRequest.MaxReasonLength} caracteres.");
        }

        if ((target is VisitStatus.Rechazada or VisitStatus.Cancelada) && string.IsNullOrWhiteSpace(cancelReason))
        {
            return OperationResult<VisitItemView>.ValidationFailed(
                "cancelReason",
                "El motivo es obligatorio al rechazar o cancelar.");
        }

        var visit = await _visits.FindByIdAsync(requestId, cancellationToken).ConfigureAwait(false);

        VisitActor actor;

        if (visit is not null && visit.LandlordAccountId == accountId)
        {
            actor = VisitActor.Arrendador;
        }
        else if (visit is not null && visit.StudentAccountId == accountId)
        {
            actor = VisitActor.Estudiante;
        }
        else
        {
            return OperationResult<VisitItemView>.NotFound();
        }

        var previous = visit.Status;
        var result = visit.Transition(actor, target.Value, cancelReason, _clock.UtcNow);

        switch (result)
        {
            case VisitTransitionResult.Applied:
                break;
            case VisitTransitionResult.ReasonRequired:
                return OperationResult<VisitItemView>.ValidationFailed(
                    "cancelReason",
                    "El motivo es obligatorio al rechazar o cancelar.");
            case VisitTransitionResult.ReasonTooLong:
                return OperationResult<VisitItemView>.ValidationFailed(
                    "cancelReason",
                    $"El motivo no debe superar {VisitRequest.MaxReasonLength} caracteres.");
            default:
                return OperationResult<VisitItemView>.Conflict(VisitErrorCodes.InvalidTransition);
        }

        if (!await _visits.TryUpdateStatusAsync(visit, previous, cancellationToken).ConfigureAwait(false))
        {
            return OperationResult<VisitItemView>.Conflict(VisitErrorCodes.InvalidTransition);
        }

        var (recipient, kind) = (actor, visit.Status) switch
        {
            (VisitActor.Estudiante, _) => (visit.LandlordAccountId, VisitPushKind.CanceladaPorEstudiante),
            (VisitActor.Arrendador, VisitStatus.Confirmada) => (visit.StudentAccountId, VisitPushKind.Confirmada),
            (VisitActor.Arrendador, VisitStatus.Rechazada) => (visit.StudentAccountId, VisitPushKind.Rechazada),
            _ => (visit.StudentAccountId, VisitPushKind.CanceladaPorArrendador)
        };

        _push.TryEnqueue(new VisitPushJob(recipient, visit.Id, kind));

        var view = (await _views.BuildAsync(accountId, [visit], cancellationToken).ConfigureAwait(false))[0];
        return OperationResult<VisitItemView>.Success(view);
    }
}
