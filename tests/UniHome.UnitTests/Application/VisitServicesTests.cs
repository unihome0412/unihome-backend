using UniHome.Application.Common;
using UniHome.Application.Devices.Abstractions;
using UniHome.Application.Visits;
using UniHome.Application.Visits.Abstractions;
using UniHome.Domain.Accounts;
using UniHome.Domain.Properties;
using UniHome.Domain.Units;
using UniHome.Domain.Visits;
using UniHome.Infrastructure.Redis;
using UniHome.UnitTests.TestSupport;

namespace UniHome.UnitTests.Application;

/// <summary>
/// EP-M15: casos de uso de horarios y visitas con dobles en memoria. El reloj
/// está fijo en el jueves 3 de diciembre de 2026, 10:00 de la Ciudad de México
/// (16:00 UTC).
/// </summary>
public sealed class VisitServicesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 16, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 3);
    private static readonly DateOnly Tomorrow = new(2026, 12, 4);

    private sealed class Context
    {
        public InMemoryAccountRepository Accounts { get; } = new();
        public FakeUnitRepository Units { get; } = new();
        public InMemoryVisitScheduleRepository Schedules { get; } = new();
        public InMemoryVisitRequestRepository Visits { get; } = new();
        public CapturingPushNotificationQueue Push { get; } = new();
        public MutableClock Clock { get; } = new(Now);

        public required Account Landlord { get; init; }
        public required Account Student { get; init; }
        public required Unit Unit { get; init; }

        public VisitableUnitResolver Resolver => new(Units, Accounts);
        public VisitViewAssembler Views => new(Units, Accounts);

        public RequestVisitService Request(InMemoryDistributedRateLimiter? limiter = null) =>
            new(Resolver, Schedules, Visits, Views, limiter ?? new InMemoryDistributedRateLimiter(Clock), Push, Clock);

        public GetUnitVisitAvailabilityService Availability => new(Resolver, Schedules, Visits, Clock);

        public ChangeVisitStatusService ChangeStatus => new(Visits, Views, Push, Clock);

        public ListVisitsService List => new(Visits, Views);

        public VisitScheduleService Schedule => new(Schedules, Clock);

        public async Task<Account> AddStudentAsync(string email)
        {
            var account = AccountTestData.Create(email);
            await Accounts.AddAsync(account);
            return account;
        }

        public async Task<Unit> AddUnitAsync(
            Guid ownerId,
            PublicationState state = PublicationState.Aprobada,
            UnitAvailability availability = UnitAvailability.Disponible)
        {
            var unit = CreateUnit(ownerId, state, availability);
            await Units.AddAsync(unit);
            return unit;
        }
    }

    private static async Task<Context> CreateAsync(bool withFullSchedule = true)
    {
        var accounts = new InMemoryAccountRepository();
        var landlord = AccountTestData.Create("arrendador@uni.edu");
        var student = AccountTestData.Create("estudiante@uni.edu");
        var unit = CreateUnit(landlord.Id, PublicationState.Aprobada);

        var context = new Context { Landlord = landlord, Student = student, Unit = unit };
        await context.Accounts.AddAsync(landlord);
        await context.Accounts.AddAsync(student);
        await context.Units.AddAsync(unit);

        if (withFullSchedule)
        {
            await context.Schedules.SaveAsync(LandlordVisitSchedule.Create(
                landlord.Id, VisitCalendar.WeekdayCodes.ToArray(), VisitCalendar.AllSlots.ToArray(), null, Now));
        }

        return context;
    }

    private static Unit CreateUnit(
        Guid ownerId,
        PublicationState state,
        UnitAvailability availability = UnitAvailability.Disponible)
    {
        var created = Unit.Create(
            Guid.NewGuid(), ownerId, Guid.NewGuid(), UnitType.Habitacion, Occupancy.Individual,
            1, 3500m, 12m, ForWhom.Mixto, BathroomType.Privado, FurnitureType.SinMuebles,
            furnitureItems: null, template: null, Now);

        return Unit.Restore(
            created.Id, created.PropertyId, created.OwnerAccountId, created.UniversityId, created.Type,
            created.Occupancy, created.Places, created.PricePerPlace, created.SizeM2, created.ForWhom,
            created.Bathroom, created.Furniture, created.FurnitureItems, created.Template, created.ZoneInfo,
            created.Rules, created.Services, created.Photos, state, created.CreatedAt,
            availability: availability);
    }

    private static Task<OperationResult<VisitItemView>> RequestAsync(
        Context context,
        Account student,
        Unit unit,
        DateOnly date,
        string time,
        string? note = null) =>
        context.Request().RequestAsync(student.Id, unit.Id, VisitCalendar.FormatDate(date), time, note);

    // ---------- Solicitar visita ----------

    [Fact]
    public async Task Solicitar_TurnoLibre_CreaPendienteYAvisaAlArrendadorSinDatosPersonales()
    {
        var context = await CreateAsync();

        var result = await RequestAsync(context, context.Student, context.Unit, Tomorrow, "10:00", "Llego puntual");

        Assert.Equal(OperationStatus.Success, result.Status);
        var view = result.Value!;
        Assert.Equal(context.Unit.Id, view.UnitId);
        Assert.Equal("Vie 4 dic", view.Day);
        Assert.Equal("2026-12-04", view.FechaIso);
        Assert.Equal("10:00", view.Time);
        Assert.Equal(VisitStatus.Pendiente, view.Status);
        Assert.Equal(context.Landlord.FullName, view.Landlord);
        Assert.Equal(context.Student.FullName, view.RequesterName);
        Assert.Null(view.RequesterEmail);

        var job = Assert.IsType<VisitPushJob>(Assert.Single(context.Push.Jobs));
        Assert.Equal(context.Landlord.Id, job.RecipientAccountId);
        Assert.Equal(view.RequestId, job.VisitId);
        Assert.Equal(VisitPushKind.NuevaSolicitud, job.Kind);
    }

    [Fact]
    public async Task Solicitar_UltimoTurnoDeLas1800_DebeAceptarse()
    {
        var context = await CreateAsync();

        var result = await RequestAsync(context, context.Student, context.Unit, Tomorrow, "18:00");

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal("18:00", result.Value!.Time);
    }

    [Theory]
    [InlineData("2026-12-04", "19:00", "time")]
    [InlineData("2026-12-04", "08:00", "time")]
    [InlineData("2026-12-04", "10:30", "time")]
    [InlineData("04/12/2026", "10:00", "fechaIso")]
    [InlineData("2026-13-01", "10:00", "fechaIso")]
    public async Task Solicitar_FormatoInvalido_DebeResponderValidacion(string fecha, string time, string field)
    {
        var context = await CreateAsync();

        var result = await context.Request().RequestAsync(context.Student.Id, context.Unit.Id, fecha, time, null);

        Assert.Equal(OperationStatus.ValidationFailed, result.Status);
        Assert.True(result.ValidationErrors.ContainsKey(field));
        Assert.Empty(context.Visits.All);
    }

    [Fact]
    public async Task Solicitar_NotaDeMasDe300_DebeResponderValidacion()
    {
        var context = await CreateAsync();

        var result = await RequestAsync(context, context.Student, context.Unit, Tomorrow, "10:00", new string('n', 301));

        Assert.Equal(OperationStatus.ValidationFailed, result.Status);
        Assert.True(result.ValidationErrors.ContainsKey("note"));
    }

    [Fact]
    public async Task Solicitar_UnidadPropia_DebeResponder422VisitaPropia()
    {
        var context = await CreateAsync();

        var result = await RequestAsync(context, context.Landlord, context.Unit, Tomorrow, "10:00");

        Assert.Equal(OperationStatus.Unprocessable, result.Status);
        Assert.Equal(VisitErrorCodes.OwnUnit, result.ErrorCode);
    }

    [Fact]
    public async Task Solicitar_TurnoQueYaEmpezo_DebeResponder422HorarioPasado()
    {
        var context = await CreateAsync();

        // Son las 10:00 en la Ciudad de México: 10:00 ya empezó, 11:00 no.
        var started = await RequestAsync(context, context.Student, context.Unit, Today, "10:00");
        var yesterday = await RequestAsync(context, context.Student, context.Unit, Today.AddDays(-1), "18:00");
        var next = await RequestAsync(context, context.Student, context.Unit, Today, "11:00");

        Assert.Equal(VisitErrorCodes.PastSlot, started.ErrorCode);
        Assert.Equal(VisitErrorCodes.PastSlot, yesterday.ErrorCode);
        Assert.Equal(OperationStatus.Success, next.Status);
    }

    [Fact]
    public async Task Solicitar_FueraDelHorarioODeLaVentana_DebeResponder422FueraDeHorario()
    {
        var context = await CreateAsync(withFullSchedule: false);
        await context.Schedules.SaveAsync(LandlordVisitSchedule.Create(
            context.Landlord.Id, ["Vie"], ["10:00"], null, Now));

        var otherHour = await RequestAsync(context, context.Student, context.Unit, Tomorrow, "11:00");
        var otherDay = await RequestAsync(context, context.Student, context.Unit, Tomorrow.AddDays(1), "10:00");
        var beyondWindow = await RequestAsync(context, context.Student, context.Unit, Tomorrow.AddDays(14), "10:00");
        var lastDayOfWindow = await RequestAsync(context, context.Student, context.Unit, Tomorrow.AddDays(7), "10:00");

        Assert.Equal(VisitErrorCodes.OutsideSchedule, otherHour.ErrorCode);
        Assert.Equal(VisitErrorCodes.OutsideSchedule, otherDay.ErrorCode);
        Assert.Equal(VisitErrorCodes.OutsideSchedule, beyondWindow.ErrorCode);
        Assert.Equal(OperationStatus.Success, lastDayOfWindow.Status);
    }

    [Fact]
    public async Task Solicitar_ArrendadorSinHorario_DebeResponder422FueraDeHorario()
    {
        var context = await CreateAsync(withFullSchedule: false);

        var result = await RequestAsync(context, context.Student, context.Unit, Tomorrow, "10:00");

        Assert.Equal(VisitErrorCodes.OutsideSchedule, result.ErrorCode);
    }

    [Theory]
    [InlineData(AccountStatus.Suspended)]
    [InlineData(AccountStatus.Deleted)]
    public async Task Solicitar_DuenoSuspendidoOEliminado_DebeResponder404(AccountStatus status)
    {
        var context = await CreateAsync();
        await context.Accounts.UpdateAsync(AccountTestData.WithStatus(context.Landlord, status));

        var result = await RequestAsync(context, context.Student, context.Unit, Tomorrow, "10:00");

        Assert.Equal(OperationStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task Solicitar_UnidadNoAprobadaOInexistente_DebeResponder404()
    {
        var context = await CreateAsync();
        var draft = await context.AddUnitAsync(context.Landlord.Id, PublicationState.Borrador);

        var hidden = await RequestAsync(context, context.Student, draft, Tomorrow, "10:00");
        var missing = await context.Request().RequestAsync(
            context.Student.Id, Guid.NewGuid(), "2026-12-04", "10:00", null);

        Assert.Equal(OperationStatus.NotFound, hidden.Status);
        Assert.Equal(OperationStatus.NotFound, missing.Status);
    }

    [Theory]
    [InlineData(UnitAvailability.Ocupado)]
    [InlineData(UnitAvailability.Mantenimiento)]
    public async Task Solicitar_UnidadAprobadaPeroNoDisponible_DebeResponder404(
        UnitAvailability availability)
    {
        var context = await CreateAsync();
        var hidden = await context.AddUnitAsync(
            context.Landlord.Id, PublicationState.Aprobada, availability);

        var request = await RequestAsync(context, context.Student, hidden, Tomorrow, "10:00");
        var availabilityResult = await context.Availability.GetAsync(hidden.Id);

        Assert.Equal(OperationStatus.NotFound, request.Status);
        Assert.Equal(OperationStatus.NotFound, availabilityResult.Status);
    }

    [Fact]
    public async Task Solicitar_TurnoOcupadoEnOtraUnidadDelMismoArrendador_DebeResponder409()
    {
        var context = await CreateAsync();
        var secondUnit = await context.AddUnitAsync(context.Landlord.Id);
        var otherStudent = await context.AddStudentAsync("otra@uni.edu");

        var first = await RequestAsync(context, context.Student, context.Unit, Tomorrow, "12:00");
        var second = await RequestAsync(context, otherStudent, secondUnit, Tomorrow, "12:00");

        Assert.Equal(OperationStatus.Success, first.Status);
        Assert.Equal(OperationStatus.Conflict, second.Status);
        Assert.Equal(VisitErrorCodes.SlotTaken, second.ErrorCode);
    }

    [Fact]
    public async Task Solicitar_TurnoLiberadoPorCancelacion_DebePoderReservarseOtraVez()
    {
        var context = await CreateAsync();
        var otherStudent = await context.AddStudentAsync("otra@uni.edu");
        var first = await RequestAsync(context, context.Student, context.Unit, Tomorrow, "12:00");

        var cancel = await context.ChangeStatus.ChangeAsync(
            context.Student.Id, first.Value!.RequestId, VisitStatus.Cancelada, "Ya no puedo");
        var again = await RequestAsync(context, otherStudent, context.Unit, Tomorrow, "12:00");

        Assert.Equal(OperationStatus.Success, cancel.Status);
        Assert.Equal(OperationStatus.Success, again.Status);
    }

    [Fact]
    public async Task Solicitar_DosSolicitudesSimultaneasAlMismoTurno_SoloUnaGana()
    {
        var context = await CreateAsync();
        var secondUnit = await context.AddUnitAsync(context.Landlord.Id);
        var otherStudent = await context.AddStudentAsync("otra@uni.edu");

        var results = await Task.WhenAll(
            Task.Run(() => RequestAsync(context, context.Student, context.Unit, Tomorrow, "15:00")),
            Task.Run(() => RequestAsync(context, otherStudent, secondUnit, Tomorrow, "15:00")));

        Assert.Equal(1, results.Count(result => result.Status == OperationStatus.Success));
        Assert.Equal(1, results.Count(result => result.ErrorCode == VisitErrorCodes.SlotTaken));
        Assert.Single(context.Visits.All, visit => visit.IsActive);
    }

    [Fact]
    public async Task Solicitar_SextaPendiente_DebeResponder422LimitePendientes()
    {
        var context = await CreateAsync();

        for (var hour = 9; hour < 14; hour++)
        {
            var ok = await RequestAsync(context, context.Student, context.Unit, Tomorrow, VisitCalendar.FormatSlot(hour));
            Assert.Equal(OperationStatus.Success, ok.Status);
        }

        var sixth = await RequestAsync(context, context.Student, context.Unit, Tomorrow, "14:00");

        Assert.Equal(OperationStatus.Unprocessable, sixth.Status);
        Assert.Equal(VisitErrorCodes.PendingLimit, sixth.ErrorCode);
    }

    [Fact]
    public async Task Solicitar_ConfirmadasNoCuentanParaElLimiteDePendientes()
    {
        var context = await CreateAsync();

        for (var hour = 9; hour < 14; hour++)
        {
            var ok = await RequestAsync(context, context.Student, context.Unit, Tomorrow, VisitCalendar.FormatSlot(hour));
            await context.ChangeStatus.ChangeAsync(context.Landlord.Id, ok.Value!.RequestId, VisitStatus.Confirmada, null);
        }

        var sixth = await RequestAsync(context, context.Student, context.Unit, Tomorrow, "14:00");

        Assert.Equal(OperationStatus.Success, sixth.Status);
    }

    [Fact]
    public async Task Solicitar_ExcedeElRateLimitPorCuenta_DebeResponder429()
    {
        var context = await CreateAsync();
        var limiter = new InMemoryDistributedRateLimiter(context.Clock);
        var service = context.Request(limiter);

        for (var attempt = 0; attempt < RequestVisitService.RequestsPerWindow; attempt++)
        {
            // Intentos que terminan en 422 también cuentan para el límite.
            await service.RequestAsync(context.Student.Id, context.Unit.Id, "2026-12-01", "10:00", null);
        }

        var limited = await service.RequestAsync(context.Student.Id, context.Unit.Id, "2026-12-04", "10:00", null);

        Assert.Equal(OperationStatus.RateLimited, limited.Status);
    }

    // ---------- Turnos libres ----------

    [Fact]
    public async Task Disponibilidad_DebeQuitarOcupadosYPasadosEIncluirElTurnoDeLas1800()
    {
        var context = await CreateAsync();
        var secondUnit = await context.AddUnitAsync(context.Landlord.Id);
        await RequestAsync(context, context.Student, secondUnit, Tomorrow, "12:00");

        var result = await context.Availability.GetAsync(context.Unit.Id);

        Assert.Equal(OperationStatus.Success, result.Status);
        var view = result.Value!;
        Assert.Equal(VisitCalendar.TimeZoneId, view.TimeZone);
        Assert.Equal(14, view.Days.Count);

        var today = view.Days[0];
        Assert.Equal("2026-12-03", today.FechaIso);
        Assert.Equal("Jue 3 dic", today.Day);
        Assert.Equal(["11:00", "12:00", "13:00", "14:00", "15:00", "16:00", "17:00", "18:00"], today.Slots);

        var tomorrow = view.Days[1];
        Assert.DoesNotContain("12:00", tomorrow.Slots);
        Assert.Equal(9, tomorrow.Slots.Count);
        Assert.Equal("18:00", tomorrow.Slots[^1]);
        Assert.Equal("2026-12-16", view.Days[^1].FechaIso);
    }

    [Fact]
    public async Task Disponibilidad_SoloDiasDelHorario()
    {
        var context = await CreateAsync(withFullSchedule: false);
        await context.Schedules.SaveAsync(LandlordVisitSchedule.Create(
            context.Landlord.Id, ["Mié", "Sáb"], ["18:00"], null, Now));

        var result = await context.Availability.GetAsync(context.Unit.Id);

        Assert.Equal(
            ["2026-12-05", "2026-12-09", "2026-12-12", "2026-12-16"],
            result.Value!.Days.Select(day => day.FechaIso));
        Assert.All(result.Value.Days, day => Assert.Equal(["18:00"], day.Slots));
    }

    [Fact]
    public async Task Disponibilidad_SinHorario_DevuelveListaVacia()
    {
        var context = await CreateAsync(withFullSchedule: false);

        var result = await context.Availability.GetAsync(context.Unit.Id);

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Empty(result.Value!.Days);
    }

    [Fact]
    public async Task Disponibilidad_DuenoSuspendido_DebeResponder404()
    {
        var context = await CreateAsync();
        await context.Accounts.UpdateAsync(AccountTestData.WithStatus(context.Landlord, AccountStatus.Suspended));

        var result = await context.Availability.GetAsync(context.Unit.Id);

        Assert.Equal(OperationStatus.NotFound, result.Status);
    }

    // ---------- Cambio de estado ----------

    private static async Task<(Context Context, Guid VisitId)> WithPendingAsync()
    {
        var context = await CreateAsync();
        var created = await RequestAsync(context, context.Student, context.Unit, Tomorrow, "10:00");
        context.Push.Jobs.Clear();
        return (context, created.Value!.RequestId);
    }

    [Fact]
    public async Task Arrendador_Confirma_AvisaAlEstudianteYVeElCorreo()
    {
        var (context, visitId) = await WithPendingAsync();

        var result = await context.ChangeStatus.ChangeAsync(context.Landlord.Id, visitId, VisitStatus.Confirmada, null);

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(VisitStatus.Confirmada, result.Value!.Status);
        Assert.Equal(context.Student.Email.Value, result.Value.RequesterEmail);
        var job = Assert.IsType<VisitPushJob>(Assert.Single(context.Push.Jobs));
        Assert.Equal(context.Student.Id, job.RecipientAccountId);
        Assert.Equal(VisitPushKind.Confirmada, job.Kind);
    }

    [Fact]
    public async Task Arrendador_Rechaza_ConMotivoLiberaElTurnoYAvisa()
    {
        var (context, visitId) = await WithPendingAsync();

        var withoutReason = await context.ChangeStatus.ChangeAsync(context.Landlord.Id, visitId, VisitStatus.Rechazada, " ");
        var result = await context.ChangeStatus.ChangeAsync(
            context.Landlord.Id, visitId, VisitStatus.Rechazada, "No estaré disponible");

        Assert.Equal(OperationStatus.ValidationFailed, withoutReason.Status);
        Assert.True(withoutReason.ValidationErrors.ContainsKey("cancelReason"));
        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal("No estaré disponible", result.Value!.CancelReason);
        Assert.Null(result.Value.RequesterEmail);
        Assert.Equal(VisitPushKind.Rechazada, Assert.IsType<VisitPushJob>(Assert.Single(context.Push.Jobs)).Kind);
        Assert.Empty(await context.Visits.ListActiveSlotsAsync(context.Landlord.Id, Tomorrow, Tomorrow));
    }

    [Fact]
    public async Task Arrendador_CancelaConfirmada_AvisaAlEstudiante()
    {
        var (context, visitId) = await WithPendingAsync();
        await context.ChangeStatus.ChangeAsync(context.Landlord.Id, visitId, VisitStatus.Confirmada, null);
        context.Push.Jobs.Clear();

        var result = await context.ChangeStatus.ChangeAsync(
            context.Landlord.Id, visitId, VisitStatus.Cancelada, "Surgió un imprevisto");

        Assert.Equal(OperationStatus.Success, result.Status);
        var job = Assert.IsType<VisitPushJob>(Assert.Single(context.Push.Jobs));
        Assert.Equal(context.Student.Id, job.RecipientAccountId);
        Assert.Equal(VisitPushKind.CanceladaPorArrendador, job.Kind);
    }

    [Fact]
    public async Task Estudiante_CancelaPendiente_AvisaAlArrendador()
    {
        var (context, visitId) = await WithPendingAsync();

        var result = await context.ChangeStatus.ChangeAsync(
            context.Student.Id, visitId, VisitStatus.Cancelada, "Ya encontré lugar");

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Null(result.Value!.RequesterEmail);
        var job = Assert.IsType<VisitPushJob>(Assert.Single(context.Push.Jobs));
        Assert.Equal(context.Landlord.Id, job.RecipientAccountId);
        Assert.Equal(VisitPushKind.CanceladaPorEstudiante, job.Kind);
    }

    [Theory]
    [InlineData(true, VisitStatus.Confirmada)]
    [InlineData(true, VisitStatus.Rechazada)]
    [InlineData(false, VisitStatus.Cancelada)]
    [InlineData(false, VisitStatus.Pendiente)]
    public async Task TransicionNoPermitida_DebeResponder409SinAvisar(bool asStudent, VisitStatus target)
    {
        var (context, visitId) = await WithPendingAsync();
        var actor = asStudent ? context.Student.Id : context.Landlord.Id;

        // El arrendador no puede cancelar una pendiente (debe rechazarla) ni regresarla a Pendiente;
        // el estudiante no puede confirmar ni rechazar.
        var result = await context.ChangeStatus.ChangeAsync(actor, visitId, target, "motivo");

        Assert.Equal(OperationStatus.Conflict, result.Status);
        Assert.Equal(VisitErrorCodes.InvalidTransition, result.ErrorCode);
        Assert.Empty(context.Push.Jobs);
        Assert.Equal(VisitStatus.Pendiente, (await context.Visits.FindByIdAsync(visitId))!.Status);
    }

    [Fact]
    public async Task EstadoFinal_NoAdmiteMasCambios()
    {
        var (context, visitId) = await WithPendingAsync();
        await context.ChangeStatus.ChangeAsync(context.Student.Id, visitId, VisitStatus.Cancelada, "x");

        var result = await context.ChangeStatus.ChangeAsync(context.Landlord.Id, visitId, VisitStatus.Confirmada, null);

        Assert.Equal(OperationStatus.Conflict, result.Status);
    }

    [Fact]
    public async Task CuentaAjena_DebeResponder404()
    {
        var (context, visitId) = await WithPendingAsync();
        var stranger = await context.AddStudentAsync("ajena@uni.edu");

        var result = await context.ChangeStatus.ChangeAsync(stranger.Id, visitId, VisitStatus.Cancelada, "x");
        var missing = await context.ChangeStatus.ChangeAsync(context.Student.Id, Guid.NewGuid(), VisitStatus.Cancelada, "x");

        Assert.Equal(OperationStatus.NotFound, result.Status);
        Assert.Equal(OperationStatus.NotFound, missing.Status);
    }

    [Fact]
    public async Task Motivo_DeMasDe120OEstadoInvalido_DebeResponderValidacion()
    {
        var (context, visitId) = await WithPendingAsync();

        var tooLong = await context.ChangeStatus.ChangeAsync(
            context.Student.Id, visitId, VisitStatus.Cancelada, new string('m', 121));
        var noStatus = await context.ChangeStatus.ChangeAsync(context.Student.Id, visitId, null, "x");

        Assert.Equal(OperationStatus.ValidationFailed, tooLong.Status);
        Assert.True(tooLong.ValidationErrors.ContainsKey("cancelReason"));
        Assert.Equal(OperationStatus.ValidationFailed, noStatus.Status);
        Assert.True(noStatus.ValidationErrors.ContainsKey("status"));
    }

    // ---------- Listado ----------

    [Fact]
    public async Task Listar_PorRolYConCursor_DevuelvePaginasSinRepetir()
    {
        var context = await CreateAsync();

        for (var hour = 9; hour < 12; hour++)
        {
            context.Clock.UtcNow = Now.AddMinutes(hour);
            await RequestAsync(context, context.Student, context.Unit, Tomorrow, VisitCalendar.FormatSlot(hour));
        }

        var first = await context.List.ListAsync(context.Student.Id, VisitListRole.Estudiante, null, 2);
        var second = await context.List.ListAsync(context.Student.Id, VisitListRole.Estudiante, first.Next, 2);
        var asLandlord = await context.List.ListAsync(context.Student.Id, VisitListRole.Arrendador, null, 20);

        Assert.Equal(["11:00", "10:00"], first.Items.Select(item => item.Time));
        Assert.NotNull(first.Next);
        Assert.Equal(["09:00"], second.Items.Select(item => item.Time));
        Assert.Null(second.Next);
        Assert.Empty(asLandlord.Items);
    }

    [Fact]
    public async Task Listar_CorreoDelEstudiante_SoloParaElArrendadorYSoloConfirmada()
    {
        var context = await CreateAsync();
        var pending = await RequestAsync(context, context.Student, context.Unit, Tomorrow, "09:00");
        var confirmed = await RequestAsync(context, context.Student, context.Unit, Tomorrow, "10:00");
        await context.ChangeStatus.ChangeAsync(
            context.Landlord.Id, confirmed.Value!.RequestId, VisitStatus.Confirmada, null);

        var landlordView = await context.List.ListAsync(context.Landlord.Id, VisitListRole.Arrendador, null, 20);
        var studentView = await context.List.ListAsync(context.Student.Id, VisitListRole.Estudiante, null, 20);

        Assert.Equal(
            context.Student.Email.Value,
            landlordView.Items.Single(item => item.RequestId == confirmed.Value.RequestId).RequesterEmail);
        Assert.Null(landlordView.Items.Single(item => item.RequestId == pending.Value!.RequestId).RequesterEmail);
        Assert.All(studentView.Items, item => Assert.Null(item.RequesterEmail));
        Assert.All(landlordView.Items, item => Assert.Equal(context.Student.FullName, item.RequesterName));
    }

    // ---------- Horario del arrendador ----------

    [Fact]
    public async Task Horario_SinGuardar_DevuelveVacio()
    {
        var context = await CreateAsync(withFullSchedule: false);

        var schedule = await context.Schedule.GetAsync(context.Landlord.Id);

        Assert.True(schedule.IsEmpty);
    }

    [Fact]
    public async Task Horario_Reemplazar_ConTurnoInvalido_DevuelveValidacionSinGuardar()
    {
        var context = await CreateAsync(withFullSchedule: false);

        var invalid = await context.Schedule.ReplaceAsync(context.Landlord.Id, ["Lun"], ["19:00"], null);
        var valid = await context.Schedule.ReplaceAsync(context.Landlord.Id, ["Lun"], ["18:00"], null);

        Assert.Equal(OperationStatus.ValidationFailed, invalid.Status);
        Assert.True(invalid.ValidationErrors.ContainsKey("slots"));
        Assert.DoesNotContain("Parameter", invalid.ValidationErrors["slots"][0], StringComparison.Ordinal);
        Assert.Equal(OperationStatus.Success, valid.Status);
        Assert.True((await context.Schedule.GetAsync(context.Landlord.Id)).Allows(DayOfWeek.Monday, 18));
    }
}
