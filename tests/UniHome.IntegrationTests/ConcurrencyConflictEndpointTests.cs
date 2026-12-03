using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using UniHome.Api.Contracts.Auth;
using UniHome.Domain.Accounts;
using UniHome.Domain.Universities;

namespace UniHome.IntegrationTests;

/// <summary>
/// Ejerce las ramas 409 introducidas por la concurrencia optimista de cuentas.
/// El repositorio envuelto fuerza un conflicto en la siguiente escritura, sin
/// depender de una carrera real entre dos peticiones HTTP.
/// </summary>
public sealed class ConcurrencyConflictEndpointTests
    : IClassFixture<ConflictOnUpdateApiFactory>
{
    private readonly ConflictOnUpdateApiFactory _factory;
    private readonly HttpClient _client;

    public ConcurrencyConflictEndpointTests(ConflictOnUpdateApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task CambiarMiUniversidad_ConflictoDeVersion_DebeResponder409()
    {
        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(_factory, email);
        await AuthenticateAsync(email);

        var university = University.Restore(
            Guid.NewGuid(),
            $"Universidad {Guid.NewGuid():N}",
            true,
            DateTimeOffset.UtcNow);
        await _factory.Universities.AddAsync(university);

        _factory.AccountsWithConflict.FailNextUpdate();

        using var response = await _client.PutAsJsonAsync(
            "/api/v1/perfil/mi-universidad",
            new { universidadId = university.Id });

        await AssertConflictAsync(response);
    }

    [Fact]
    public async Task ActualizarMiPerfil_ConflictoDeVersion_DebeResponder409()
    {
        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(_factory, email);
        await AuthenticateAsync(email);

        _factory.AccountsWithConflict.FailNextUpdate();

        using var response = await _client.PatchAsJsonAsync(
            "/api/v1/perfil/mi-perfil",
            new { nombreCompleto = "Ana María López" });

        await AssertConflictAsync(response);
    }

    [Fact]
    public async Task EditarCuenta_ConflictoDeVersion_DebeResponder409()
    {
        await AuthenticateAsAdminAsync();
        var target = await AuthTestHelpers.SeedAccountAsync(
            _factory,
            AuthTestHelpers.UniqueEmail());

        _factory.AccountsWithConflict.FailNextUpdate();

        using var response = await _client.PutAsJsonAsync(
            $"/api/v1/admin/cuentas/{target.Id}",
            new
            {
                nombreCompleto = "Nombre Actualizado",
                correo = $"editado.{Guid.NewGuid():N}@uni.edu"
            });

        await AssertConflictAsync(response);
    }

    [Fact]
    public async Task SuspenderCuenta_ConflictoDeVersion_DebeResponder409()
    {
        await AuthenticateAsAdminAsync();
        var target = await AuthTestHelpers.SeedAccountAsync(
            _factory,
            AuthTestHelpers.UniqueEmail());

        _factory.AccountsWithConflict.FailNextUpdate();

        using var response = await _client.PutAsJsonAsync(
            $"/api/v1/admin/cuentas/{target.Id}/estado",
            new { suspendida = true });

        await AssertConflictAsync(response);
    }

    [Fact]
    public async Task ReactivarCuenta_ConflictoDeVersion_DebeResponder409()
    {
        await AuthenticateAsAdminAsync();
        var target = await AuthTestHelpers.SeedAccountAsync(
            _factory,
            AuthTestHelpers.UniqueEmail(),
            status: AccountStatus.Suspended);

        _factory.AccountsWithConflict.FailNextUpdate();

        using var response = await _client.PutAsJsonAsync(
            $"/api/v1/admin/cuentas/{target.Id}/estado",
            new { suspendida = false });

        await AssertConflictAsync(response);
    }

    [Fact]
    public async Task EliminarCuenta_ConflictoDeVersion_DebeResponder409()
    {
        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(_factory, email);
        var tokens = await LoginAsync(email);

        _factory.AccountsWithConflict.FailNextUpdate();

        using var request = new HttpRequestMessage(
            HttpMethod.Delete,
            "/api/v1/cuentas/mi-cuenta")
        {
            Content = JsonContent.Create(new
            {
                contrasena = AuthTestHelpers.Password,
                confirmacionPerdidaInformacion = true
            })
        };
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        using var response = await _client.SendAsync(request);

        await AssertConflictAsync(response);
    }

    [Fact]
    public async Task ConfirmarCorreo_ConflictoDeVersion_DebeResponder409SinFiltrarDetalles()
    {
        var email = AuthTestHelpers.UniqueEmail();

        using var registration = await _client.PostAsJsonAsync(
            "/api/v1/auth/registro",
            new
            {
                nombreCompleto = "Ana López",
                correo = email,
                fechaNacimiento = "2004-05-10",
                genero = "Mujer",
                contrasena = AuthTestHelpers.Password,
                confirmarContrasena = AuthTestHelpers.Password,
                aceptoAvisoPrivacidad = true,
                versionAvisoPrivacidad = "2026-01"
            });
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);

        var code = _factory.EmailSender.Messages
            .Last(message => message.Email == email)
            .Code;

        _factory.AccountsWithConflict.FailNextUpdate();

        using var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/confirmacion-correo",
            new { correo = email, codigo = code });

        await AssertConflictAsync(response);
        Assert.DoesNotContain(email, await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    private async Task AuthenticateAsync(string email)
    {
        var tokens = await LoginAsync(email);
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
    }

    private async Task AuthenticateAsAdminAsync()
    {
        var admin = await _factory.Accounts.FindByIdAsync(
            UniHomeApiFactory.TestAdminAccountId);

        admin ??= await AuthTestHelpers.SeedAccountAsync(
            _factory,
            "admin.conflicto@uni.edu",
            id: UniHomeApiFactory.TestAdminAccountId);

        var tokens = await LoginAsync(admin.Email.Value);
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
    }

    private async Task<LoginResponse> LoginAsync(string email)
    {
        using var login = await AuthTestHelpers.LoginAsync(_client, email);
        return await AuthTestHelpers.ReadTokensAsync(login);
    }

    private static async Task AssertConflictAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
        Assert.Equal(
            409,
            document.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(
            document.RootElement.GetProperty("detail").GetString()));
    }
}
