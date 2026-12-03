using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using UniHome.Domain.Universities;

namespace UniHome.IntegrationTests;

public sealed class ProfileEndpointTests : IClassFixture<UniHomeApiFactory>
{
    private readonly UniHomeApiFactory _factory;
    private readonly HttpClient _client;

    public ProfileEndpointTests(UniHomeApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task MiPerfil_ConSesionValida_DebeDevolverDatosYNoCamposInternos()
    {
        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(_factory, email);
        using var login = await AuthTestHelpers.LoginAsync(_client, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        using var response = await _client.GetAsync("/api/v1/perfil/mi-perfil");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.Equal("Ana López", root.GetProperty("nombreCompleto").GetString());
        Assert.Equal(email, root.GetProperty("correo").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("telefono").ValueKind);
        Assert.Equal("2004-05-10", root.GetProperty("fechaNacimiento").GetString());
        Assert.Equal("Mujer", root.GetProperty("genero").GetString());
        Assert.Equal("UsuarioUniHome", root.GetProperty("etiquetaCuenta").GetString());
        Assert.False(root.GetProperty("vinculadoAUnidad").GetBoolean());
        Assert.True(root.GetProperty("puedePublicar").GetBoolean());
        Assert.Equal(
            JsonValueKind.Null,
            root.GetProperty("estadoPrimeraPublicacion").ValueKind);
        Assert.True(root.TryGetProperty("universidadActual", out var university));
        Assert.Equal(JsonValueKind.Null, university.ValueKind);

        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("hashContrasena", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("passwordHash", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("admin", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MiPerfil_DosCuentas_DebeAislarLosDatosDelTitular()
    {
        var firstEmail = AuthTestHelpers.UniqueEmail();
        var secondEmail = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(_factory, firstEmail);
        await AuthTestHelpers.SeedAccountAsync(_factory, secondEmail);

        using var firstLogin = await AuthTestHelpers.LoginAsync(_client, firstEmail);
        var firstTokens = await AuthTestHelpers.ReadTokensAsync(firstLogin);
        using var secondLogin = await AuthTestHelpers.LoginAsync(_client, secondEmail);
        var secondTokens = await AuthTestHelpers.ReadTokensAsync(secondLogin);

        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", firstTokens.AccessToken);
        using var firstProfile = await _client.GetAsync("/api/v1/perfil/mi-perfil");
        using var firstDocument = JsonDocument.Parse(
            await firstProfile.Content.ReadAsStringAsync());

        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", secondTokens.AccessToken);
        using var secondProfile = await _client.GetAsync("/api/v1/perfil/mi-perfil");
        using var secondDocument = JsonDocument.Parse(
            await secondProfile.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, firstProfile.StatusCode);
        Assert.Equal(HttpStatusCode.OK, secondProfile.StatusCode);
        Assert.Equal(firstEmail, firstDocument.RootElement.GetProperty("correo").GetString());
        Assert.Equal(secondEmail, secondDocument.RootElement.GetProperty("correo").GetString());
        Assert.NotEqual(
            firstDocument.RootElement.GetProperty("correo").GetString(),
            secondDocument.RootElement.GetProperty("correo").GetString());
    }

    [Fact]
    public async Task MiPerfil_SinToken_DebeResponder401()
    {
        using var response = await _client.GetAsync("/api/v1/perfil/mi-perfil");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task MiPerfil_Autenticado_DevuelveCacheControlNoStore()
    {
        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(_factory, email);
        using var login = await AuthTestHelpers.LoginAsync(_client, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        using var response = await _client.GetAsync("/api/v1/perfil/mi-perfil");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(
            "no-store",
            response.Headers.CacheControl?.ToString() ?? string.Empty,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RespuestaPublica_NoRecibeNoStoreDelPerfil()
    {
        _client.DefaultRequestHeaders.Authorization = null;

        using var response = await _client.GetAsync("/api/v1/universidades?buscar=uni");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(
            "no-store",
            response.Headers.CacheControl?.ToString() ?? string.Empty,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MiPerfil_MenorDeEdad_NoPuedePublicar()
    {
        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(
            _factory,
            email,
            birthDate: new DateOnly(2010, 1, 1));
        using var login = await AuthTestHelpers.LoginAsync(_client, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        using var response = await _client.GetAsync("/api/v1/perfil/mi-perfil");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(document.RootElement.GetProperty("puedePublicar").GetBoolean());
    }

    [Fact]
    public async Task ActualizarMiPerfil_SinSesion_DebeResponder401()
    {
        using var response = await _client.PatchAsJsonAsync(
            "/api/v1/perfil/mi-perfil",
            new { nombreCompleto = "Ana María López" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ActualizarMiPerfil_DebeModificarSoloNombreYTelefono()
    {
        var email = AuthTestHelpers.UniqueEmail();
        var account = await AuthTestHelpers.SeedAccountAsync(_factory, email);
        var originalPasswordHash = account.PasswordHash;
        using var login = await AuthTestHelpers.LoginAsync(_client, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        using var response = await _client.PatchAsJsonAsync(
            "/api/v1/perfil/mi-perfil",
            new
            {
                nombreCompleto = "Ana María López",
                telefono = "+525512345678",
                correo = $"intruso.{Guid.NewGuid():N}@uni.edu",
                fechaNacimiento = "1990-01-01",
                genero = "Hombre",
                contrasena = "OtraClave1",
                universidadId = Guid.NewGuid()
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.Equal("Ana María López", root.GetProperty("nombreCompleto").GetString());
        Assert.Equal("+525512345678", root.GetProperty("telefono").GetString());
        Assert.Equal(email, root.GetProperty("correo").GetString());
        Assert.Equal("2004-05-10", root.GetProperty("fechaNacimiento").GetString());
        Assert.Equal("Mujer", root.GetProperty("genero").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("universidadActual").ValueKind);

        var stored = await _factory.Accounts.FindByIdAsync(account.Id);
        Assert.NotNull(stored);
        Assert.Equal("Ana María López", stored.FullName);
        Assert.Equal("+525512345678", stored.Phone?.Value);
        Assert.Equal(email, stored.Email.Value);
        Assert.Equal(originalPasswordHash, stored.PasswordHash);
        Assert.Equal(new DateOnly(2004, 5, 10), stored.BirthDate);
        Assert.Null(stored.CurrentUniversityId);
    }

    [Fact]
    public async Task ActualizarMiPerfil_SoloNombre_DebeConservarElTelefono()
    {
        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(_factory, email);
        using var login = await AuthTestHelpers.LoginAsync(_client, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        using var phoneResponse = await _client.PatchAsJsonAsync(
            "/api/v1/perfil/mi-perfil",
            new { telefono = "+525512345678" });
        Assert.Equal(HttpStatusCode.OK, phoneResponse.StatusCode);

        using var response = await _client.PatchAsJsonAsync(
            "/api/v1/perfil/mi-perfil",
            new { nombreCompleto = "Ana María López" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Ana María López", document.RootElement.GetProperty("nombreCompleto").GetString());
        Assert.Equal("+525512345678", document.RootElement.GetProperty("telefono").GetString());
    }

    [Fact]
    public async Task ActualizarMiPerfil_TelefonoNulo_DebeEliminarlo()
    {
        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(_factory, email);
        using var login = await AuthTestHelpers.LoginAsync(_client, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        using var phoneResponse = await _client.PatchAsJsonAsync(
            "/api/v1/perfil/mi-perfil",
            new { telefono = "+525512345678" });
        Assert.Equal(HttpStatusCode.OK, phoneResponse.StatusCode);

        using var response = await _client.PatchAsJsonAsync(
            "/api/v1/perfil/mi-perfil",
            new { telefono = (string?)null });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("telefono").ValueKind);

        using var profile = await _client.GetAsync("/api/v1/perfil/mi-perfil");
        using var profileDocument = JsonDocument.Parse(await profile.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, profileDocument.RootElement.GetProperty("telefono").ValueKind);
    }

    [Fact]
    public async Task ActualizarMiPerfil_SinCampos_DebeResponder400()
    {
        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(_factory, email);
        using var login = await AuthTestHelpers.LoginAsync(_client, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        using var response = await _client.PatchAsJsonAsync(
            "/api/v1/perfil/mi-perfil",
            new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ActualizarMiPerfil_NombreNulo_DebeResponder400YConservarElNombre()
    {
        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(_factory, email);
        using var login = await AuthTestHelpers.LoginAsync(_client, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        using var response = await _client.PatchAsJsonAsync(
            "/api/v1/perfil/mi-perfil",
            new { nombreCompleto = (string?)null });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var profile = await _client.GetAsync("/api/v1/perfil/mi-perfil");
        using var document = JsonDocument.Parse(await profile.Content.ReadAsStringAsync());
        Assert.Equal("Ana López", document.RootElement.GetProperty("nombreCompleto").GetString());
    }

    [Theory]
    [InlineData("5512345678")]
    [InlineData("+52 55 1234 5678")]
    [InlineData("+0123456789")]
    public async Task ActualizarMiPerfil_TelefonoInvalido_DebeResponder400(string phone)
    {
        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(_factory, email);
        using var login = await AuthTestHelpers.LoginAsync(_client, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        using var response = await _client.PatchAsJsonAsync(
            "/api/v1/perfil/mi-perfil",
            new { telefono = phone });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ActualizarMiPerfil_IgnoraIdentificadorDeOtraCuentaDelCuerpo()
    {
        var callerEmail = AuthTestHelpers.UniqueEmail();
        var targetEmail = AuthTestHelpers.UniqueEmail();
        var caller = await AuthTestHelpers.SeedAccountAsync(_factory, callerEmail);
        var target = await AuthTestHelpers.SeedAccountAsync(_factory, targetEmail);
        using var login = await AuthTestHelpers.LoginAsync(_client, callerEmail);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        using var response = await _client.PatchAsJsonAsync(
            "/api/v1/perfil/mi-perfil",
            new
            {
                cuentaId = target.Id,
                nombreCompleto = "Nombre Del Titular",
                telefono = "+525512345678"
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Nombre Del Titular", caller.FullName);
        Assert.Equal("+525512345678", caller.Phone?.Value);
        Assert.Equal("Ana López", target.FullName);
        Assert.Null(target.Phone);
        Assert.Equal(targetEmail, target.Email.Value);
    }

    [Fact]
    public async Task ActualizarMiPerfil_CuerpoDemasiadoGrande_DebeResponder413()
    {
        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(_factory, email);
        using var login = await AuthTestHelpers.LoginAsync(_client, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        using var response = await _client.PatchAsJsonAsync(
            "/api/v1/perfil/mi-perfil",
            new { nombreCompleto = new string('a', 9 * 1024) });

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task CambiarMiUniversidad_ConUniversidadActiva_DebeFijarlaYReflejarseEnElPerfil()
    {
        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(_factory, email);
        using var login = await AuthTestHelpers.LoginAsync(_client, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        var university = University.Restore(
            Guid.NewGuid(), $"Universidad {Guid.NewGuid():N}", true, DateTimeOffset.UtcNow);
        await _factory.Universities.AddAsync(university);

        using var response = await _client.PutAsJsonAsync(
            "/api/v1/perfil/mi-universidad",
            new { universidadId = university.Id });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var universidadActual = document.RootElement.GetProperty("universidadActual");
        Assert.Equal(university.Id, universidadActual.GetProperty("id").GetGuid());

        using var profile = await _client.GetAsync("/api/v1/perfil/mi-perfil");
        using var profileDocument = JsonDocument.Parse(await profile.Content.ReadAsStringAsync());
        Assert.Equal(
            university.Id,
            profileDocument.RootElement.GetProperty("universidadActual").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task CambiarMiUniversidad_ConUniversidadInexistente_DebeResponder400()
    {
        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(_factory, email);
        using var login = await AuthTestHelpers.LoginAsync(_client, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        using var response = await _client.PutAsJsonAsync(
            "/api/v1/perfil/mi-universidad",
            new { universidadId = Guid.NewGuid() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CambiarMiUniversidad_ConUniversidadInactiva_DebeResponder400()
    {
        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(_factory, email);
        using var login = await AuthTestHelpers.LoginAsync(_client, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        var university = University.Restore(
            Guid.NewGuid(), $"Universidad {Guid.NewGuid():N}", false, DateTimeOffset.UtcNow);
        await _factory.Universities.AddAsync(university);

        using var response = await _client.PutAsJsonAsync(
            "/api/v1/perfil/mi-universidad",
            new { universidadId = university.Id });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CambiarMiUniversidad_SinSesion_DebeResponder401()
    {
        using var response = await _client.PutAsJsonAsync(
            "/api/v1/perfil/mi-universidad",
            new { universidadId = Guid.NewGuid() });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
