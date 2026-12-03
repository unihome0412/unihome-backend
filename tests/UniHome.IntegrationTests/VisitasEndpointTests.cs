using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using UniHome.Domain.Accounts;
using UniHome.Domain.Properties;
using UniHome.Domain.Units;
using UniHome.Domain.Visits;
using UniHome.IntegrationTests.TestSupport;

namespace UniHome.IntegrationTests;

/// <summary>
/// EP-M15: horarios y solicitudes de visita de punta a punta. Cada prueba usa
/// cuentas y unidades propias para no compartir turnos. Las fechas se calculan
/// con el reloj real en hora de la Ciudad de México.
/// </summary>
public sealed class VisitasEndpointTests : IClassFixture<UniHomeApiFactory>
{
    private static readonly string[] AllDays = ["Lun", "Mar", "Mié", "Jue", "Vie", "Sáb", "Dom"];
    private static readonly string[] AllSlots =
        ["09:00", "10:00", "11:00", "12:00", "13:00", "14:00", "15:00", "16:00", "17:00", "18:00"];

    private readonly UniHomeApiFactory _factory;

    public VisitasEndpointTests(UniHomeApiFactory factory)
    {
        _factory = factory;
    }

    private static DateOnly Tomorrow => VisitCalendar.LocalToday(DateTimeOffset.UtcNow).AddDays(1);

    private static string TomorrowIso => VisitCalendar.FormatDate(Tomorrow);

    // ---------- Horarios del arrendador ----------

    [Fact]
    public async Task MisHorarios_SinGuardar_DevuelveLosTresCamposVaciosConNoStore()
    {
        var (client, _) = await LoginNewAsync();

        using var response = await client.GetAsync("/api/v1/mis-horarios-visita");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(0, json.RootElement.GetProperty("days").GetArrayLength());
        Assert.Equal(0, json.RootElement.GetProperty("slots").GetArrayLength());
        Assert.Empty(json.RootElement.GetProperty("slotsByDay").EnumerateObject());
    }

    [Fact]
    public async Task MisHorarios_PutConSlotsByDayEnNfd_MandaSobreDaysYDevuelveLosTresCampos()
    {
        var (client, _) = await LoginNewAsync();
        var decomposedWednesday = "Mié".Normalize(NormalizationForm.FormD);
        var body = $$"""
            {
              "days": ["Lun"],
              "slots": ["12:00"],
              "slotsByDay": { "{{decomposedWednesday}}": ["18:00", "09:00"], "Sáb": ["10:00"] }
            }
            """;

        using var put = await client.PutAsync(
            "/api/v1/mis-horarios-visita",
            new StringContent(body, Encoding.UTF8, "application/json"));
        using var get = await client.GetAsync("/api/v1/mis-horarios-visita");

        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        foreach (var response in new[] { put, get })
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = json.RootElement;
            Assert.Equal(["Mié", "Sáb"], root.GetProperty("days").EnumerateArray().Select(item => item.GetString()));
            Assert.Equal(["09:00", "10:00", "18:00"], root.GetProperty("slots").EnumerateArray().Select(item => item.GetString()));
            Assert.Equal(
                ["09:00", "18:00"],
                root.GetProperty("slotsByDay").GetProperty("Mié").EnumerateArray().Select(item => item.GetString()));
            Assert.False(root.GetProperty("slotsByDay").TryGetProperty("Lun", out _));
        }
    }

    [Fact]
    public async Task MisHorarios_PutDaysPorSlots_AceptaElTurnoDeLas1800()
    {
        var (client, _) = await LoginNewAsync();

        using var put = await client.PutAsJsonAsync(
            "/api/v1/mis-horarios-visita",
            new { days = new[] { "Lun", "Vie" }, slots = new[] { "18:00" } });

        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        using var json = JsonDocument.Parse(await put.Content.ReadAsStringAsync());
        Assert.Equal(
            ["18:00"],
            json.RootElement.GetProperty("slotsByDay").GetProperty("Vie").EnumerateArray().Select(item => item.GetString()));
    }

    [Theory]
    [InlineData("""{ "days": ["Lun"], "slots": ["19:00"] }""", "slots")]
    [InlineData("""{ "days": ["Lun"], "slots": ["08:00"] }""", "slots")]
    [InlineData("""{ "days": ["Lun"], "slots": ["10:30"] }""", "slots")]
    [InlineData("""{ "days": ["Mie"], "slots": ["10:00"] }""", "days")]
    [InlineData("""{ "slotsByDay": { "Lunes": ["10:00"] } }""", "slotsByDay")]
    [InlineData("""{ "slotsByDay": { "Lun": ["09:00", "09:00"] } }""", "slotsByDay")]
    public async Task MisHorarios_PutInvalido_DebeResponder400ConElCampo(string body, string field)
    {
        var (client, _) = await LoginNewAsync();

        using var response = await client.PutAsync(
            "/api/v1/mis-horarios-visita",
            new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(json.RootElement.GetProperty("errors").TryGetProperty(field, out _));
    }

    [Theory]
    [InlineData("GET", "/api/v1/mis-horarios-visita")]
    [InlineData("PUT", "/api/v1/mis-horarios-visita")]
    [InlineData("GET", "/api/v1/unidades/7c5bb0b4-6f3e-4f0d-9a2a-1f2f3f4f5f6f/horarios-visita")]
    [InlineData("POST", "/api/v1/unidades/7c5bb0b4-6f3e-4f0d-9a2a-1f2f3f4f5f6f/visitas")]
    [InlineData("GET", "/api/v1/visitas?rol=estudiante")]
    [InlineData("PATCH", "/api/v1/visitas/7c5bb0b4-6f3e-4f0d-9a2a-1f2f3f4f5f6f/estado")]
    public async Task SinSesion_DebeResponder401(string method, string path)
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = method is "GET" ? null : JsonContent.Create(new { })
        };

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        // no-store también en errores, desde el middleware global (igual que M14).
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
    }

    // ---------- Turnos libres ----------

    [Fact]
    public async Task HorariosDeUnidad_DevuelveCatorceDiasSinOcupadosEnHoraDeCdmx()
    {
        var scenario = await ScenarioAsync();
        var secondUnit = await SeedUnitAsync(scenario.Landlord.Id);
        using var taken = await PostVisitAsync(scenario.StudentClient, secondUnit.Id, TomorrowIso, "12:00");
        Assert.Equal(HttpStatusCode.Created, taken.StatusCode);

        var (otherClient, _) = await LoginNewAsync();
        using var response = await otherClient.GetAsync($"/api/v1/unidades/{scenario.Unit.Id}/horarios-visita");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.Equal(scenario.Unit.Id, root.GetProperty("unitId").GetGuid());
        Assert.Equal("America/Mexico_City", root.GetProperty("timeZone").GetString());

        var days = root.GetProperty("days").EnumerateArray().ToArray();
        Assert.InRange(days.Length, 13, 14);
        var tomorrow = days.Single(day => day.GetProperty("fechaIso").GetString() == TomorrowIso);
        Assert.Equal(VisitCalendar.FormatDay(Tomorrow), tomorrow.GetProperty("day").GetString());
        var slots = tomorrow.GetProperty("slots").EnumerateArray().Select(item => item.GetString()).ToArray();
        Assert.DoesNotContain("12:00", slots);
        Assert.Equal("18:00", slots[^1]);
        Assert.Equal(9, slots.Length);
    }

    [Fact]
    public async Task HorariosDeUnidad_UnidadInexistenteONoAprobada_DebeResponder404()
    {
        var scenario = await ScenarioAsync();
        var draft = await SeedUnitAsync(scenario.Landlord.Id, PublicationState.Borrador);

        using var missing = await scenario.StudentClient.GetAsync($"/api/v1/unidades/{Guid.NewGuid()}/horarios-visita");
        using var hidden = await scenario.StudentClient.GetAsync($"/api/v1/unidades/{draft.Id}/horarios-visita");

        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    // ---------- Solicitar visita ----------

    [Fact]
    public async Task Solicitar_TurnoLibre_Responde201ConElContratoMovil()
    {
        var scenario = await ScenarioAsync();

        using var response = await PostVisitAsync(
            scenario.StudentClient, scenario.Unit.Id, TomorrowIso, "18:00", "Voy con mi mamá");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.Equal(scenario.Unit.Id, root.GetProperty("id").GetGuid());
        Assert.NotEqual(Guid.Empty, root.GetProperty("requestId").GetGuid());
        Assert.Equal("Habitación Individual", root.GetProperty("unitName").GetString());
        Assert.Equal(scenario.Landlord.FullName, root.GetProperty("landlord").GetString());
        Assert.Equal(scenario.Student.FullName, root.GetProperty("requesterName").GetString());
        Assert.Equal(VisitCalendar.FormatDay(Tomorrow), root.GetProperty("day").GetString());
        Assert.Equal(TomorrowIso, root.GetProperty("fechaIso").GetString());
        Assert.Equal("18:00", root.GetProperty("time").GetString());
        Assert.Equal("Voy con mi mamá", root.GetProperty("note").GetString());
        Assert.Equal("Pendiente", root.GetProperty("status").GetString());
        Assert.False(root.TryGetProperty("requesterEmail", out _));
        Assert.False(root.TryGetProperty("cancelReason", out _));
        Assert.DoesNotContain("@", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("19:00", "time")]
    [InlineData("08:00", "time")]
    [InlineData("10:15", "time")]
    [InlineData(null, "time")]
    public async Task Solicitar_TurnoInvalido_DebeResponder400(string? time, string field)
    {
        var scenario = await ScenarioAsync();

        using var response = await PostVisitAsync(scenario.StudentClient, scenario.Unit.Id, TomorrowIso, time);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(json.RootElement.GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task Solicitar_FechaONotaInvalidas_DebeResponder400()
    {
        var scenario = await ScenarioAsync();

        using var badDate = await PostVisitAsync(scenario.StudentClient, scenario.Unit.Id, "04-12-2026", "10:00");
        using var longNote = await PostVisitAsync(
            scenario.StudentClient, scenario.Unit.Id, TomorrowIso, "10:00", new string('n', 301));

        Assert.Equal(HttpStatusCode.BadRequest, badDate.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, longNote.StatusCode);
    }

    [Fact]
    public async Task Solicitar_ReglasDeNegocio_Responden422ConCodigoEstable()
    {
        var scenario = await ScenarioAsync();
        var yesterday = VisitCalendar.FormatDate(Tomorrow.AddDays(-2));
        var beyond = VisitCalendar.FormatDate(Tomorrow.AddDays(14));

        using var own = await PostVisitAsync(scenario.LandlordClient, scenario.Unit.Id, TomorrowIso, "10:00");
        using var past = await PostVisitAsync(scenario.StudentClient, scenario.Unit.Id, yesterday, "10:00");
        using var outside = await PostVisitAsync(scenario.StudentClient, scenario.Unit.Id, beyond, "10:00");

        await AssertProblemCodeAsync(own, HttpStatusCode.UnprocessableEntity, "visita_propia");
        await AssertProblemCodeAsync(past, HttpStatusCode.UnprocessableEntity, "horario_pasado");
        await AssertProblemCodeAsync(outside, HttpStatusCode.UnprocessableEntity, "fuera_de_horario");
    }

    [Fact]
    public async Task Solicitar_FueraDelHorarioDelArrendador_DebeResponder422()
    {
        var scenario = await ScenarioAsync(days: [VisitCalendar.ToCode(Tomorrow.DayOfWeek)], slots: ["10:00"]);

        using var otherHour = await PostVisitAsync(scenario.StudentClient, scenario.Unit.Id, TomorrowIso, "11:00");
        using var inside = await PostVisitAsync(scenario.StudentClient, scenario.Unit.Id, TomorrowIso, "10:00");

        await AssertProblemCodeAsync(otherHour, HttpStatusCode.UnprocessableEntity, "fuera_de_horario");
        Assert.Equal(HttpStatusCode.Created, inside.StatusCode);
    }

    [Theory]
    [InlineData(AccountStatus.Suspended)]
    [InlineData(AccountStatus.Deleted)]
    public async Task Solicitar_DuenoSuspendidoOEliminado_DebeResponder404(AccountStatus status)
    {
        var scenario = await ScenarioAsync();
        var landlord = await _factory.Accounts.FindByIdAsync(scenario.Landlord.Id);
        await _factory.Accounts.UpdateAsync(TestAccountFactory.WithStatus(landlord!, status));

        using var response = await PostVisitAsync(scenario.StudentClient, scenario.Unit.Id, TomorrowIso, "10:00");
        using var availability = await scenario.StudentClient.GetAsync($"/api/v1/unidades/{scenario.Unit.Id}/horarios-visita");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, availability.StatusCode);
    }

    [Fact]
    public async Task Solicitar_TurnoOcupadoEnOtraUnidadDelArrendador_DebeResponder409()
    {
        var scenario = await ScenarioAsync();
        var secondUnit = await SeedUnitAsync(scenario.Landlord.Id);
        var (otherStudent, _) = await LoginNewAsync();

        using var first = await PostVisitAsync(scenario.StudentClient, scenario.Unit.Id, TomorrowIso, "13:00");
        using var second = await PostVisitAsync(otherStudent, secondUnit.Id, TomorrowIso, "13:00");

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        await AssertProblemCodeAsync(second, HttpStatusCode.Conflict, "horario_ocupado");
    }

    [Fact]
    public async Task Solicitar_DosSolicitudesSimultaneas_UnaRecibe201YLaOtra409()
    {
        var scenario = await ScenarioAsync();
        var secondUnit = await SeedUnitAsync(scenario.Landlord.Id);
        var (otherStudent, _) = await LoginNewAsync();

        var responses = await Task.WhenAll(
            PostVisitAsync(scenario.StudentClient, scenario.Unit.Id, TomorrowIso, "16:00"),
            PostVisitAsync(otherStudent, secondUnit.Id, TomorrowIso, "16:00"));

        try
        {
            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task Solicitar_SextaPendiente_DebeResponder422LimitePendientes()
    {
        var scenario = await ScenarioAsync();

        for (var hour = 9; hour < 14; hour++)
        {
            using var ok = await PostVisitAsync(
                scenario.StudentClient, scenario.Unit.Id, TomorrowIso, VisitCalendar.FormatSlot(hour));
            Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        }

        using var sixth = await PostVisitAsync(scenario.StudentClient, scenario.Unit.Id, TomorrowIso, "14:00");

        await AssertProblemCodeAsync(sixth, HttpStatusCode.UnprocessableEntity, "limite_pendientes");
    }

    [Fact]
    public async Task Solicitar_ExcedeElRateLimitPorCuenta_DebeResponder429()
    {
        var scenario = await ScenarioAsync();
        var past = VisitCalendar.FormatDate(Tomorrow.AddDays(-3));

        for (var attempt = 0; attempt < 10; attempt++)
        {
            using var rejected = await PostVisitAsync(scenario.StudentClient, scenario.Unit.Id, past, "10:00");
            Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.StatusCode);
        }

        using var limited = await PostVisitAsync(scenario.StudentClient, scenario.Unit.Id, TomorrowIso, "10:00");

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("application/problem+json", limited.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Solicitar_IgnoraCualquierCuentaEnElBody()
    {
        var scenario = await ScenarioAsync();

        using var response = await scenario.StudentClient.PostAsJsonAsync(
            $"/api/v1/unidades/{scenario.Unit.Id}/visitas",
            new { fechaIso = TomorrowIso, time = "10:00", accountId = scenario.Landlord.Id, studentId = scenario.Landlord.Id });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var stored = await _factory.Visits.FindByIdAsync(json.RootElement.GetProperty("requestId").GetGuid());
        Assert.Equal(scenario.Student.Id, stored!.StudentAccountId);
    }

    // ---------- Listado y privacidad ----------

    [Fact]
    public async Task Listar_CorreoSoloParaElArrendadorConVisitaConfirmada()
    {
        var scenario = await ScenarioAsync();
        var requestId = await CreateVisitAsync(scenario, "10:00");

        var pendingForLandlord = await ListSingleAsync(scenario.LandlordClient, "arrendador");
        Assert.Equal(scenario.Student.FullName, pendingForLandlord.GetProperty("requesterName").GetString());
        Assert.False(pendingForLandlord.TryGetProperty("requesterEmail", out _));

        using var confirm = await PatchStatusAsync(scenario.LandlordClient, requestId, "Confirmada");
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        var confirmedForLandlord = await ListSingleAsync(scenario.LandlordClient, "arrendador");
        var confirmedForStudent = await ListSingleAsync(scenario.StudentClient, "estudiante");

        Assert.Equal(scenario.Student.Email.Value, confirmedForLandlord.GetProperty("requesterEmail").GetString());
        Assert.False(confirmedForStudent.TryGetProperty("requesterEmail", out _));
        Assert.Equal("Confirmada", confirmedForStudent.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Listar_ConCursor_PaginaSinRepetirYSoloVisitasPropias()
    {
        var scenario = await ScenarioAsync();
        await CreateVisitAsync(scenario, "09:00");
        await CreateVisitAsync(scenario, "10:00");
        await CreateVisitAsync(scenario, "11:00");
        var (stranger, _) = await LoginNewAsync();

        using var first = await scenario.StudentClient.GetAsync("/api/v1/visitas?rol=estudiante&limite=2");
        using var firstJson = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        var cursor = firstJson.RootElement.GetProperty("nextCursor").GetString();
        using var second = await scenario.StudentClient.GetAsync(
            $"/api/v1/visitas?rol=estudiante&limite=2&cursor={Uri.EscapeDataString(cursor!)}");
        using var secondJson = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        using var foreign = await stranger.GetAsync("/api/v1/visitas?rol=estudiante");
        using var foreignJson = JsonDocument.Parse(await foreign.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Contains("no-store", first.Headers.CacheControl?.ToString());
        var ids = firstJson.RootElement.GetProperty("items").EnumerateArray()
            .Concat(secondJson.RootElement.GetProperty("items").EnumerateArray())
            .Select(item => item.GetProperty("requestId").GetGuid())
            .ToArray();
        Assert.Equal(3, ids.Distinct().Count());
        Assert.Equal(JsonValueKind.Null, secondJson.RootElement.GetProperty("nextCursor").ValueKind);
        Assert.Equal(0, foreignJson.RootElement.GetProperty("items").GetArrayLength());
    }

    [Theory]
    [InlineData("/api/v1/visitas", "rol")]
    [InlineData("/api/v1/visitas?rol=admin", "rol")]
    [InlineData("/api/v1/visitas?rol=estudiante&limite=0", "limite")]
    [InlineData("/api/v1/visitas?rol=estudiante&limite=51", "limite")]
    [InlineData("/api/v1/visitas?rol=estudiante&cursor=no-es-un-cursor", "cursor")]
    public async Task Listar_ParametrosInvalidos_DebeResponder400(string path, string field)
    {
        var (client, _) = await LoginNewAsync();

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(json.RootElement.GetProperty("errors").TryGetProperty(field, out _));
    }

    // ---------- Cambio de estado ----------

    [Fact]
    public async Task CambiarEstado_FlujoCompleto_LiberaElTurnoAlCancelar()
    {
        var scenario = await ScenarioAsync();
        var requestId = await CreateVisitAsync(scenario, "17:00");

        using var confirm = await PatchStatusAsync(scenario.LandlordClient, requestId, "Confirmada");
        using var cancel = await PatchStatusAsync(scenario.StudentClient, requestId, "Cancelada", "Ya no puedo ir");
        var (otherStudent, _) = await LoginNewAsync();
        using var rebook = await PostVisitAsync(otherStudent, scenario.Unit.Id, TomorrowIso, "17:00");

        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        using (var confirmJson = JsonDocument.Parse(await confirm.Content.ReadAsStringAsync()))
        {
            Assert.Equal(scenario.Student.Email.Value, confirmJson.RootElement.GetProperty("requesterEmail").GetString());
        }

        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        using var cancelJson = JsonDocument.Parse(await cancel.Content.ReadAsStringAsync());
        Assert.Equal("Cancelada", cancelJson.RootElement.GetProperty("status").GetString());
        Assert.Equal("Ya no puedo ir", cancelJson.RootElement.GetProperty("cancelReason").GetString());
        Assert.False(cancelJson.RootElement.TryGetProperty("requesterEmail", out _));
        Assert.Equal(HttpStatusCode.Created, rebook.StatusCode);
    }

    [Fact]
    public async Task CambiarEstado_VisitaAjenaOInexistente_DebeResponder404()
    {
        var scenario = await ScenarioAsync();
        var requestId = await CreateVisitAsync(scenario, "10:00");
        var (stranger, _) = await LoginNewAsync();

        using var foreign = await PatchStatusAsync(stranger, requestId, "Cancelada", "x");
        using var missing = await PatchStatusAsync(scenario.StudentClient, Guid.NewGuid(), "Cancelada", "x");

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(VisitStatus.Pendiente, (await _factory.Visits.FindByIdAsync(requestId))!.Status);
    }

    [Theory]
    [InlineData(true, "Confirmada")]
    [InlineData(true, "Rechazada")]
    [InlineData(false, "Cancelada")]
    [InlineData(false, "Pendiente")]
    public async Task CambiarEstado_TransicionNoPermitida_DebeResponder409(bool asStudent, string status)
    {
        var scenario = await ScenarioAsync();
        var requestId = await CreateVisitAsync(scenario, "10:00");
        var client = asStudent ? scenario.StudentClient : scenario.LandlordClient;

        using var response = await PatchStatusAsync(client, requestId, status, "motivo");

        await AssertProblemCodeAsync(response, HttpStatusCode.Conflict, "transicion_invalida");
    }

    [Theory]
    [InlineData("Rechazada", null, "cancelReason")]
    [InlineData("Rechazada", "", "cancelReason")]
    [InlineData("Cancelada", "LONG", "cancelReason")]
    [InlineData("confirmada", null, "status")]
    [InlineData("1", null, "status")]
    [InlineData(null, null, "status")]
    public async Task CambiarEstado_CuerpoInvalido_DebeResponder400(string? status, string? reason, string field)
    {
        var scenario = await ScenarioAsync();
        var requestId = await CreateVisitAsync(scenario, "10:00");

        using var response = await PatchStatusAsync(
            scenario.LandlordClient, requestId, status, reason == "LONG" ? new string('m', 121) : reason);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(json.RootElement.GetProperty("errors").TryGetProperty(field, out _));
    }

    // ---------- Suspensión ----------

    [Fact]
    public async Task SuspenderArrendador_CancelaSusVisitasActivas()
    {
        var scenario = await ScenarioAsync();
        var requestId = await CreateVisitAsync(scenario, "10:00");
        var adminClient = await LoginAdminAsync();

        using var suspend = await adminClient.PutAsJsonAsync(
            $"/api/v1/admin/cuentas/{scenario.Landlord.Id}/estado",
            new { suspendida = true });

        Assert.Equal(HttpStatusCode.OK, suspend.StatusCode);
        var stored = await _factory.Visits.FindByIdAsync(requestId);
        Assert.Equal(VisitStatus.Cancelada, stored!.Status);
        Assert.Equal("Cuenta no disponible", stored.CancelReason);
    }

    // ---------- Apoyo ----------

    private sealed record Scenario(
        Account Landlord,
        HttpClient LandlordClient,
        Account Student,
        HttpClient StudentClient,
        Unit Unit);

    private async Task<Scenario> ScenarioAsync(string[]? days = null, string[]? slots = null)
    {
        var (landlordClient, landlord) = await LoginNewAsync();
        var (studentClient, student) = await LoginNewAsync();
        var unit = await SeedUnitAsync(landlord.Id);

        using var schedule = await landlordClient.PutAsJsonAsync(
            "/api/v1/mis-horarios-visita",
            new { days = days ?? AllDays, slots = slots ?? AllSlots });
        Assert.Equal(HttpStatusCode.OK, schedule.StatusCode);

        return new Scenario(landlord, landlordClient, student, studentClient, unit);
    }

    private async Task<(HttpClient Client, Account Account)> LoginNewAsync()
    {
        var account = await AuthTestHelpers.SeedAccountAsync(_factory, AuthTestHelpers.UniqueEmail());
        var client = _factory.CreateClient();
        using var login = await AuthTestHelpers.LoginAsync(client, account.Email.Value);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        return (client, account);
    }

    private async Task<HttpClient> LoginAdminAsync()
    {
        var existing = await _factory.Accounts.FindByIdAsync(UniHomeApiFactory.TestAdminAccountId);
        var admin = existing ?? await AuthTestHelpers.SeedAccountAsync(
            _factory,
            "admin.visitas@uni.edu",
            id: UniHomeApiFactory.TestAdminAccountId);
        var client = _factory.CreateClient();
        using var login = await AuthTestHelpers.LoginAsync(client, admin.Email.Value);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        return client;
    }

    private async Task<Unit> SeedUnitAsync(Guid ownerId, PublicationState state = PublicationState.Aprobada)
    {
        var unit = Unit.Restore(
            Guid.NewGuid(),
            Guid.NewGuid(),
            ownerId,
            Guid.NewGuid(),
            UnitType.Habitacion,
            Occupancy.Individual,
            1,
            3000,
            12,
            ForWhom.Mixto,
            BathroomType.Privado,
            FurnitureType.Amueblado,
            ["Cama"],
            null,
            "Cerca del campus",
            "No fumar",
            [],
            [],
            state,
            DateTimeOffset.UtcNow,
            UnitAvailability.Disponible);
        await _factory.Units.AddAsync(unit);
        return unit;
    }

    private static Task<HttpResponseMessage> PostVisitAsync(
        HttpClient client,
        Guid unitId,
        string? fechaIso,
        string? time,
        string? note = null) =>
        client.PostAsJsonAsync($"/api/v1/unidades/{unitId}/visitas", new { fechaIso, time, note });

    private static Task<HttpResponseMessage> PatchStatusAsync(
        HttpClient client,
        Guid requestId,
        string? status,
        string? cancelReason = null) =>
        client.PatchAsJsonAsync($"/api/v1/visitas/{requestId}/estado", new { status, cancelReason });

    private static async Task<Guid> CreateVisitAsync(Scenario scenario, string time)
    {
        using var response = await PostVisitAsync(scenario.StudentClient, scenario.Unit.Id, TomorrowIso, time);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("requestId").GetGuid();
    }

    private static async Task<JsonElement> ListSingleAsync(HttpClient client, string rol)
    {
        using var response = await client.GetAsync($"/api/v1/visitas?rol={rol}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("items").EnumerateArray().Single().Clone();
    }

    private static async Task AssertProblemCodeAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
    }
}
