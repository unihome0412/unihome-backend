namespace UniHome.Domain.Visits;

/// <summary>
/// EP-M15: horario de visitas de un arrendador. Es por cuenta, no por unidad:
/// aplica a todas sus unidades. La forma canónica es turnos por día; las vistas
/// <see cref="Days"/> y <see cref="Slots"/> se derivan de ella.
/// </summary>
public sealed class LandlordVisitSchedule
{
    private readonly SortedDictionary<int, int[]> _hoursByDayOrder;

    private LandlordVisitSchedule(
        Guid landlordAccountId,
        SortedDictionary<int, int[]> hoursByDayOrder,
        DateTimeOffset? updatedAt)
    {
        LandlordAccountId = landlordAccountId;
        _hoursByDayOrder = hoursByDayOrder;
        UpdatedAt = updatedAt;
    }

    public Guid LandlordAccountId { get; }

    public DateTimeOffset? UpdatedAt { get; }

    public bool IsEmpty => _hoursByDayOrder.Count == 0;

    /// <summary>Días con al menos un turno, en orden Lun→Dom.</summary>
    public IReadOnlyList<string> Days =>
        _hoursByDayOrder.Keys.Select(order => VisitCalendar.WeekdayCodes[order]).ToArray();

    /// <summary>Unión ordenada de los turnos de todos los días.</summary>
    public IReadOnlyList<string> Slots =>
        _hoursByDayOrder.Values
            .SelectMany(hours => hours)
            .Distinct()
            .Order()
            .Select(VisitCalendar.FormatSlot)
            .ToArray();

    public IReadOnlyDictionary<string, IReadOnlyList<string>> SlotsByDay =>
        _hoursByDayOrder.ToDictionary(
            pair => VisitCalendar.WeekdayCodes[pair.Key],
            pair => (IReadOnlyList<string>)pair.Value.Select(VisitCalendar.FormatSlot).ToArray(),
            StringComparer.Ordinal);

    /// <summary>Turnos (hora de inicio) por día, para persistencia.</summary>
    public IReadOnlyDictionary<DayOfWeek, IReadOnlyList<int>> HoursByDay =>
        _hoursByDayOrder.ToDictionary(
            pair => DayFromOrder(pair.Key),
            pair => (IReadOnlyList<int>)pair.Value);

    public static LandlordVisitSchedule Empty(Guid landlordAccountId) =>
        new(landlordAccountId, new SortedDictionary<int, int[]>(), null);

    /// <summary>
    /// Construye el horario desde el contrato. Si <paramref name="slotsByDay"/>
    /// viene (aunque esté vacío) manda ese; si no, se usa
    /// <paramref name="days"/> × <paramref name="slots"/>. Lanza
    /// <see cref="ArgumentException"/> con el nombre del campo inválido.
    /// </summary>
    public static LandlordVisitSchedule Create(
        Guid landlordAccountId,
        IReadOnlyList<string?>? days,
        IReadOnlyList<string?>? slots,
        IReadOnlyDictionary<string, IReadOnlyList<string?>?>? slotsByDay,
        DateTimeOffset now)
    {
        if (landlordAccountId == Guid.Empty)
        {
            throw new ArgumentException("La cuenta del arrendador es obligatoria.", nameof(landlordAccountId));
        }

        var result = new SortedDictionary<int, int[]>();

        if (slotsByDay is not null)
        {
            if (slotsByDay.Count > VisitCalendar.WeekdayCodes.Count)
            {
                throw new ArgumentException("slotsByDay admite como máximo 7 días.", nameof(slotsByDay));
            }

            foreach (var (code, daySlots) in slotsByDay)
            {
                if (!VisitCalendar.TryParseWeekday(code, out var day))
                {
                    throw new ArgumentException(
                        "slotsByDay contiene un día inválido. Usa Lun, Mar, Mié, Jue, Vie, Sáb o Dom.",
                        nameof(slotsByDay));
                }

                var order = VisitCalendar.OrderOf(day);

                if (result.ContainsKey(order))
                {
                    throw new ArgumentException("slotsByDay repite un día.", nameof(slotsByDay));
                }

                var hours = ParseSlots(daySlots, nameof(slotsByDay));

                // Un día sin turnos no aporta disponibilidad; se omite.
                if (hours.Length > 0)
                {
                    result.Add(order, hours);
                }
            }

            return new LandlordVisitSchedule(landlordAccountId, result, now);
        }

        var parsedHours = ParseSlots(slots, nameof(slots));
        var seenDays = new HashSet<int>();

        foreach (var code in days ?? [])
        {
            if (!VisitCalendar.TryParseWeekday(code, out var day))
            {
                throw new ArgumentException(
                    "days contiene un día inválido. Usa Lun, Mar, Mié, Jue, Vie, Sáb o Dom.",
                    nameof(days));
            }

            if (!seenDays.Add(VisitCalendar.OrderOf(day)))
            {
                throw new ArgumentException("days repite un día.", nameof(days));
            }
        }

        if (parsedHours.Length > 0)
        {
            foreach (var order in seenDays)
            {
                result.Add(order, parsedHours);
            }
        }

        return new LandlordVisitSchedule(landlordAccountId, result, now);
    }

    public static LandlordVisitSchedule Restore(
        Guid landlordAccountId,
        IReadOnlyDictionary<DayOfWeek, IReadOnlyList<int>> hoursByDay,
        DateTimeOffset? updatedAt)
    {
        ArgumentNullException.ThrowIfNull(hoursByDay);

        var result = new SortedDictionary<int, int[]>();

        foreach (var (day, hours) in hoursByDay)
        {
            var valid = hours
                .Where(hour => hour is >= VisitCalendar.FirstSlotHour and <= VisitCalendar.LastSlotHour)
                .Distinct()
                .Order()
                .ToArray();

            if (valid.Length > 0)
            {
                result[VisitCalendar.OrderOf(day)] = valid;
            }
        }

        return new LandlordVisitSchedule(landlordAccountId, result, updatedAt);
    }

    public IReadOnlyList<int> HoursFor(DayOfWeek day) =>
        _hoursByDayOrder.TryGetValue(VisitCalendar.OrderOf(day), out var hours) ? hours : [];

    public bool Allows(DayOfWeek day, int hour) => HoursFor(day).Contains(hour);

    private static int[] ParseSlots(IReadOnlyList<string?>? values, string paramName)
    {
        if (values is null)
        {
            return [];
        }

        if (values.Count > VisitCalendar.SlotCount)
        {
            throw new ArgumentException(
                $"Se admiten como máximo {VisitCalendar.SlotCount} turnos por día.",
                paramName);
        }

        var hours = new SortedSet<int>();

        foreach (var value in values)
        {
            if (!VisitCalendar.TryParseSlot(value, out var hour))
            {
                throw new ArgumentException(
                    "Los turnos deben ser de 1 hora y empezar en hora exacta entre 09:00 y 18:00 (\"HH:00\").",
                    paramName);
            }

            if (!hours.Add(hour))
            {
                throw new ArgumentException("Hay turnos repetidos.", paramName);
            }
        }

        return hours.ToArray();
    }

    private static DayOfWeek DayFromOrder(int order) => (DayOfWeek)((order + 1) % 7);
}
