using UniHome.Domain.Properties;
using UniHome.Domain.Units;

namespace UniHome.Application.Ai.Abstractions;

/// <summary>
/// Puerto de IA generativa en servidor. Las credenciales viven exclusivamente
/// en configuración de infraestructura (variables de entorno / secretos), nunca
/// en el cliente móvil ni en el repositorio.
/// </summary>
public interface IGenerativeAiClient
{
    bool IsConfigured { get; }

    Task<AiSearchInterpretation?> InterpretSearchAsync(
        AiSearchPromptContext context,
        CancellationToken cancellationToken = default);

    Task<ListingDraftSuggestion?> GenerateListingDraftAsync(
        ListingDraftPromptContext context,
        CancellationToken cancellationToken = default);
}

public sealed record AiUniversityOption(Guid Id, string Name);

public sealed record AiSearchPromptContext(
    string Query,
    Guid? DefaultUniversityId,
    IReadOnlyList<AiUniversityOption> ActiveUniversities);

public sealed record AiSearchInterpretation(
    Guid? UniversityId,
    decimal? MaxDistanceKm,
    decimal? MaxPriceMxn,
    bool? SoloIndividual,
    ForWhom? ForWhom,
    string? SummaryNote);

public sealed record ListingDraftPromptContext(
    PropertyType PropertyType,
    string? Colonia,
    string? UniversityName,
    string? ZoneNotes,
    string? RulesNotes);

public sealed record ListingDraftSuggestion(
    string ZoneInfo,
    string Rules);
