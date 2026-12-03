using System.Globalization;
using System.Text;

namespace UniHome.Domain.Visits;

/// <summary>
/// EP-M15: reglas de calendario compartidas por horarios y solicitudes de
/// visita. Los turnos son de 1 hora y empiezan en hora exacta entre 09:00 y
/// 18:00 (el último termina a las 19:00). Las fechas y horas que envía el
/// cliente se interpretan en <see cref="TimeZoneId"/>; en MongoDB solo se
/// guardan instantes UTC.
/// </summary>
public static class VisitCalendar
{
    public const string TimeZoneId = "America/Mexico_City";
    public const int FirstSlotHour = 9;
    public const int LastSlotHour = 18;
    public const int SlotCount = LastSlotHour - FirstSlotHour + 1;

    /// <summary>Hoy y los 13 días siguientes, en hora de la Ciudad de México.</summary>
    public const int BookingWindowDays = 14;

    private const string DateFormat = "yyyy-MM-dd";

    private static readonly string[] Codes =
    [
        "Lun", "Mar", "Mié", "Jue", "Vie", "Sáb", "Dom"
    ];

    private static readonly DayOfWeek[] Days =
    [
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday,
        DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday
    ];

    private static readonly string[] Months =
    [
        "ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic"
    ];

    private static readonly Lazy<TimeZoneInfo> Zone = new(ResolveZone);

    /// <summary>Códigos de día en orden Lun→Dom, siempre en NFC.</summary>
    public static IReadOnlyList<string> WeekdayCodes => Codes;

    /// <summary>Todos los turnos válidos, "09:00"…"18:00".</summary>
    public static IReadOnlyList<string> AllSlots { get; } =
        Enumerable.Range(FirstSlotHour, SlotCount)
            .Select(FormatSlot)
            .ToArray();

    public static TimeZoneInfo TimeZone => Zone.Value;

    /// <summary>
    /// Acepta «Mié» y «Sáb» aunque lleguen descompuestos (NFD): se normaliza a
    /// NFC antes de comparar de forma ordinal. No recorta espacios ni ignora
    /// mayúsculas: el contrato es exacto.
    /// </summary>
    public static bool TryParseWeekday(string? code, out DayOfWeek day)
    {
        day = default;

        if (string.IsNullOrEmpty(code))
        {
            return false;
        }

        string normalized;

        try
        {
            normalized = code.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            // Cadena con sustitutos UTF-16 inválidos.
            return false;
        }

        var index = Array.IndexOf(Codes, normalized);

        if (index < 0)
        {
            return false;
        }

        day = Days[index];
        return true;
    }

    public static string ToCode(DayOfWeek day) => Codes[OrderOf(day)];

    /// <summary>Posición Lun=0 … Dom=6, para ordenar.</summary>
    public static int OrderOf(DayOfWeek day) => ((int)day + 6) % 7;

    /// <summary>Solo "HH:00" con HH entre 09 y 18.</summary>
    public static bool TryParseSlot(string? value, out int hour)
    {
        hour = 0;

        if (value is null ||
            value.Length != 5 ||
            value[2] != ':' ||
            value[3] != '0' ||
            value[4] != '0' ||
            !char.IsAsciiDigit(value[0]) ||
            !char.IsAsciiDigit(value[1]))
        {
            return false;
        }

        var parsed = ((value[0] - '0') * 10) + (value[1] - '0');

        if (parsed is < FirstSlotHour or > LastSlotHour)
        {
            return false;
        }

        hour = parsed;
        return true;
    }

    public static string FormatSlot(int hour) =>
        hour.ToString("00", CultureInfo.InvariantCulture) + ":00";

    public static bool TryParseDate(string? value, out DateOnly date) =>
        DateOnly.TryParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    public static string FormatDate(DateOnly date) =>
        date.ToString(DateFormat, CultureInfo.InvariantCulture);

    /// <summary>"Vie 4 dic": abreviaturas fijas, sin el punto que agrega es-MX.</summary>
    public static string FormatDay(DateOnly date) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{ToCode(date.DayOfWeek)} {date.Day} {Months[date.Month - 1]}");

    public static DateOnly LocalToday(DateTimeOffset utcNow) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, TimeZone).DateTime);

    /// <summary>Instante UTC en que empieza el turno local (fecha, hora) de la Ciudad de México.</summary>
    public static DateTimeOffset ToUtc(DateOnly date, int hour)
    {
        var local = date.ToDateTime(new TimeOnly(hour, 0), DateTimeKind.Unspecified);
        var offset = TimeZone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    private static TimeZoneInfo ResolveZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // Sin base tz del sistema: desde el 30 de octubre de 2022 la Ciudad de
            // México no tiene horario de verano, así que UTC-6 fijo es equivalente.
            return TimeZoneInfo.CreateCustomTimeZone(
                TimeZoneId,
                TimeSpan.FromHours(-6),
                TimeZoneId,
                TimeZoneId);
        }
    }
}
