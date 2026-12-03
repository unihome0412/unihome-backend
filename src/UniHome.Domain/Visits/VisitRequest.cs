using System.Text;
using UniHome.Domain.Common;

namespace UniHome.Domain.Visits;

/// <summary>
/// EP-M15: solicitud de visita de un estudiante a una unidad. El turno (fecha
/// y hora locales de la Ciudad de México) pertenece al arrendador: solo puede
/// haber una visita activa (Pendiente o Confirmada) por arrendador + fecha +
/// hora, sin importar la unidad. Esa unicidad la garantiza el índice único
/// parcial de M15-001, no este objeto.
/// </summary>
public sealed class VisitRequest
{
    public const int MaxNoteLength = 300;
    public const int MaxReasonLength = 120;

    private VisitRequest(
        Guid id,
        Guid unitId,
        Guid landlordAccountId,
        Guid studentAccountId,
        DateOnly date,
        int hour,
        string? note,
        VisitStatus status,
        string? cancelReason,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt)
    {
        Id = id;
        UnitId = unitId;
        LandlordAccountId = landlordAccountId;
        StudentAccountId = studentAccountId;
        Date = date;
        Hour = hour;
        Note = note;
        Status = status;
        CancelReason = cancelReason;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
    }

    public Guid Id { get; }
    public Guid UnitId { get; }
    public Guid LandlordAccountId { get; }
    public Guid StudentAccountId { get; }

    /// <summary>Fecha local (America/Mexico_City).</summary>
    public DateOnly Date { get; }

    /// <summary>Hora local de inicio del turno (9…18).</summary>
    public int Hour { get; }

    public string Time => VisitCalendar.FormatSlot(Hour);

    /// <summary>Inicio del turno en UTC.</summary>
    public DateTimeOffset StartUtc => VisitCalendar.ToUtc(Date, Hour);

    public string? Note { get; }
    public VisitStatus Status { get; private set; }
    public string? CancelReason { get; private set; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public bool IsActive => IsActiveStatus(Status);

    public static bool IsActiveStatus(VisitStatus status) =>
        status is VisitStatus.Pendiente or VisitStatus.Confirmada;

    /// <summary>Lanza <see cref="ArgumentException"/> si la nota excede 300 caracteres.</summary>
    public static VisitRequest Create(
        Guid unitId,
        Guid landlordAccountId,
        Guid studentAccountId,
        DateOnly date,
        int hour,
        string? note,
        DateTimeOffset now)
    {
        if (unitId == Guid.Empty || landlordAccountId == Guid.Empty || studentAccountId == Guid.Empty)
        {
            throw new ArgumentException("La unidad, el arrendador y el estudiante son obligatorios.");
        }

        if (landlordAccountId == studentAccountId)
        {
            throw new ArgumentException("No se puede solicitar una visita a una unidad propia.");
        }

        if (hour is < VisitCalendar.FirstSlotHour or > VisitCalendar.LastSlotHour)
        {
            throw new ArgumentException("El turno no es válido.", nameof(hour));
        }

        return new VisitRequest(
            Guid.NewGuid(),
            unitId,
            landlordAccountId,
            studentAccountId,
            date,
            hour,
            NormalizeOptional(note, MaxNoteLength, "La nota", nameof(note)),
            VisitStatus.Pendiente,
            null,
            now,
            now);
    }

    public static VisitRequest Restore(
        Guid id,
        Guid unitId,
        Guid landlordAccountId,
        Guid studentAccountId,
        DateOnly date,
        int hour,
        string? note,
        VisitStatus status,
        string? cancelReason,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("El identificador de la visita es obligatorio.", nameof(id));
        }

        if (!Enum.IsDefined(status))
        {
            throw new ArgumentException("El estado de la visita no es válido.", nameof(status));
        }

        return new VisitRequest(
            id, unitId, landlordAccountId, studentAccountId, date, hour,
            note, status, cancelReason, createdAt, updatedAt);
    }

    /// <summary>Si el papel puede pasar la visita de <paramref name="from"/> a <paramref name="to"/>.</summary>
    public static bool IsAllowedTransition(VisitActor actor, VisitStatus from, VisitStatus to) =>
        (actor, from, to) switch
        {
            (VisitActor.Arrendador, VisitStatus.Pendiente, VisitStatus.Confirmada) => true,
            (VisitActor.Arrendador, VisitStatus.Pendiente, VisitStatus.Rechazada) => true,
            (VisitActor.Arrendador, VisitStatus.Confirmada, VisitStatus.Cancelada) => true,
            (VisitActor.Estudiante, VisitStatus.Pendiente, VisitStatus.Cancelada) => true,
            (VisitActor.Estudiante, VisitStatus.Confirmada, VisitStatus.Cancelada) => true,
            _ => false
        };

    /// <summary>
    /// Aplica la transición. El motivo es obligatorio (≤120) al rechazar o
    /// cancelar; al confirmar se ignora. No modifica el objeto si el resultado
    /// no es <see cref="VisitTransitionResult.Applied"/>.
    /// </summary>
    public VisitTransitionResult Transition(
        VisitActor actor,
        VisitStatus target,
        string? reason,
        DateTimeOffset now)
    {
        if (!Enum.IsDefined(target) || !IsAllowedTransition(actor, Status, target))
        {
            return VisitTransitionResult.InvalidTransition;
        }

        string? normalizedReason = null;

        if (target is VisitStatus.Rechazada or VisitStatus.Cancelada)
        {
            normalizedReason = NormalizeText(reason);

            if (normalizedReason is null)
            {
                return VisitTransitionResult.ReasonRequired;
            }

            if (normalizedReason.Length > MaxReasonLength)
            {
                return VisitTransitionResult.ReasonTooLong;
            }
        }

        Status = target;
        CancelReason = normalizedReason;
        UpdatedAt = now;
        return VisitTransitionResult.Applied;
    }

    private static string? NormalizeOptional(string? value, int maxLength, string label, string paramName)
    {
        var normalized = NormalizeText(value);

        if (normalized is not null && normalized.Length > maxLength)
        {
            throw new ArgumentException($"{label} no debe superar {maxLength} caracteres.", paramName);
        }

        return normalized;
    }

    private static string? NormalizeText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string composed;

        try
        {
            composed = value.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            composed = value;
        }

        var collapsed = TextNormalization.CollapseWhitespace(composed);
        return collapsed.Length == 0 ? null : collapsed;
    }
}
