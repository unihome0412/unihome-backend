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
}
