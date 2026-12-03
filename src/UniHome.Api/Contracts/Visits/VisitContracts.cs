using System.Buffers.Text;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using UniHome.Application.Visits;
using UniHome.Application.Visits.Abstractions;
using UniHome.Domain.Visits;

namespace UniHome.Api.Contracts.Visits;

/// <summary>
/// <c>LandlordVisitSchedule</c> del contrato móvil. Si viene
/// <see cref="SlotsByDay"/> manda ese; si no, se usa <see cref="Days"/> ×
/// <see cref="Slots"/>.
/// </summary>
public sealed class LandlordVisitScheduleRequest
{
    public List<string?>? Days { get; init; }

    public List<string?>? Slots { get; init; }

    public Dictionary<string, List<string?>?>? SlotsByDay { get; init; }
}

/// <summary>Siempre con los tres campos.</summary>
public sealed record LandlordVisitScheduleResponse(
    IReadOnlyList<string> Days,
    IReadOnlyList<string> Slots,
    IReadOnlyDictionary<string, IReadOnlyList<string>> SlotsByDay)
{
    public static LandlordVisitScheduleResponse FromDomain(LandlordVisitSchedule schedule) =>
        new(schedule.Days, schedule.Slots, schedule.SlotsByDay);
}

public sealed record VisitAvailabilityDayResponse(string FechaIso, string Day, IReadOnlyList<string> Slots);

public sealed record UnitVisitAvailabilityResponse(
    Guid UnitId,
    string TimeZone,
    IReadOnlyList<VisitAvailabilityDayResponse> Days)
{
    public static UnitVisitAvailabilityResponse FromView(VisitAvailabilityView view) =>
        new(
            view.UnitId,
            view.TimeZone,
            view.Days.Select(day => new VisitAvailabilityDayResponse(day.FechaIso, day.Day, day.Slots)).ToArray());
}

public sealed class CreateVisitRequest
{
    public string? FechaIso { get; init; }

    public string? Time { get; init; }

    public string? Note { get; init; }
}

public sealed class ChangeVisitStatusRequest
{
    /// <summary>Pendiente, Confirmada, Rechazada o Cancelada.</summary>
    public string? Status { get; init; }

    public string? CancelReason { get; init; }
}

/// <summary>
/// <c>VisitRequestItem</c> del contrato móvil. <c>id</c> es el <c>unitId</c>;
/// <c>requestId</c> es el id de la visita. Los campos opcionales se omiten
/// cuando no aplican (en particular <c>requesterEmail</c>).
/// </summary>
public sealed record VisitRequestItemResponse(
    [property: JsonPropertyName("requestId")] Guid RequestId,
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("unitName")] string UnitName,
    [property: JsonPropertyName("landlord")] string Landlord,
    [property: JsonPropertyName("requesterName")] string RequesterName,
    [property: JsonPropertyName("requesterEmail"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? RequesterEmail,
    [property: JsonPropertyName("day")] string Day,
    [property: JsonPropertyName("fechaIso")] string FechaIso,
    [property: JsonPropertyName("time")] string Time,
    [property: JsonPropertyName("note"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Note,
    [property: JsonPropertyName("cancelReason"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? CancelReason,
    [property: JsonPropertyName("status")] string Status)
{
    public static VisitRequestItemResponse FromView(VisitItemView view) =>
        new(
            view.RequestId,
            view.UnitId,
            view.UnitName,
            view.Landlord,
            view.RequesterName,
            view.RequesterEmail,
            view.Day,
            view.FechaIso,
            view.Time,
            view.Note,
            view.CancelReason,
            view.Status.ToString());
}

public sealed record VisitListResponse(
    IReadOnlyList<VisitRequestItemResponse> Items,
    string? NextCursor)
{
    public static VisitListResponse FromPage(VisitPage page) =>
        new(
            page.Items.Select(VisitRequestItemResponse.FromView).ToArray(),
            page.Next is null ? null : VisitCursorCodec.Encode(page.Next));
}

/// <summary>
/// Cursor opaco: base64url de "ticksUtc.idN". No lleva datos personales; un
/// cursor alterado solo cambia el punto de partida dentro de las visitas
/// propias (el filtro por cuenta sale del JWT).
/// </summary>
public static class VisitCursorCodec
{
    private const int MaxEncodedLength = 128;

    public static string Encode(VisitCursor cursor) =>
        Base64Url.EncodeToString(Encoding.ASCII.GetBytes(string.Create(
            CultureInfo.InvariantCulture,
            $"{cursor.CreatedAt.UtcTicks}.{cursor.Id:N}")));

    public static bool TryDecode(string? value, out VisitCursor? cursor)
    {
        cursor = null;

        if (string.IsNullOrEmpty(value) || value.Length > MaxEncodedLength)
        {
            return false;
        }

        string raw;

        try
        {
            raw = Encoding.ASCII.GetString(Base64Url.DecodeFromChars(value));
        }
        catch (FormatException)
        {
            return false;
        }

        var parts = raw.Split('.');

        if (parts.Length != 2 ||
            !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) ||
            ticks < DateTimeOffset.MinValue.UtcTicks ||
            ticks > DateTimeOffset.MaxValue.UtcTicks ||
            !Guid.TryParseExact(parts[1], "N", out var id))
        {
            return false;
        }

        cursor = new VisitCursor(new DateTimeOffset(ticks, TimeSpan.Zero), id);
        return true;
    }
}
