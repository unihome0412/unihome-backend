using UniHome.Application.Ai;
using UniHome.Application.Ai.Abstractions;
using UniHome.Application.Exploration;
using UniHome.Domain.Properties;
using UniHome.Domain.Units;
using UniHome.Infrastructure.Redis;
using UniHome.UnitTests.TestSupport;

namespace UniHome.UnitTests.Application;

public sealed class AiAssistantServicesTests
{
    private sealed class FakeAiClient : IGenerativeAiClient
    {
        public bool IsConfigured { get; set; } = true;

        public AiSearchInterpretation? NextSearch { get; set; }

        public ListingDraftSuggestion? NextDraft { get; set; }

        public Task<AiSearchInterpretation?> InterpretSearchAsync(
            AiSearchPromptContext context,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(NextSearch);

        public Task<ListingDraftSuggestion?> GenerateListingDraftAsync(
            ListingDraftPromptContext context,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(NextDraft);
    }

    [Fact]
    public async Task SearchAssistant_ConConsultaValida_FiltraUnidadesRealesYResumeSinInventar()
    {
        var ownerId = Guid.NewGuid();
        var properties = new FakePropertyRepository();
        var units = new FakeUnitRepository();
        var universities = ExplorationTestData.UniversityRepository();
        var favorites = new FakeUnitFavoriteRepository();
        var storage = new FakeUnitPhotoStorage();
        var accounts = new InMemoryAccountRepository();
        await accounts.AddAsync(ExplorationTestData.CreateActiveOwnerAccount(ownerId));

        var property = ExplorationTestData.CreateProperty(ownerId, "Casa IA", 19.004, -99.0);
        properties.Items.Add(property);
        var cheap = ExplorationTestData.CreateUnit(ownerId, property.Id, 3200, forWhom: ForWhom.SoloMujeres);
        var expensive = ExplorationTestData.CreateUnit(ownerId, property.Id, 7500, forWhom: ForWhom.Mixto);
        units.Items.AddRange([cheap, expensive]);

        var explore = new ExploreUnitsService(
            universities,
            units,
            properties,
            favorites,
            new UnitPhotoUrlResolver(storage),
            new FakeVerificationRepository(),
            accounts);

        var ai = new FakeAiClient
        {
            NextSearch = new AiSearchInterpretation(
                ExplorationTestData.UniversityId,
                MaxDistanceKm: 2m,
                MaxPriceMxn: 4000m,
                SoloIndividual: true,
                ForWhom: ForWhom.SoloMujeres,
                SummaryNote: "Cuarto individual para mujeres hasta $4,000")
        };

        var service = new SearchAssistantService(
            ai,
            universities,
            explore,
            new InMemoryDistributedRateLimiter(new FixedClock(ExplorationTestData.Now)));

        var result = await service.SearchAsync(new AiSearchCommand(
            "cuarto privado solo mujeres maximo 4000",
            ExplorationTestData.UniversityId,
            Page: 1,
            PageSize: 10,
            AccountId: null,
            RateLimitPartitionKey: "ip:test"));

        Assert.Equal(AiAssistantStatus.Success, result.Status);
        Assert.NotNull(result.Value);
        Assert.Single(result.Value.Resultados);
        Assert.Equal(cheap.Id, result.Value.Resultados[0].Id);
        Assert.Contains("3,200", result.Value.Resumen, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SearchAssistant_SinProveedorConfigurado_DevuelveProviderUnavailable()
    {
        var universities = ExplorationTestData.UniversityRepository();
        var explore = new ExploreUnitsService(
            universities,
            new FakeUnitRepository(),
            new FakePropertyRepository(),
            new FakeUnitFavoriteRepository(),
            new UnitPhotoUrlResolver(new FakeUnitPhotoStorage()),
            new FakeVerificationRepository(),
            new InMemoryAccountRepository());

        var service = new SearchAssistantService(
            new FakeAiClient { IsConfigured = false },
            universities,
            explore,
            new InMemoryDistributedRateLimiter(new FixedClock(ExplorationTestData.Now)));

        var result = await service.SearchAsync(new AiSearchCommand(
            "cuarto barato cerca",
            ExplorationTestData.UniversityId,
            1,
            10,
            null,
            "ip:test"));

        Assert.Equal(AiAssistantStatus.ProviderUnavailable, result.Status);
    }

    [Fact]
    public async Task ListingDraftAssistant_ConNotasValidadas_DevuelvePropuestaDeZonaYReglas()
    {
        var universities = ExplorationTestData.UniversityRepository();
        var ai = new FakeAiClient
        {
            NextDraft = new ListingDraftSuggestion(
                "Zona bien iluminada a 5 minutos del campus.",
                "- Respetar silencio después de las 22:00.")
        };

        var service = new ListingDraftAssistantService(
            ai,
            universities,
            new InMemoryDistributedRateLimiter(new FixedClock(ExplorationTestData.Now)));

        var result = await service.GenerateAsync(new ListingDraftCommand(
            Guid.NewGuid(),
            PropertyType.Casa,
            "Centro",
            ExplorationTestData.UniversityId,
            "Cerca de parada de autobús",
            "Sin fiestas"));

        Assert.Equal(AiAssistantStatus.Success, result.Status);
        Assert.Equal("Zona bien iluminada a 5 minutos del campus.", result.Value!.ZoneInfo);
        Assert.Contains("silencio", result.Value.Rules, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListingDraftAssistant_ExcedeRateLimit_DevuelveRateLimited()
    {
        var universities = ExplorationTestData.UniversityRepository();
        var ai = new FakeAiClient
        {
            NextDraft = new ListingDraftSuggestion("Zona ok.", "- Regla ok.")
        };
        var service = new ListingDraftAssistantService(
            ai,
            universities,
            new InMemoryDistributedRateLimiter(new FixedClock(ExplorationTestData.Now)));
        var accountId = Guid.NewGuid();

        for (var i = 0; i < ListingDraftAssistantService.RequestsPerWindow; i++)
        {
            var ok = await service.GenerateAsync(new ListingDraftCommand(
                accountId, PropertyType.Casa, "Centro", null, null, null));
            Assert.Equal(AiAssistantStatus.Success, ok.Status);
        }

        var blocked = await service.GenerateAsync(new ListingDraftCommand(
            accountId, PropertyType.Casa, "Centro", null, null, null));
        Assert.Equal(AiAssistantStatus.RateLimited, blocked.Status);
    }

    [Fact]
    public async Task SearchAssistant_ConParametrosInvalidos_DevuelveValidationFailed()
    {
        var universities = ExplorationTestData.UniversityRepository();
        var explore = new ExploreUnitsService(
            universities,
            new FakeUnitRepository(),
            new FakePropertyRepository(),
            new FakeUnitFavoriteRepository(),
            new UnitPhotoUrlResolver(new FakeUnitPhotoStorage()),
            new FakeVerificationRepository(),
            new InMemoryAccountRepository());

        var service = new SearchAssistantService(
            new FakeAiClient(),
            universities,
            explore,
            new InMemoryDistributedRateLimiter(new FixedClock(ExplorationTestData.Now)));

        var result = await service.SearchAsync(new AiSearchCommand(
            "ab",
            null,
            Page: 0,
            PageSize: 99,
            AccountId: null,
            RateLimitPartitionKey: "ip:invalid"));

        Assert.Equal(AiAssistantStatus.ValidationFailed, result.Status);
        Assert.Contains("consulta", result.ValidationErrors.Keys);
        Assert.Contains("page", result.ValidationErrors.Keys);
        Assert.Contains("pageSize", result.ValidationErrors.Keys);
    }

    [Fact]
    public async Task SearchAssistant_SinUniversidadesActivasOProveedorNulo_ManejaFallos()
    {
        var emptyUniversities = new FakeUniversityRepository();
        var exploreEmpty = new ExploreUnitsService(
            emptyUniversities,
            new FakeUnitRepository(),
            new FakePropertyRepository(),
            new FakeUnitFavoriteRepository(),
            new UnitPhotoUrlResolver(new FakeUnitPhotoStorage()),
            new FakeVerificationRepository(),
            new InMemoryAccountRepository());

        var serviceEmpty = new SearchAssistantService(
            new FakeAiClient(),
            emptyUniversities,
            exploreEmpty,
            new InMemoryDistributedRateLimiter(new FixedClock(ExplorationTestData.Now)));

        var noUnis = await serviceEmpty.SearchAsync(
            new AiSearchCommand("cuarto barato", null, 1, 10, null, "ip:nouni"));
        Assert.Equal(AiAssistantStatus.ValidationFailed, noUnis.Status);
        Assert.Contains("universidadId", noUnis.ValidationErrors.Keys);

        var universities = ExplorationTestData.UniversityRepository();
        var explore = new ExploreUnitsService(
            universities,
            new FakeUnitRepository(),
            new FakePropertyRepository(),
            new FakeUnitFavoriteRepository(),
            new UnitPhotoUrlResolver(new FakeUnitPhotoStorage()),
            new FakeVerificationRepository(),
            new InMemoryAccountRepository());

        var serviceNull = new SearchAssistantService(
            new FakeAiClient { NextSearch = null },
            universities,
            explore,
            new InMemoryDistributedRateLimiter(new FixedClock(ExplorationTestData.Now)));

        var nullResult = await serviceNull.SearchAsync(
            new AiSearchCommand("cuarto barato", null, 1, 10, null, "ip:null"));
        Assert.Equal(AiAssistantStatus.ProviderUnavailable, nullResult.Status);
    }

    [Fact]
    public async Task SearchAssistant_ExcedeRateLimitYResumenConCeroYMultiplesResultados()
    {
        var ownerId = Guid.NewGuid();
        var properties = new FakePropertyRepository();
        var units = new FakeUnitRepository();
        var universities = ExplorationTestData.UniversityRepository();
        var accounts = new InMemoryAccountRepository();
        await accounts.AddAsync(ExplorationTestData.CreateActiveOwnerAccount(ownerId));

        var property = ExplorationTestData.CreateProperty(ownerId, "Casa Multi", 19.004, -99.0);
        properties.Items.Add(property);

        var explore = new ExploreUnitsService(
            universities,
            units,
            properties,
            new FakeUnitFavoriteRepository(),
            new UnitPhotoUrlResolver(new FakeUnitPhotoStorage()),
            new FakeVerificationRepository(),
            accounts);

        var ai = new FakeAiClient
        {
            NextSearch = new AiSearchInterpretation(null, null, null, null, null, null)
        };

        var service = new SearchAssistantService(
            ai,
            universities,
            explore,
            new InMemoryDistributedRateLimiter(new FixedClock(ExplorationTestData.Now)));

        var zero = await service.SearchAsync(
            new AiSearchCommand("busco cuarto", null, null, null, null, "ip:multi"));
        Assert.Equal(AiAssistantStatus.Success, zero.Status);
        Assert.Contains("No encontramos alojamientos", zero.Value!.Resumen, StringComparison.Ordinal);

        units.Items.Add(ExplorationTestData.CreateUnit(ownerId, property.Id, 2800));
        units.Items.Add(ExplorationTestData.CreateUnit(ownerId, property.Id, 3400));
        ai.NextSearch = new AiSearchInterpretation(null, null, 5000m, null, null, "Cuartos económicos.");

        var many = await service.SearchAsync(
            new AiSearchCommand("busco cuarto", ExplorationTestData.UniversityId, 1, 10, null, "ip:multi"));
        Assert.Equal(AiAssistantStatus.Success, many.Status);
        Assert.Contains("Encontramos 2 alojamientos", many.Value!.Resumen, StringComparison.Ordinal);

        for (var i = 0; i < SearchAssistantService.RequestsPerWindow - 2; i++)
        {
            var ok = await service.SearchAsync(
                new AiSearchCommand("busco cuarto", null, 1, 10, null, "ip:multi"));
            Assert.Equal(AiAssistantStatus.Success, ok.Status);
        }

        var limited = await service.SearchAsync(
            new AiSearchCommand("busco cuarto", null, 1, 10, null, "ip:multi"));
        Assert.Equal(AiAssistantStatus.RateLimited, limited.Status);
    }

    [Fact]
    public async Task ListingDraftAssistant_ValidaCamposYProveedorNoDisponible()
    {
        var universities = ExplorationTestData.UniversityRepository();
        var service = new ListingDraftAssistantService(
            new FakeAiClient { IsConfigured = false },
            universities,
            new InMemoryDistributedRateLimiter(new FixedClock(ExplorationTestData.Now)));

        var invalid = await service.GenerateAsync(new ListingDraftCommand(
            Guid.NewGuid(),
            (PropertyType)999,
            new string('a', ListingDraftAssistantService.MaxColoniaLength + 1),
            null,
            "nota\0invalida",
            new string('b', ListingDraftAssistantService.MaxNotesLength + 1)));

        Assert.Equal(AiAssistantStatus.ValidationFailed, invalid.Status);
        Assert.Contains("tipoPropiedad", invalid.ValidationErrors.Keys);
        Assert.Contains("colonia", invalid.ValidationErrors.Keys);
        Assert.Contains("notasZona", invalid.ValidationErrors.Keys);
        Assert.Contains("notasReglas", invalid.ValidationErrors.Keys);

        var unconfigured = await service.GenerateAsync(new ListingDraftCommand(
            Guid.NewGuid(), PropertyType.Casa, "Centro", null, null, null));
        Assert.Equal(AiAssistantStatus.ProviderUnavailable, unconfigured.Status);

        var nullDraftService = new ListingDraftAssistantService(
            new FakeAiClient { IsConfigured = true, NextDraft = null },
            universities,
            new InMemoryDistributedRateLimiter(new FixedClock(ExplorationTestData.Now)));
        var nullDraft = await nullDraftService.GenerateAsync(new ListingDraftCommand(
            Guid.NewGuid(), PropertyType.Casa, "   ", null, "  ", "  "));
        Assert.Equal(AiAssistantStatus.ProviderUnavailable, nullDraft.Status);
    }
}
