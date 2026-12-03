using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using UniHome.Application.Ai.Abstractions;
using UniHome.Application.Universities.Abstractions;
using UniHome.Domain.Properties;
using UniHome.Domain.Units;
using UniHome.Domain.Universities;

namespace UniHome.IntegrationTests;

public sealed class AiAssistantEndpointTests
{
    private sealed class StubAiClient : IGenerativeAiClient
    {
        public bool IsConfigured { get; set; } = true;

        public Guid? TargetUniversityId { get; set; }

        public Task<AiSearchInterpretation?> InterpretSearchAsync(
            AiSearchPromptContext context,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<AiSearchInterpretation?>(new AiSearchInterpretation(
                TargetUniversityId ?? context.DefaultUniversityId,
                MaxDistanceKm: 2m,
                MaxPriceMxn: 4000m,
                SoloIndividual: true,
                ForWhom: ForWhom.SoloMujeres,
                SummaryNote: "Búsqueda para mujeres hasta $4,000"));

        public Task<ListingDraftSuggestion?> GenerateListingDraftAsync(
            ListingDraftPromptContext context,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<ListingDraftSuggestion?>(new ListingDraftSuggestion(
                $"Zona tranquila en {context.Colonia ?? "el área"} cerca de {context.UniversityName ?? "la universidad"}.",
                "- Mantener orden y silencio nocturno.\n- Avisar visitas con anticipación."));
    }

    private sealed class AiConfiguredApiFactory : UniHomeApiFactory
    {
        public StubAiClient AiClient { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IGenerativeAiClient>();
                services.AddSingleton<IGenerativeAiClient>(AiClient);
            });
        }
    }

    [Fact]
    public async Task BusquedaIa_Invitado_DevuelveFiltrosYUnidadesRealesDeLaBase()
    {
        using var factory = new AiConfiguredApiFactory();
        using var client = factory.CreateClient();

        var owner = await AuthTestHelpers.SeedAccountAsync(factory, AuthTestHelpers.UniqueEmail());
        var university = University.Restore(
            Guid.NewGuid(), $"Uni IA {Guid.NewGuid():N}", true, DateTimeOffset.UtcNow);
        await factory.Universities.AddAsync(university);
        factory.Universities.SetLocation(university.Id, new GeoCoordinate(19.33, -99.18));
        factory.AiClient.TargetUniversityId = university.Id;

        var property = Property.Create(
            owner.Id,
            "Casa IA",
            "Calle 1",
            "Copilco",
            PropertyType.Casa,
            university.Id,
            19.331,
            -99.18,
            null,
            null,
            DateTimeOffset.UtcNow);
        await factory.Properties.AddAsync(property);

        var matchingUnit = Unit.Restore(
            Guid.NewGuid(),
            property.Id,
            owner.Id,
            university.Id,
            UnitType.Habitacion,
            Occupancy.Individual,
            1,
            3500m,
            14m,
            ForWhom.SoloMujeres,
            BathroomType.Privado,
            FurnitureType.Amueblado,
            ["Cama"],
            null,
            "Cerca",
            "Sin ruido",
            [],
            [new UnitPhoto("foto-ia", "image/png", 10, "hash-ia", 0, true, DateTimeOffset.UtcNow)],
            PublicationState.Aprobada,
            DateTimeOffset.UtcNow,
            UnitAvailability.Disponible);
        await factory.Units.AddAsync(matchingUnit);

        using var response = await client.PostAsJsonAsync(
            "/api/v1/exploracion/busqueda-ia",
            new { consulta = "cuarto privado para mujeres hasta 4000", universidadId = university.Id });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        Assert.Equal(1, root.GetProperty("total").GetInt32());
        Assert.Equal(matchingUnit.Id, root.GetProperty("resultados")[0].GetProperty("id").GetGuid());
        Assert.Equal("SoloMujeres", root.GetProperty("filtrosAplicados").GetProperty("paraQuien").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("resumen").GetString()));
    }

    [Fact]
    public async Task RedaccionEspacio_SinSesionResponde401_YConSesionDevuelveBorrador()
    {
        using var factory = new AiConfiguredApiFactory();
        using var client = factory.CreateClient();

        using var unauthorized = await client.PostAsJsonAsync(
            "/api/v1/asistente/redaccion-espacio",
            new { tipoPropiedad = "Casa", colonia = "Copilco" });
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(factory, email);
        using var login = await AuthTestHelpers.LoginAsync(client, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        using var ok = await client.PostAsJsonAsync(
            "/api/v1/asistente/redaccion-espacio",
            new
            {
                tipoPropiedad = "Casa",
                colonia = "Copilco",
                notasZona = "Cerca de transporte",
                notasReglas = "Sin fiestas"
            });

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        using var doc = JsonDocument.Parse(await ok.Content.ReadAsStringAsync());
        Assert.Contains("Copilco", doc.RootElement.GetProperty("informacionZona").GetString(), StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("reglasConvivencia").GetString()));
    }

    [Fact]
    public async Task EndpointsIa_SinApiKeyConfigurada_Responden503SinFiltrarSecretos()
    {
        using var factory = new UniHomeApiFactory();
        using var client = factory.CreateClient();

        using var searchResp = await client.PostAsJsonAsync(
            "/api/v1/exploracion/busqueda-ia",
            new { consulta = "cuarto cerca de la universidad" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, searchResp.StatusCode);

        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(factory, email);
        using var login = await AuthTestHelpers.LoginAsync(client, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        using var draftResp = await client.PostAsJsonAsync(
            "/api/v1/asistente/redaccion-espacio",
            new { tipoPropiedad = "Casa", colonia = "Centro" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, draftResp.StatusCode);
    }

    [Fact]
    public async Task EndpointsIa_ConDatosInvalidosYRateLimit_Responden400Y429()
    {
        using var factory = new AiConfiguredApiFactory();
        using var client = factory.CreateClient();

        var email = AuthTestHelpers.UniqueEmail();
        await AuthTestHelpers.SeedAccountAsync(factory, email);
        var university = University.Restore(
            Guid.NewGuid(), $"Uni RL {Guid.NewGuid():N}", true, DateTimeOffset.UtcNow);
        await factory.Universities.AddAsync(university);
        factory.AiClient.TargetUniversityId = university.Id;

        using var login = await AuthTestHelpers.LoginAsync(client, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        using var badSearch = await client.PostAsJsonAsync(
            "/api/v1/exploracion/busqueda-ia",
            new { consulta = "a" });
        Assert.Equal(HttpStatusCode.BadRequest, badSearch.StatusCode);

        using var badDraft = await client.PostAsJsonAsync(
            "/api/v1/asistente/redaccion-espacio",
            new { tipoPropiedad = "Casa", colonia = new string('x', 200) });
        Assert.Equal(HttpStatusCode.BadRequest, badDraft.StatusCode);

        for (var i = 0; i < 10; i++)
        {
            using var okSearch = await client.PostAsJsonAsync(
                "/api/v1/exploracion/busqueda-ia",
                new { consulta = "cuarto cerca de la universidad", universidadId = university.Id });
            Assert.Equal(HttpStatusCode.OK, okSearch.StatusCode);

            using var okDraft = await client.PostAsJsonAsync(
                "/api/v1/asistente/redaccion-espacio",
                new { tipoPropiedad = "Casa", colonia = "Centro" });
            Assert.Equal(HttpStatusCode.OK, okDraft.StatusCode);
        }

        using var limitedSearch = await client.PostAsJsonAsync(
            "/api/v1/exploracion/busqueda-ia",
            new { consulta = "cuarto cerca de la universidad", universidadId = university.Id });
        Assert.Equal(HttpStatusCode.TooManyRequests, limitedSearch.StatusCode);

        using var limitedDraft = await client.PostAsJsonAsync(
            "/api/v1/asistente/redaccion-espacio",
            new { tipoPropiedad = "Casa", colonia = "Centro" });
        Assert.Equal(HttpStatusCode.TooManyRequests, limitedDraft.StatusCode);
    }
}
