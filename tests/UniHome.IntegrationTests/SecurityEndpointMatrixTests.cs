using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using SkiaSharp;
using UniHome.Domain.Accounts;
using UniHome.Domain.Chat;
using UniHome.Domain.OccupancyLinks;
using UniHome.Domain.Properties;
using UniHome.Domain.Units;
using UniHome.Domain.Verification;
using UniHome.IntegrationTests.TestSupport;

namespace UniHome.IntegrationTests;

/// <summary>
/// Cobertura negativa dedicada de las operaciones que históricamente solo tenían
/// la cobertura dinámica de ZAP/RESTler: 401, rol, propiedad del recurso,
/// aislamiento entre cuentas, identificadores inválidos y entradas malformadas.
/// No modifica contratos ni exige autenticación a operaciones públicas.
/// </summary>
public sealed class SecurityEndpointMatrixTests : IClassFixture<UniHomeApiFactory>
{
    private readonly UniHomeApiFactory _factory;

    public SecurityEndpointMatrixTests(UniHomeApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("POST", "/api/v1/publicaciones/primera/enviar")]
    [InlineData("GET", "/api/v1/expedientes/mi-expediente")]
    [InlineData("POST", "/api/v1/expedientes/mi-expediente/ine")]
    [InlineData("POST", "/api/v1/expedientes/mi-expediente/comprobante")]
    [InlineData("POST", "/api/v1/admin/expedientes/00000000-0000-0000-0000-000000000001/rechazar")]
    [InlineData("DELETE", "/api/v1/favoritos/00000000-0000-0000-0000-000000000001")]
    [InlineData("GET", "/api/v1/conversaciones")]
    [InlineData("PUT", "/api/v1/unidades/00000000-0000-0000-0000-000000000001/mantenimiento")]
    [InlineData("DELETE", "/api/v1/unidades/00000000-0000-0000-0000-000000000001/mi-vinculo")]
    public async Task OperacionAutenticada_SinToken_DebeResponder401(
        string method,
        string path)
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = IsMultipart(path)
                ? CreateMultipart(validPng: true)
                : new StringContent("{}", Encoding.UTF8, "application/json")
        };

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/v1/universidades?buscar=uni")]
    [InlineData("/api/v1/exploracion/lista?universidadId=00000000-0000-0000-0000-000000000001")]
    [InlineData("/api/v1/exploracion/mapa?universidadId=00000000-0000-0000-0000-000000000001")]
    [InlineData("/api/v1/unidades/00000000-0000-0000-0000-000000000001/tarjeta")]
    public async Task OperacionPublica_SinToken_NoDebeExigirAutenticacion(string path)
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync(path);

        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/v1/auth/confirmacion-correo/reenvio", HttpStatusCode.Accepted)]
    [InlineData("/api/v1/auth/recuperacion/solicitud", HttpStatusCode.OK)]
    public async Task ReenvioYRecuperacion_ConCorreoDesconocido_RespondenGenericoSinFiltrarLaCuenta(
        string path,
        HttpStatusCode expectedStatus)
    {
        using var client = _factory.CreateClient();
        var email = AuthTestHelpers.UniqueEmail();

        using var response = await client.PostAsJsonAsync(path, new { correo = email });
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.DoesNotContain(email, body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ConfirmacionRecuperacion_ConTokenInvalido_Responde400SinFiltrarElToken()
    {
        using var client = _factory.CreateClient();
        var token = AuthTestHelpers.InvalidPasswordResetToken();

        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/recuperacion/confirmacion",
            new
            {
                token,
                nuevaContrasena = "ClaveSegura2"
            });
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(token, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Universidades_BusquedaConInyeccionYLongitudExcesiva_NoFallaNiAmpliaLaConsulta()
    {
        using var client = _factory.CreateClient();

        using var injection = await client.GetAsync(
            "/api/v1/universidades?buscar=%27%20%7B%20%24ne%3A%20null%20%7D");
        Assert.Equal(HttpStatusCode.OK, injection.StatusCode);

        var tooLong = new string('a', 101);
        using var oversized = await client.GetAsync(
            $"/api/v1/universidades?buscar={tooLong}");
        Assert.Equal(HttpStatusCode.BadRequest, oversized.StatusCode);
    }

    [Fact]
    public async Task Ficha_SinTokenResponde401_YConTokenSoloExponeUnidadesPublicas()
    {
        var owner = await SeedAccountAsync("ficha.owner@uni.edu");
        var unit = await SeedUnitAsync(owner.Id, PublicationState.Borrador);
        var token = AuthTestHelpers.CreateSessionToken(_factory, owner.Id);

        using var anonymous = _factory.CreateClient();
        using var anonymousResponse = await anonymous.GetAsync(
            $"/api/v1/unidades/{unit.Id}/ficha");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);

        using var client = CreateClient(token);
        using var hidden = await client.GetAsync($"/api/v1/unidades/{unit.Id}/ficha");
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);

        using var malformed = await client.GetAsync("/api/v1/unidades/no-es-guid/ficha");
        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);
    }

    [Fact]
    public async Task RechazarExpediente_ExigePrivilegioAdministrativoRealYNoAceptaClaimNiCamposDelCuerpo()
    {
        var owner = await SeedAccountAsync("reject.owner@uni.edu");
        var unit = await SeedUnitAsync(owner.Id, PublicationState.EnRevision);
        var expediente = await SeedExpedienteAsync(owner.Id, unit);
        var applicantToken = AuthTestHelpers.CreateSessionToken(_factory, owner.Id);
        var fakeAdminToken = AuthTestHelpers.CreateSessionToken(
            _factory,
            owner.Id,
            includeAdminClaim: true);
        var admin = await SeedAdminAsync();
        var adminToken = AuthTestHelpers.CreateSessionToken(
            _factory,
            admin.Id);

        using var applicant = CreateClient(applicantToken);
        using var applicantResponse = await applicant.PostAsJsonAsync(
            $"/api/v1/admin/expedientes/{expediente.Id}/rechazar",
            new
            {
                motivo = "Intento sin privilegio",
                administratorAccountId = UniHomeApiFactory.TestAdminAccountId
            });
        Assert.Equal(HttpStatusCode.Forbidden, applicantResponse.StatusCode);

        using var fakeAdmin = CreateClient(fakeAdminToken);
        using var fakeAdminResponse = await fakeAdmin.PostAsJsonAsync(
            $"/api/v1/admin/expedientes/{expediente.Id}/rechazar",
            new { motivo = "Claim falso" });
        Assert.Equal(HttpStatusCode.Forbidden, fakeAdminResponse.StatusCode);

        using var adminClient = CreateClient(adminToken);
        using var missing = await adminClient.PostAsJsonAsync(
            $"/api/v1/admin/expedientes/{Guid.NewGuid()}/rechazar",
            new { motivo = "No existe" });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Mantenimiento_UnidadAjenaResponde403_YNoCambiaElEstado()
    {
        var owner = await SeedAccountAsync("maint.owner@uni.edu");
        var outsider = await SeedAccountAsync("maint.outsider@uni.edu");
        var unit = await SeedUnitAsync(owner.Id, PublicationState.Aprobada);

        using var client = CreateClient(
            AuthTestHelpers.CreateSessionToken(_factory, outsider.Id));
        using var response = await client.PutAsJsonAsync(
            $"/api/v1/unidades/{unit.Id}/mantenimiento",
            new
            {
                enMantenimiento = true,
                ownerAccountId = outsider.Id
            });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var stored = await _factory.Units.FindByIdAsync(unit.Id);
        Assert.NotNull(stored);
        Assert.Equal(owner.Id, stored!.OwnerAccountId);
        Assert.Equal(UnitAvailability.Disponible, stored.Availability);
    }

    [Fact]
    public async Task Mantenimiento_PropietarioAplicaLosCambiosIgnorandoCamposAjenos()
    {
        var owner = await SeedAccountAsync("maint.owner2@uni.edu");
        var unit = await SeedUnitAsync(owner.Id, PublicationState.Aprobada);

        using var client = CreateClient(
            AuthTestHelpers.CreateSessionToken(_factory, owner.Id));
        using var response = await client.PutAsJsonAsync(
            $"/api/v1/unidades/{unit.Id}/mantenimiento",
            new
            {
                enMantenimiento = true,
                ownerAccountId = Guid.NewGuid(),
                publicationState = "Aprobada"
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = await _factory.Units.FindByIdAsync(unit.Id);
        Assert.NotNull(stored);
        Assert.Equal(owner.Id, stored!.OwnerAccountId);
        Assert.Equal(UnitAvailability.Mantenimiento, stored.Availability);
    }

    [Fact]
    public async Task MiVinculo_OtroInquilinoResponde404_YElVinculoPropioSigueActivo()
    {
        var owner = await SeedAccountAsync("leave.owner@uni.edu");
        var tenant = await SeedAccountAsync("leave.tenant@uni.edu");
        var outsider = await SeedAccountAsync("leave.outsider@uni.edu");
        var unit = await SeedUnitAsync(owner.Id, PublicationState.Aprobada);
        Assert.True(await _factory.OccupancyLinks.TryActivateAsync(
            OccupancyLink.CreateActive(tenant.Id, unit.Id, DateTimeOffset.UtcNow)));

        using var client = CreateClient(
            AuthTestHelpers.CreateSessionToken(_factory, outsider.Id));
        using var response = await client.SendAsync(
            DeleteWithConfirmation($"/api/v1/unidades/{unit.Id}/mi-vinculo"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var link = await _factory.OccupancyLinks.FindAsync(tenant.Id, unit.Id);
        Assert.NotNull(link);
        Assert.Equal(OccupancyStatus.Activo, link!.Status);
    }

    [Fact]
    public async Task MiExpediente_SoloDevuelveElPropioYNoFiltraElFolioAjen()
    {
        var owner = await SeedAccountAsync("exp.owner@uni.edu");
        var outsider = await SeedAccountAsync("exp.outsider@uni.edu");
        var unit = await SeedUnitAsync(owner.Id, PublicationState.EnRevision);
        var expediente = await SeedExpedienteAsync(owner.Id, unit);

        using var client = CreateClient(
            AuthTestHelpers.CreateSessionToken(_factory, outsider.Id));
        using var response = await client.GetAsync("/api/v1/expedientes/mi-expediente");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain(expediente.Folio, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(owner.Email.Value, body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Favoritos_EliminarDeOtraCuentaNoBorraElFavoritoDelPropietario()
    {
        var owner = await SeedAccountAsync("fav.owner@uni.edu");
        var other = await SeedAccountAsync("fav.other@uni.edu");
        var unit = await SeedUnitAsync(owner.Id, PublicationState.Aprobada);

        using var ownerClient = CreateClient(
            AuthTestHelpers.CreateSessionToken(_factory, owner.Id));
        using var add = await ownerClient.PutAsync($"/api/v1/favoritos/{unit.Id}", null);
        Assert.Equal(HttpStatusCode.NoContent, add.StatusCode);
        Assert.True(await _factory.Favorites.ExistsAsync(owner.Id, unit.Id));

        using var otherClient = CreateClient(
            AuthTestHelpers.CreateSessionToken(_factory, other.Id));
        using var remove = await otherClient.DeleteAsync($"/api/v1/favoritos/{unit.Id}");
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
        Assert.True(await _factory.Favorites.ExistsAsync(owner.Id, unit.Id));
        Assert.False(await _factory.Favorites.ExistsAsync(other.Id, unit.Id));
    }

    [Fact]
    public async Task Conversaciones_SoloListaLasDelParticipanteYNoExponeCorreos()
    {
        var ownerA = await SeedAccountAsync("chat.a.owner@uni.edu");
        var requesterB = await SeedAccountAsync("chat.b.requester@uni.edu");
        var ownerC = await SeedAccountAsync("chat.c.owner@uni.edu");
        var requesterD = await SeedAccountAsync("chat.d.requester@uni.edu");
        var unitA = await SeedUnitAsync(ownerA.Id, PublicationState.Aprobada);
        var unitC = await SeedUnitAsync(ownerC.Id, PublicationState.Aprobada);
        var conversationA = Conversation.Start(
            unitA.Id, ownerA.Id, requesterB.Id, DateTimeOffset.UtcNow);
        var conversationC = Conversation.Start(
            unitC.Id, ownerC.Id, requesterD.Id, DateTimeOffset.UtcNow);
        await _factory.Conversations.SaveAsync(conversationA);
        await _factory.Conversations.SaveAsync(conversationC);

        using var client = CreateClient(
            AuthTestHelpers.CreateSessionToken(_factory, ownerA.Id));
        using var response = await client.GetAsync("/api/v1/conversaciones");
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        var items = json.RootElement.EnumerateArray().ToArray();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(items, item =>
            item.GetProperty("conversacionId").GetGuid() == conversationA.Id);
        Assert.DoesNotContain(items, item =>
            item.GetProperty("conversacionId").GetGuid() == conversationC.Id);
        Assert.DoesNotContain(ownerC.Email.Value, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(requesterD.Email.Value, body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EnviarPrimeraPublicacion_SoloActuaSobreLaCuentaDelToken()
    {
        var owner = await SeedAccountAsync("submit.owner@uni.edu");
        var outsider = await SeedAccountAsync("submit.outsider@uni.edu");
        var unit = await SeedUnitAsync(owner.Id, PublicationState.Borrador);

        using var client = CreateClient(
            AuthTestHelpers.CreateSessionToken(_factory, outsider.Id));
        using var response = await client.PostAsync(
            "/api/v1/publicaciones/primera/enviar",
            null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var stored = await _factory.Units.FindByIdAsync(unit.Id);
        Assert.NotNull(stored);
        Assert.Equal(PublicationState.Borrador, stored!.PublicationState);
    }

    [Theory]
    [InlineData("ine")]
    [InlineData("comprobante")]
    public async Task CargaDocumental_SinPublicacionPropiaResponde404SinEjecutarAnalisis(
        string documentType)
    {
        var account = await SeedAccountAsync($"upload.{documentType}@uni.edu");
        var analysisBefore = _factory.DocumentAnalyzer.Calls.Count;

        using var client = CreateClient(
            AuthTestHelpers.CreateSessionToken(_factory, account.Id));
        using var content = CreateMultipart(validPng: true);
        using var response = await client.PostAsync(
            $"/api/v1/expedientes/mi-expediente/{documentType}",
            content);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(analysisBefore, _factory.DocumentAnalyzer.Calls.Count);
    }

    [Theory]
    [InlineData("PUT", "/api/v1/unidades/no-es-guid/mantenimiento", false)]
    [InlineData("DELETE", "/api/v1/unidades/no-es-guid/mi-vinculo", false)]
    [InlineData("DELETE", "/api/v1/favoritos/no-es-guid", false)]
    [InlineData("POST", "/api/v1/admin/expedientes/no-es-guid/rechazar", true)]
    public async Task IdentificadorMalformado_NoProduce500NiAceptaLaRuta(
        string method,
        string path,
        bool admin)
    {
        var account = admin
            ? await SeedAdminAsync()
            : await SeedAccountAsync($"malformed.{Guid.NewGuid():N}@uni.edu");
        using var client = CreateClient(
            AuthTestHelpers.CreateSessionToken(_factory, account.Id));
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };

        using var response = await client.SendAsync(request);

        Assert.True(
            response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest,
            $"Se esperaba 404/400, se obtuvo {(int)response.StatusCode}.");
    }

    private async Task<Account> SeedAccountAsync(string email)
    {
        var account = await AuthTestHelpers.SeedAccountAsync(_factory, email);
        return account;
    }

    private async Task<Account> SeedAdminAsync()
    {
        var existing = await _factory.Accounts.FindByIdAsync(
            UniHomeApiFactory.TestAdminAccountId);

        return existing ?? await AuthTestHelpers.SeedAccountAsync(
            _factory,
            $"security.admin.{Guid.NewGuid():N}@uni.edu",
            id: UniHomeApiFactory.TestAdminAccountId);
    }

    private async Task<Unit> SeedUnitAsync(
        Guid ownerAccountId,
        PublicationState state)
    {
        var now = DateTimeOffset.UtcNow;
        var unit = Unit.Restore(
            Guid.NewGuid(),
            Guid.NewGuid(),
            ownerAccountId,
            Guid.NewGuid(),
            UnitType.Habitacion,
            Occupancy.Individual,
            1,
            3500m,
            14m,
            ForWhom.Mixto,
            BathroomType.Privado,
            FurnitureType.Amueblado,
            ["Cama"],
            null,
            "Zona",
            "Reglas",
            [],
            [new UnitPhoto($"photo-{Guid.NewGuid():N}", "image/png", 10, "hash", 0, true, now)],
            state,
            now,
            UnitAvailability.Disponible);

        await _factory.Units.AddAsync(unit);
        return unit;
    }

    private async Task<Expediente> SeedExpedienteAsync(Guid ownerAccountId, Unit unit)
    {
        var now = DateTimeOffset.UtcNow;
        var expediente = Expediente.Create(
            Guid.NewGuid(),
            $"UH-2026-{Guid.NewGuid():N}"[..20].ToUpperInvariant(),
            ownerAccountId,
            unit.Id,
            unit.PropertyId,
            now);

        var ine = DocumentoVerificacion.Create(
                TipoDocumentoVerificacion.Ine,
                "doc-ine",
                "ine.png",
                "image/png",
                128,
                new string('A', 64),
                1,
                now)
            .WithAnalysis(
                "Ana Pérez López",
                EstadoAnalisisDocumento.Completado,
                EstadoAnalisisDocumento.Completado,
                edicionDetectada: false,
                elaDisponible: true,
                metadatosDisponibles: true,
                editionSignals: [],
                detalleAnalisis: null);
        var proof = DocumentoVerificacion.Create(
                TipoDocumentoVerificacion.Comprobante,
                "doc-proof",
                "comprobante.png",
                "image/png",
                128,
                new string('B', 64),
                1,
                now)
            .WithAnalysis(
                "Ana Pérez López",
                EstadoAnalisisDocumento.Completado,
                EstadoAnalisisDocumento.Completado,
                edicionDetectada: false,
                elaDisponible: true,
                metadatosDisponibles: true,
                editionSignals: [],
                detalleAnalisis: null);

        expediente.AddOrReplaceDocument(ine, now);
        expediente.AddOrReplaceDocument(proof, now);
        await _factory.Verification.AddAsync(expediente);
        return expediente;
    }

    private HttpClient CreateClient(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static bool IsMultipart(string path) =>
        path.Contains("/expedientes/mi-expediente/", StringComparison.Ordinal);

    private static MultipartFormDataContent CreateMultipart(bool validPng)
    {
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(validPng ? CreatePng() : [1, 2, 3]);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        content.Add(file, "archivo", "documento.png");
        return content;
    }

    private static byte[] CreatePng()
    {
        using var bitmap = new SKBitmap(2, 2);
        bitmap.Erase(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static HttpRequestMessage DeleteWithConfirmation(string path) =>
        new(HttpMethod.Delete, path)
        {
            Content = JsonContent.Create(new { confirmacion = true })
        };
}
