using System.Globalization;
using UniHome.Application.Abstractions.RateLimiting;
using UniHome.Application.Ai.Abstractions;
using UniHome.Application.Common;
using UniHome.Application.Exploration;
using UniHome.Application.Universities.Abstractions;
using UniHome.Domain.Units;

namespace UniHome.Application.Ai;

/// <summary>
/// EP-M04-IA: buscador en lenguaje natural. Traduce la consulta del estudiante
/// a filtros estructurados mediante IA generativa en servidor y ejecuta
/// <see cref="ExploreUnitsService"/> sobre datos reales (cero alucinaciones de
/// precios o unidades).
/// </summary>
public sealed class SearchAssistantService
{
    public const int MinQueryLength = 3;
    public const int MaxQueryLength = 300;
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 20;
    public const int RequestsPerWindow = 10;
    public const int WindowSeconds = 60;
    private const string RateLimitKeyPrefix = "unihome:rl:ai-search:";

    private readonly IGenerativeAiClient _ai;
    private readonly IUniversityRepository _universities;
    private readonly ExploreUnitsService _explore;
    private readonly IDistributedRateLimiter _rateLimiter;

    public SearchAssistantService(
        IGenerativeAiClient ai,
        IUniversityRepository universities,
        ExploreUnitsService explore,
        IDistributedRateLimiter rateLimiter)
    {
        _ai = ai;
        _universities = universities;
        _explore = explore;
        _rateLimiter = rateLimiter;
    }

    public async Task<AiSearchResult> SearchAsync(
        AiSearchCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var query = command.Query?.Trim();
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        if (string.IsNullOrEmpty(query) ||
            query.Length is < MinQueryLength or > MaxQueryLength ||
            query.Any(char.IsControl))
        {
            errors["consulta"] = new[]
            {
                $"Describe lo que buscas usando entre {MinQueryLength} y {MaxQueryLength} caracteres válidos."
            };
        }

        var page = command.Page ?? 1;
        var pageSize = command.PageSize ?? DefaultPageSize;

        if (page < 1)
        {
            errors["page"] = new[] { "La página debe ser mayor o igual que 1." };
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            errors["pageSize"] = new[] { $"El tamaño de página debe estar entre 1 y {MaxPageSize}." };
        }

        if (errors.Count > 0)
        {
            return AiSearchResult.ValidationFailed(errors);
        }

        var rateLimit = await _rateLimiter
            .CheckAndIncrementAsync(
                RateLimitKeyPrefix + command.RateLimitPartitionKey,
                RequestsPerWindow,
                TimeSpan.FromSeconds(WindowSeconds),
                cancellationToken)
            .ConfigureAwait(false);

        if (!rateLimit.IsAllowed && !rateLimit.IsServiceUnavailable)
        {
            return AiSearchResult.RateLimited();
        }

        if (!_ai.IsConfigured)
        {
            return AiSearchResult.ProviderUnavailable();
        }

        var universityPage = await _universities
            .ListAsync(1, 50, cancellationToken)
            .ConfigureAwait(false);
        var activeUniversities = universityPage.Items
            .Where(university => university.IsActive)
            .ToArray();

        if (activeUniversities.Length == 0)
        {
            return AiSearchResult.ValidationFailed(
                "universidadId",
                "No hay universidades activas disponibles para explorar.");
        }

        var options = activeUniversities
            .Select(university => new AiUniversityOption(university.Id, university.NameAndCampus))
            .ToArray();

        var interpretation = await _ai
            .InterpretSearchAsync(
                new AiSearchPromptContext(query!, command.DefaultUniversityId, options),
                cancellationToken)
            .ConfigureAwait(false);

        if (interpretation is null)
        {
            return AiSearchResult.ProviderUnavailable();
        }

        var resolvedUniversityId = ResolveUniversityId(
            interpretation.UniversityId,
            command.DefaultUniversityId,
            activeUniversities);

        if (resolvedUniversityId is null)
        {
            return AiSearchResult.ValidationFailed(
                "universidadId",
                "Selecciona una universidad activa antes de usar la búsqueda con IA.");
        }

        var resolvedUniversity = activeUniversities.First(u => u.Id == resolvedUniversityId.Value);
        var universityLocation = await _universities
            .GetLocationAsync(resolvedUniversityId.Value, cancellationToken)
            .ConfigureAwait(false);

        var appliedDistance = universityLocation is null ? null : interpretation.MaxDistanceKm;
        var appliedQuery = new ExplorationQuery(
            resolvedUniversityId.Value,
            appliedDistance,
            interpretation.MaxPriceMxn,
            interpretation.SoloIndividual,
            interpretation.ForWhom,
            page,
            pageSize);

        var exploration = await _explore
            .ListAsync(appliedQuery, command.AccountId, cancellationToken)
            .ConfigureAwait(false);

        if (exploration.Status != OperationStatus.Success || exploration.Value is null)
        {
            return AiSearchResult.ValidationFailed(
                "consulta",
                "No fue posible ejecutar la búsqueda con los filtros interpretados.");
        }

        var summary = BuildGroundedSummary(
            interpretation.SummaryNote,
            resolvedUniversity.NameAndCampus,
            exploration.Value);

        return AiSearchResult.Success(new AiSearchView(
            summary,
            new AiAppliedFiltersView(
                resolvedUniversityId.Value,
                resolvedUniversity.NameAndCampus,
                appliedDistance,
                interpretation.MaxPriceMxn,
                interpretation.SoloIndividual,
                interpretation.ForWhom),
            exploration.Value.Items,
            exploration.Value.Total));
    }

    private static Guid? ResolveUniversityId(
        Guid? interpretedId,
        Guid? defaultId,
        IReadOnlyList<Domain.Universities.University> activeUniversities)
    {
        if (interpretedId is not null && activeUniversities.Any(u => u.Id == interpretedId.Value))
        {
            return interpretedId.Value;
        }

        if (defaultId is not null && activeUniversities.Any(u => u.Id == defaultId.Value))
        {
            return defaultId.Value;
        }

        return activeUniversities.Count > 0 ? activeUniversities[0].Id : null;
    }

    private static string BuildGroundedSummary(
        string? aiNote,
        string universityName,
        ExplorationPage<UnitCardView> page)
    {
        var prefix = string.IsNullOrWhiteSpace(aiNote)
            ? $"Búsqueda cerca de {universityName}."
            : aiNote.Trim().EndsWith('.')
                ? aiNote.Trim()
                : aiNote.Trim() + ".";

        if (page.Total == 0)
        {
            return $"{prefix} No encontramos alojamientos disponibles con esos filtros exactos; intenta ampliar presupuesto o distancia.";
        }

        var lowestPrice = page.Items.Min(item => item.PrecioMensualMxn);
        var formattedPrice = lowestPrice.ToString("N0", CultureInfo.InvariantCulture);

        return page.Total == 1
            ? $"{prefix} Encontramos 1 alojamiento disponible desde ${formattedPrice} MXN/mes."
            : $"{prefix} Encontramos {page.Total} alojamientos disponibles desde ${formattedPrice} MXN/mes.";
    }
}

public enum AiAssistantStatus
{
    Success,
    ValidationFailed,
    RateLimited,
    ProviderUnavailable
}

public sealed record AiSearchCommand(
    string? Query,
    Guid? DefaultUniversityId,
    int? Page,
    int? PageSize,
    Guid? AccountId,
    string RateLimitPartitionKey);

public sealed record AiAppliedFiltersView(
    Guid UniversidadId,
    string UniversidadNombre,
    decimal? DistanciaMaxKm,
    decimal? PrecioMaxMxn,
    bool? SoloIndividual,
    ForWhom? ParaQuien);

public sealed record AiSearchView(
    string Resumen,
    AiAppliedFiltersView FiltrosAplicados,
    IReadOnlyList<UnitCardView> Resultados,
    long Total);

public sealed record AiSearchResult(
    AiAssistantStatus Status,
    AiSearchView? Value,
    IReadOnlyDictionary<string, string[]> ValidationErrors)
{
    private static readonly IReadOnlyDictionary<string, string[]> EmptyErrors =
        new Dictionary<string, string[]>(StringComparer.Ordinal);

    public static AiSearchResult Success(AiSearchView value) =>
        new(AiAssistantStatus.Success, value, EmptyErrors);

    public static AiSearchResult ValidationFailed(IReadOnlyDictionary<string, string[]> errors) =>
        new(AiAssistantStatus.ValidationFailed, null, errors);

    public static AiSearchResult ValidationFailed(string field, string message) =>
        ValidationFailed(new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            { field, new[] { message } }
        });

    public static AiSearchResult RateLimited() =>
        new(AiAssistantStatus.RateLimited, null, EmptyErrors);

    public static AiSearchResult ProviderUnavailable() =>
        new(AiAssistantStatus.ProviderUnavailable, null, EmptyErrors);
}
