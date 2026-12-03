using UniHome.Application.Abstractions.RateLimiting;
using UniHome.Application.Ai.Abstractions;
using UniHome.Application.Universities.Abstractions;
using UniHome.Domain.Properties;

namespace UniHome.Application.Ai;

/// <summary>
/// EP-M05-IA: asistente de redacción para arrendadores. Genera propuestas
/// claras de <c>informacionZona</c> y <c>reglasConvivencia</c> a partir del
/// contexto no sensible de la propiedad (nunca incluye PII: sin correos,
/// teléfonos ni direcciones con número exterior).
/// </summary>
public sealed class ListingDraftAssistantService
{
    public const int MaxColoniaLength = 150;
    public const int MaxNotesLength = 500;
    public const int RequestsPerWindow = 10;
    public const int WindowSeconds = 60;
    private const string RateLimitKeyPrefix = "unihome:rl:ai-draft:";

    private readonly IGenerativeAiClient _ai;
    private readonly IUniversityRepository _universities;
    private readonly IDistributedRateLimiter _rateLimiter;

    public ListingDraftAssistantService(
        IGenerativeAiClient ai,
        IUniversityRepository universities,
        IDistributedRateLimiter rateLimiter)
    {
        _ai = ai;
        _universities = universities;
        _rateLimiter = rateLimiter;
    }

    public async Task<ListingDraftResult> GenerateAsync(
        ListingDraftCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var errors = Validate(command);
        if (errors.Count > 0)
        {
            return ListingDraftResult.ValidationFailed(errors);
        }

        var rateLimit = await _rateLimiter
            .CheckAndIncrementAsync(
                RateLimitKeyPrefix + command.AccountId.ToString("N"),
                RequestsPerWindow,
                TimeSpan.FromSeconds(WindowSeconds),
                cancellationToken)
            .ConfigureAwait(false);

        if (!rateLimit.IsAllowed && !rateLimit.IsServiceUnavailable)
        {
            return ListingDraftResult.RateLimited();
        }

        if (!_ai.IsConfigured)
        {
            return ListingDraftResult.ProviderUnavailable();
        }

        string? universityName = null;
        if (command.UniversityId is not null && command.UniversityId.Value != Guid.Empty)
        {
            var university = await _universities
                .FindByIdAsync(command.UniversityId.Value, cancellationToken)
                .ConfigureAwait(false);
            universityName = university?.NameAndCampus;
        }

        var suggestion = await _ai
            .GenerateListingDraftAsync(
                new ListingDraftPromptContext(
                    command.PropertyType,
                    NormalizeOptional(command.Colonia),
                    universityName,
                    NormalizeOptional(command.ZoneNotes),
                    NormalizeOptional(command.RulesNotes)),
                cancellationToken)
            .ConfigureAwait(false);

        if (suggestion is null)
        {
            return ListingDraftResult.ProviderUnavailable();
        }

        return ListingDraftResult.Success(suggestion);
    }

    private static IReadOnlyDictionary<string, string[]> Validate(ListingDraftCommand command)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        if (!Enum.IsDefined(command.PropertyType))
        {
            errors["tipoPropiedad"] = ["El tipo de propiedad no es válido."];
        }

        if (command.Colonia is not null &&
            (command.Colonia.Trim().Length > MaxColoniaLength || HasDisallowedControl(command.Colonia)))
        {
            errors["colonia"] = [$"La colonia no debe superar {MaxColoniaLength} caracteres válidos."];
        }

        if (command.ZoneNotes is not null &&
            (command.ZoneNotes.Trim().Length > MaxNotesLength || HasDisallowedControl(command.ZoneNotes)))
        {
            errors["notasZona"] = [$"Las notas de zona no deben superar {MaxNotesLength} caracteres válidos."];
        }

        if (command.RulesNotes is not null &&
            (command.RulesNotes.Trim().Length > MaxNotesLength || HasDisallowedControl(command.RulesNotes)))
        {
            errors["notasReglas"] = [$"Las notas de reglas no deben superar {MaxNotesLength} caracteres válidos."];
        }

        return errors;
    }

    private static string? NormalizeOptional(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static bool HasDisallowedControl(string value) =>
        value.Any(c => char.IsControl(c) && c is not '\n' and not '\r' and not '\t');
}

public sealed record ListingDraftCommand(
    Guid AccountId,
    PropertyType PropertyType,
    string? Colonia,
    Guid? UniversityId,
    string? ZoneNotes,
    string? RulesNotes);

public sealed record ListingDraftResult(
    AiAssistantStatus Status,
    ListingDraftSuggestion? Value,
    IReadOnlyDictionary<string, string[]> ValidationErrors)
{
    private static readonly IReadOnlyDictionary<string, string[]> EmptyErrors =
        new Dictionary<string, string[]>(StringComparer.Ordinal);

    public static ListingDraftResult Success(ListingDraftSuggestion value) =>
        new(AiAssistantStatus.Success, value, EmptyErrors);

    public static ListingDraftResult ValidationFailed(IReadOnlyDictionary<string, string[]> errors) =>
        new(AiAssistantStatus.ValidationFailed, null, errors);

    public static ListingDraftResult RateLimited() =>
        new(AiAssistantStatus.RateLimited, null, EmptyErrors);

    public static ListingDraftResult ProviderUnavailable() =>
        new(AiAssistantStatus.ProviderUnavailable, null, EmptyErrors);
}
