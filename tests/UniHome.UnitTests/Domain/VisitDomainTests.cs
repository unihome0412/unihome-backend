using System.Text;
using UniHome.Domain.Visits;

namespace UniHome.UnitTests.Domain;

/// <summary>EP-M15: calendario, horario del arrendador y transiciones de una visita.</summary>
public sealed class VisitDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 16, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("Lun", DayOfWeek.Monday)]
    [InlineData("Mar", DayOfWeek.Tuesday)]
    [InlineData("Mié", DayOfWeek.Wednesday)]
    [InlineData("Jue", DayOfWeek.Thursday)]
    [InlineData("Vie", DayOfWeek.Friday)]
    [InlineData("Sáb", DayOfWeek.Saturday)]
    [InlineData("Dom", DayOfWeek.Sunday)]
    public void TryParseWeekday_CodigosNfc_DebenReconocerse(string code, DayOfWeek expected)
    {
        Assert.True(VisitCalendar.TryParseWeekday(code.Normalize(NormalizationForm.FormC), out var day));
        Assert.Equal(expected, day);
    }

    [Theory]
    [InlineData("Mié", DayOfWeek.Wednesday)]
    [InlineData("Sáb", DayOfWeek.Saturday)]
    public void TryParseWeekday_CodigosDescompuestosNfd_DebenNormalizarseANfc(string code, DayOfWeek expected)
    {
        var decomposed = code.Normalize(NormalizationForm.FormD);
        Assert.NotEqual(code.Normalize(NormalizationForm.FormC), decomposed);

        Assert.True(VisitCalendar.TryParseWeekday(decomposed, out var day));
        Assert.Equal(expected, day);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("lun")]
    [InlineData("Mie")]
    [InlineData("Sab")]
    [InlineData(" Lun")]
    [InlineData("Lunes")]
    public void TryParseWeekday_ValoresFueraDelContrato_DebenRechazarse(string? code)
    {
        Assert.False(VisitCalendar.TryParseWeekday(code, out _));
    }

    [Theory]
    [InlineData("09:00", 9)]
    [InlineData("12:00", 12)]
    [InlineData("17:00", 17)]
    [InlineData("18:00", 18)]
    public void TryParseSlot_TurnosEnHoraExactaDe09A18_DebenAceptarse(string value, int expected)
    {
        Assert.True(VisitCalendar.TryParseSlot(value, out var hour));
        Assert.Equal(expected, hour);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("08:00")]
    [InlineData("19:00")]
    [InlineData("9:00")]
    [InlineData("10:30")]
    [InlineData("10:00 ")]
    [InlineData("1O:00")]
    [InlineData("24:00")]
    public void TryParseSlot_FueraDeRangoOConMinutos_DebeRechazarse(string? value)
    {
        Assert.False(VisitCalendar.TryParseSlot(value, out _));
    }

    [Fact]
    public void AllSlots_DebenSerDiezTurnosDe0900A1800()
    {
        Assert.Equal(10, VisitCalendar.AllSlots.Count);
        Assert.Equal("09:00", VisitCalendar.AllSlots[0]);
        Assert.Equal("18:00", VisitCalendar.AllSlots[^1]);
    }

    [Theory]
    [InlineData(2026, 12, 4, "Vie 4 dic")]
    [InlineData(2026, 12, 9, "Mié 9 dic")]
    [InlineData(2026, 12, 12, "Sáb 12 dic")]
    [InlineData(2027, 1, 3, "Dom 3 ene")]
    public void FormatDay_DebeGenerarLaEtiquetaEnEspanolSinPunto(int year, int month, int day, string expected)
    {
        Assert.Equal(expected, VisitCalendar.FormatDay(new DateOnly(year, month, day)));
    }

    [Fact]
    public void ToUtc_DebeInterpretarLaHoraEnCiudadDeMexico()
    {
        // UTC-6 sin horario de verano: 18:00 local es 00:00 UTC del día siguiente.
        Assert.Equal(
            new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero),
            VisitCalendar.ToUtc(new DateOnly(2026, 12, 4), 18));
        Assert.Equal(
            new DateTimeOffset(2026, 7, 1, 15, 0, 0, TimeSpan.Zero),
            VisitCalendar.ToUtc(new DateOnly(2026, 7, 1), 9));
    }

    [Fact]
    public void LocalToday_DebeUsarLaFechaDeCiudadDeMexicoYNoLaUtc()
    {
        Assert.Equal(
            new DateOnly(2026, 12, 3),
            VisitCalendar.LocalToday(new DateTimeOffset(2026, 12, 4, 5, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Horario_ConSlotsByDay_DebeMandarSobreDaysPorSlots()
    {
        var slotsByDay = new Dictionary<string, IReadOnlyList<string?>?>(StringComparer.Ordinal)
        {
            ["Vie"] = ["18:00", "09:00"],
            ["Mié".Normalize(NormalizationForm.FormD)] = ["10:00"]
        };

        var schedule = LandlordVisitSchedule.Create(Guid.NewGuid(), ["Lun"], ["12:00"], slotsByDay, Now);

        Assert.Equal(["Mié", "Vie"], schedule.Days);
        Assert.Equal(["09:00", "10:00", "18:00"], schedule.Slots);
        Assert.Equal(["09:00", "18:00"], schedule.SlotsByDay["Vie"]);
        Assert.Equal(["10:00"], schedule.SlotsByDay["Mié"]);
        Assert.False(schedule.Allows(DayOfWeek.Monday, 12));
        Assert.True(schedule.Allows(DayOfWeek.Friday, 18));
    }

    [Fact]
    public void Horario_SinSlotsByDay_DebeExpandirDaysPorSlots()
    {
        var schedule = LandlordVisitSchedule.Create(
            Guid.NewGuid(), ["Sáb".Normalize(NormalizationForm.FormD), "Lun"], ["18:00", "09:00"], null, Now);

        Assert.Equal(["Lun", "Sáb"], schedule.Days);
        Assert.Equal(["09:00", "18:00"], schedule.Slots);
        Assert.Equal(["09:00", "18:00"], schedule.SlotsByDay["Lun"]);
        Assert.Equal(["09:00", "18:00"], schedule.SlotsByDay["Sáb"]);
    }

    [Fact]
    public void Horario_DiaSinTurnos_DebeOmitirse()
    {
        var slotsByDay = new Dictionary<string, IReadOnlyList<string?>?>(StringComparer.Ordinal)
        {
            ["Lun"] = [],
            ["Mar"] = ["11:00"]
        };

        var schedule = LandlordVisitSchedule.Create(Guid.NewGuid(), null, null, slotsByDay, Now);

        Assert.Equal(["Mar"], schedule.Days);
        Assert.False(schedule.SlotsByDay.ContainsKey("Lun"));
    }

    [Fact]
    public void Horario_Vacio_DebeDevolverLosTresCamposVacios()
    {
        var schedule = LandlordVisitSchedule.Create(Guid.NewGuid(), [], [], null, Now);

        Assert.True(schedule.IsEmpty);
        Assert.Empty(schedule.Days);
        Assert.Empty(schedule.Slots);
        Assert.Empty(schedule.SlotsByDay);
    }

    [Theory]
    [InlineData("19:00")]
    [InlineData("08:00")]
    [InlineData("10:30")]
    public void Horario_TurnoInvalido_DebeLanzarConElCampo(string slot)
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            LandlordVisitSchedule.Create(Guid.NewGuid(), ["Lun"], [slot], null, Now));

        Assert.Equal("slots", exception.ParamName);
    }

    [Fact]
    public void Horario_DiaRepetidoTrasNormalizar_DebeLanzar()
    {
        var slotsByDay = new Dictionary<string, IReadOnlyList<string?>?>(StringComparer.Ordinal)
        {
            ["Mié"] = ["09:00"],
            ["Mié".Normalize(NormalizationForm.FormD)] = ["10:00"]
        };

        var exception = Assert.Throws<ArgumentException>(() =>
            LandlordVisitSchedule.Create(Guid.NewGuid(), null, null, slotsByDay, Now));

        Assert.Equal("slotsByDay", exception.ParamName);
    }

    [Fact]
    public void Horario_DiaInvalidoOTurnoRepetido_DebeLanzar()
    {
        Assert.Equal(
            "days",
            Assert.Throws<ArgumentException>(() =>
                LandlordVisitSchedule.Create(Guid.NewGuid(), ["Mie"], ["09:00"], null, Now)).ParamName);
        Assert.Equal(
            "days",
            Assert.Throws<ArgumentException>(() =>
                LandlordVisitSchedule.Create(Guid.NewGuid(), ["Lun", "Lun"], ["09:00"], null, Now)).ParamName);
        Assert.Equal(
            "slots",
            Assert.Throws<ArgumentException>(() =>
                LandlordVisitSchedule.Create(Guid.NewGuid(), ["Lun"], ["09:00", "09:00"], null, Now)).ParamName);
    }

    public static TheoryData<VisitActor, VisitStatus, VisitStatus, bool> Transitions()
    {
        var data = new TheoryData<VisitActor, VisitStatus, VisitStatus, bool>();
        var allowed = new HashSet<(VisitActor, VisitStatus, VisitStatus)>
        {
            (VisitActor.Arrendador, VisitStatus.Pendiente, VisitStatus.Confirmada),
            (VisitActor.Arrendador, VisitStatus.Pendiente, VisitStatus.Rechazada),
            (VisitActor.Arrendador, VisitStatus.Confirmada, VisitStatus.Cancelada),
            (VisitActor.Estudiante, VisitStatus.Pendiente, VisitStatus.Cancelada),
            (VisitActor.Estudiante, VisitStatus.Confirmada, VisitStatus.Cancelada)
        };

        foreach (var actor in Enum.GetValues<VisitActor>())
        {
            foreach (var from in Enum.GetValues<VisitStatus>())
            {
                foreach (var to in Enum.GetValues<VisitStatus>())
                {
                    data.Add(actor, from, to, allowed.Contains((actor, from, to)));
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Transitions))]
    public void Transition_MatrizCompleta_SoloPermiteLasCincoAcordadas(
        VisitActor actor,
        VisitStatus from,
        VisitStatus to,
        bool allowed)
    {
        var visit = CreateVisit(from);

        var result = visit.Transition(actor, to, "Motivo", Now.AddMinutes(1));

        if (allowed)
        {
            Assert.Equal(VisitTransitionResult.Applied, result);
            Assert.Equal(to, visit.Status);
            Assert.Equal(VisitRequest.IsActiveStatus(to), visit.IsActive);
        }
        else
        {
            Assert.Equal(VisitTransitionResult.InvalidTransition, result);
            Assert.Equal(from, visit.Status);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void Transition_RechazarOCancelarSinMotivo_DebeExigirlo(string? reason)
    {
        var visit = CreateVisit(VisitStatus.Pendiente);

        Assert.Equal(
            VisitTransitionResult.ReasonRequired,
            visit.Transition(VisitActor.Arrendador, VisitStatus.Rechazada, reason, Now));
        Assert.Equal(
            VisitTransitionResult.ReasonRequired,
            visit.Transition(VisitActor.Estudiante, VisitStatus.Cancelada, reason, Now));
        Assert.Equal(VisitStatus.Pendiente, visit.Status);
    }

    [Fact]
    public void Transition_MotivoDe121Caracteres_DebeRechazarse()
    {
        var visit = CreateVisit(VisitStatus.Pendiente);

        Assert.Equal(
            VisitTransitionResult.ReasonTooLong,
            visit.Transition(VisitActor.Arrendador, VisitStatus.Rechazada, new string('a', 121), Now));
        Assert.Equal(
            VisitTransitionResult.Applied,
            visit.Transition(VisitActor.Arrendador, VisitStatus.Rechazada, new string('a', 120), Now));
    }

    [Fact]
    public void Transition_Confirmar_IgnoraElMotivo()
    {
        var visit = CreateVisit(VisitStatus.Pendiente);

        Assert.Equal(
            VisitTransitionResult.Applied,
            visit.Transition(VisitActor.Arrendador, VisitStatus.Confirmada, "no aplica", Now));
        Assert.Null(visit.CancelReason);
    }

    [Fact]
    public void Create_NotaDeMasDe300Caracteres_DebeLanzar()
    {
        Assert.Throws<ArgumentException>(() => VisitRequest.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 12, 4), 10,
            new string('n', 301), Now));

        var visit = VisitRequest.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 12, 4), 18,
            "  Llego   10 min antes  ", Now);
        Assert.Equal("Llego 10 min antes", visit.Note);
        Assert.Equal("18:00", visit.Time);
        Assert.Equal(VisitStatus.Pendiente, visit.Status);
    }

    [Fact]
    public void Create_ConElMismoArrendadorYEstudiante_DebeLanzar()
    {
        var same = Guid.NewGuid();

        Assert.Throws<ArgumentException>(() => VisitRequest.Create(
            Guid.NewGuid(), same, same, new DateOnly(2026, 12, 4), 10, null, Now));
    }

    private static VisitRequest CreateVisit(VisitStatus status) =>
        VisitRequest.Restore(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            new DateOnly(2026, 12, 4), 10, null, status, null, Now, Now);
}
