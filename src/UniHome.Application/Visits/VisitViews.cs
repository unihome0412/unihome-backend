using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Units.Abstractions;
using UniHome.Application.Visits.Abstractions;
using UniHome.Application.Devices;
using UniHome.Domain.Accounts;
using UniHome.Domain.Properties;
using UniHome.Domain.Units;
using UniHome.Domain.Visits;

namespace UniHome.Application.Visits;

/// <summary>Códigos estables de 409/422 del módulo (extensión <c>code</c>).</summary>
public static class VisitErrorCodes
{
    public const string OwnUnit = "visita_propia";
    public const string PastSlot = "horario_pasado";
    public const string OutsideSchedule = "fuera_de_horario";
    public const string PendingLimit = "limite_pendientes";
    public const string SlotTaken = "horario_ocupado";
    public const string InvalidTransition = "transicion_invalida";
}

/// <summary>
/// Vista de una visita para quien la consulta (<c>VisitRequestItem</c> del
/// contrato móvil). <see cref="RequesterEmail"/> solo se llena para el
/// arrendador y solo cuando la visita está Confirmada.
/// </summary>
public sealed record VisitItemView(
    Guid RequestId,
    Guid UnitId,
    string UnitName,
    string Landlord,
    string RequesterName,
    string? RequesterEmail,
    string Day,
    string FechaIso,
    string Time,
    string? Note,
    string? CancelReason,
    VisitStatus Status);

/// <summary>Turnos libres de un día local.</summary>
public sealed record VisitAvailabilityDay(string FechaIso, string Day, IReadOnlyList<string> Slots);

public sealed record VisitAvailabilityView(Guid UnitId, string TimeZone, IReadOnlyList<VisitAvailabilityDay> Days);

/// <summary>Página del listado con cursor opaco.</summary>
public sealed record VisitPage(IReadOnlyList<VisitItemView> Items, VisitCursor? Next);

/// <summary>
/// Resuelve una unidad visitable: existe, está Aprobada (visible en
/// exploración) y su dueño está activo. Cualquier otro caso es 404, para no
/// revelar unidades ocultas ni el estado de la cuenta del dueño.
/// </summary>
public sealed class VisitableUnitResolver
{
    private readonly IUnitRepository _units;
    private readonly IAccountRepository _accounts;

    public VisitableUnitResolver(IUnitRepository units, IAccountRepository accounts)
    {
        _units = units;
        _accounts = accounts;
    }

    public async Task<(Unit Unit, Account Owner)?> ResolveAsync(Guid unitId, CancellationToken cancellationToken)
    {
        var unit = await _units.FindByIdAsync(unitId, cancellationToken).ConfigureAwait(false);

        if (unit is null ||
            unit.PublicationState != PublicationState.Aprobada ||
            unit.Availability != UnitAvailability.Disponible)
        {
            return null;
        }

        var owner = await _accounts.FindByIdAsync(unit.OwnerAccountId, cancellationToken).ConfigureAwait(false);

        if (owner is null || owner.Status != AccountStatus.Active)
        {
            return null;
        }

        return (unit, owner);
    }
}

/// <summary>Arma <see cref="VisitItemView"/> aplicando la regla de privacidad del correo.</summary>
public sealed class VisitViewAssembler
{
    private const string UnavailableName = "Usuario no disponible";

    private readonly IUnitRepository _units;
    private readonly IAccountRepository _accounts;

    public VisitViewAssembler(IUnitRepository units, IAccountRepository accounts)
    {
        _units = units;
        _accounts = accounts;
    }

    public async Task<IReadOnlyList<VisitItemView>> BuildAsync(
        Guid viewerAccountId,
        IReadOnlyList<VisitRequest> visits,
        CancellationToken cancellationToken)
    {
        if (visits.Count == 0)
        {
            return [];
        }

        var unitIds = visits.Select(visit => visit.UnitId).Distinct().ToArray();
        var units = (await _units.FindByIdsAsync(unitIds, cancellationToken).ConfigureAwait(false))
            .ToDictionary(unit => unit.Id);

        var accounts = new Dictionary<Guid, Account?>();

        foreach (var accountId in visits
                     .SelectMany(visit => new[] { visit.LandlordAccountId, visit.StudentAccountId })
                     .Distinct())
        {
            accounts[accountId] = await _accounts.FindByIdAsync(accountId, cancellationToken).ConfigureAwait(false);
        }

        return visits.Select(visit => Build(viewerAccountId, visit, units, accounts)).ToArray();
    }

    private static VisitItemView Build(
        Guid viewerAccountId,
        VisitRequest visit,
        IReadOnlyDictionary<Guid, Unit> units,
        IReadOnlyDictionary<Guid, Account?> accounts)
    {
        var landlord = accounts.GetValueOrDefault(visit.LandlordAccountId);
        var student = accounts.GetValueOrDefault(visit.StudentAccountId);

        // Privacidad: el correo del estudiante solo lo ve el arrendador, y solo
        // cuando la visita está Confirmada. Nunca se expone el del arrendador.
        var exposeEmail = viewerAccountId == visit.LandlordAccountId &&
                          visit.Status == VisitStatus.Confirmada &&
                          student is not null &&
                          student.Status == AccountStatus.Active;

        return new VisitItemView(
            visit.Id,
            visit.UnitId,
            units.TryGetValue(visit.UnitId, out var unit)
                ? PushNotificationDispatcher.BuildUnitTitle(unit)
                : "Unidad",
            DisplayName(landlord),
            DisplayName(student),
            exposeEmail ? student!.Email.Value : null,
            VisitCalendar.FormatDay(visit.Date),
            VisitCalendar.FormatDate(visit.Date),
            visit.Time,
            visit.Note,
            visit.CancelReason,
            visit.Status);
    }

    private static string DisplayName(Account? account) =>
        account is null || account.Status == AccountStatus.Deleted ? UnavailableName : account.FullName;
}
