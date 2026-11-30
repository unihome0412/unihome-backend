using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using UniHome.Application.Universities.Abstractions;
using UniHome.Domain.Accounts;
using UniHome.Domain.OccupancyLinks;
using UniHome.Domain.Properties;
using UniHome.Domain.Units;
using UniHome.Domain.Universities;
using UniHome.IntegrationTests.TestSupport;

namespace UniHome.IntegrationTests;

/// <summary>
/// Bloque 4 (auditoría): suspender o eliminar una cuenta debe sacar sus
/// unidades del contenido público de inmediato (no esperar el TTL del output
/// cache) y vencer las invitaciones vigentes de sus unidades; reactivar debe
/// restaurar la visibilidad pero nunca revivir una invitación ya vencida.
/// </summary>
public sealed class AccountStatusCascadeEndpointTests : IClassFixture<ShortOutputCacheApiFactory>
{
    private readonly ShortOutputCacheApiFactory _factory;
    private readonly HttpClient _client;

    public AccountStatusCascadeEndpointTests(ShortOutputCacheApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Suspender_OcultaDeInmediatoYRechazaUnirse_Reactivar_Restaura_SinRevivirElCodigo()
    {
        var owner = await AuthTestHelpers.SeedAccountAsync(_factory, AuthTestHelpers.UniqueEmail());
        var tenant = await AuthTestHelpers.SeedAccountAsync(_factory, AuthTestHelpers.UniqueEmail());
        var universityId = await SeedUniversityAsync();
        var unit = await SeedUnitAsync(owner.Id, universityId);
        var invitation = UnitInvitation.Create(unit.Id, "SUSP1234", DateTimeOffset.UtcNow);
        await _factory.UnitInvitations.AddAsync(invitation);

        using var beforeMap = await _client.GetAsync(
            $"/api/v1/exploracion/mapa?universidadId={universityId}");
        Assert.Contains(unit.Id.ToString(), await beforeMap.Content.ReadAsStringAsync());

        await AuthenticateAsAdminAsync();
        using var suspend = await _client.PutAsJsonAsync(
            $"/api/v1/admin/cuentas/{owner.Id}/estado",
            new { suspendida = true });
        Assert.Equal(HttpStatusCode.OK, suspend.StatusCode);

        // Sin esperar el TTL: si el cache no se invalidara, esta respuesta
        // seguiria mostrando la unidad (igual que en OutputCacheEndpointTests).
        using var afterSuspend = await _client.GetAsync(
            $"/api/v1/exploracion/mapa?universidadId={universityId}");
        Assert.DoesNotContain(unit.Id.ToString(), await afterSuspend.Content.ReadAsStringAsync());

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await LoginAsync(tenant));
        using var joinAfterSuspend = await _client.PostAsJsonAsync(
            "/api/v1/unidades/unirse", new { codigo = "SUSP1234" });
        Assert.Equal(HttpStatusCode.Gone, joinAfterSuspend.StatusCode);

        await AuthenticateAsAdminAsync();
        using var reactivate = await _client.PutAsJsonAsync(
            $"/api/v1/admin/cuentas/{owner.Id}/estado",
            new { suspendida = false });
        Assert.Equal(HttpStatusCode.OK, reactivate.StatusCode);

        using var afterReactivate = await _client.GetAsync(
            $"/api/v1/exploracion/mapa?universidadId={universityId}");
        Assert.Contains(unit.Id.ToString(), await afterReactivate.Content.ReadAsStringAsync());

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await LoginAsync(tenant));
        using var joinAfterReactivate = await _client.PostAsJsonAsync(
            "/api/v1/unidades/unirse", new { codigo = "SUSP1234" });
        Assert.Equal(HttpStatusCode.Gone, joinAfterReactivate.StatusCode);
    }

    private async Task AuthenticateAsAdminAsync()
    {
        var existing = await _factory.Accounts.FindByIdAsync(UniHomeApiFactory.TestAdminAccountId);
        var admin = existing ?? await AuthTestHelpers.SeedAccountAsync(
            _factory,
            "admin.cascada@uni.edu",
            id: UniHomeApiFactory.TestAdminAccountId);

        using var login = await AuthTestHelpers.LoginAsync(_client, admin.Email.Value);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
    }

    private async Task<string> LoginAsync(Account account)
    {
        using var login = await AuthTestHelpers.LoginAsync(_client, account.Email.Value);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        return tokens.AccessToken;
    }

    private async Task<Guid> SeedUniversityAsync()
    {
        var university = University.Restore(
            Guid.NewGuid(), $"Universidad {Guid.NewGuid():N}", true, DateTimeOffset.UtcNow);
        await _factory.Universities.AddAsync(university);
        _factory.Universities.SetLocation(university.Id, new GeoCoordinate(19.0, -99.0));
        return university.Id;
    }

    private async Task<Unit> SeedUnitAsync(Guid ownerId, Guid universityId)
    {
        var property = Property.Create(
            ownerId,
            $"Casa {Guid.NewGuid():N}",
            $"Calle {Guid.NewGuid():N}",
            "Centro",
            PropertyType.Casa,
            universityId,
            19.0045,
            -99.0,
            null,
            null,
            DateTimeOffset.UtcNow);
        await _factory.Properties.AddAsync(property);

        var unit = Unit.Restore(
            Guid.NewGuid(),
            property.Id,
            ownerId,
            universityId,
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
            [new UnitPhoto("foto-1", "image/png", 10, "hash-1", 0, true, DateTimeOffset.UtcNow)],
            PublicationState.Aprobada,
            DateTimeOffset.UtcNow,
            UnitAvailability.Disponible);
        await _factory.Units.AddAsync(unit);
        return unit;
    }
}
