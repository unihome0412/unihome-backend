using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UniHome.Application.Ai.Abstractions;
using UniHome.Domain.Units;
using UniHome.Infrastructure.Configuration;

namespace UniHome.Infrastructure.Ai;

/// <summary>
/// Adaptador REST hacia Gemini API (<c>generateContent</c> con salida JSON
/// estructurada). Envía la clave únicamente en la cabecera <c>x-goog-api-key</c>
/// (nunca en la URL ni en logs) y no incluye datos personales (PII) en los prompts.
/// </summary>
public sealed class GeminiGenerativeAiClient : IGenerativeAiClient, IDisposable
{
    private const int MaxZoneInfoLength = 1000;
    private const int MaxRulesLength = 2000;
    private const int MaxSummaryNoteLength = 280;

    private readonly GenerativeAiOptions _options;
    private readonly ILogger<GeminiGenerativeAiClient> _logger;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;

    public GeminiGenerativeAiClient(
        IOptions<GenerativeAiOptions> options,
        ILogger<GeminiGenerativeAiClient> logger,
        HttpClient? httpClient = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            _httpClient = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            _ownsHttpClient = true;
        }
    }

    public bool IsConfigured => _options.IsConfigured;

    public async Task<AiSearchInterpretation?> InterpretSearchAsync(
        AiSearchPromptContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!IsConfigured)
        {
            return null;
        }

        var universitiesCatalog = string.Join(
            "\n",
            context.ActiveUniversities.Select(u => $"- {u.Id}: {u.Name}"));

        var systemPrompt =
            "Eres el asistente de búsqueda de alojamientos estudiantiles de UniHome en México. " +
            "Convierte la solicitud en español del estudiante en filtros JSON exactos sin inventar alojamientos ni precios. " +
            "Responde ÚNICAMENTE un objeto JSON válido con estas claves:\n" +
            "- universidadId: string UUID exacto del catálogo proporcionado o null si no se menciona universidad.\n" +
            "- distanciaMaxKm: número positivo (p. ej. 1.5 si dice 'caminando' o 'muy cerca', 3 si dice 'cerca') o null.\n" +
            "- precioMaxMxn: número positivo en pesos mexicanos o null.\n" +
            "- soloIndividual: true si pide cuarto privado/individual/solo, false o null en otro caso.\n" +
            "- paraQuien: uno de \"Mixto\", \"SoloMujeres\", \"SoloHombres\" o null.\n" +
            "- resumenFiltro: frase breve en español (máx 180 caracteres) resumiendo lo que buscó el estudiante.";

        var userPrompt =
            $"Catálogo de universidades activas:\n{universitiesCatalog}\n\n" +
            $"Universidad predeterminada: {(context.DefaultUniversityId?.ToString() ?? "ninguna")}\n" +
            $"Solicitud del estudiante: {context.Query}";

        var jsonText = await GenerateJsonAsync(systemPrompt, userPrompt, cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(jsonText))
        {
            return null;
        }

        return ParseSearchInterpretation(jsonText, context.ActiveUniversities);
    }

    public async Task<ListingDraftSuggestion?> GenerateListingDraftAsync(
        ListingDraftPromptContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!IsConfigured)
        {
            return null;
        }

        var systemPrompt =
            "Eres un asistente de redacción para arrendadores en UniHome (plataforma de vivienda estudiantil en México). " +
            "Redacta textos claros, honestos, respetuosos y útiles para estudiantes universitarios. " +
            "No incluyas números telefónicos, correos electrónicos ni direcciones exactas con número exterior. " +
            "Responde ÚNICAMENTE un objeto JSON válido con estas dos claves de texto plano (sin Markdown):\n" +
            "- informacionZona: descripción clara de la zona y referencias de transporte/servicios (máximo 900 caracteres).\n" +
            "- reglasConvivencia: reglas claras y respetuosas de convivencia en viñetas simples con '-' (máximo 1800 caracteres).";

        var userPrompt =
            $"Tipo de propiedad: {context.PropertyType}\n" +
            $"Colonia o zona: {context.Colonia ?? "No especificada"}\n" +
            $"Universidad cercana: {context.UniversityName ?? "No especificada"}\n" +
            $"Notas sobre la zona del arrendador: {context.ZoneNotes ?? "Sin notas adicionales"}\n" +
            $"Notas sobre reglas del arrendador: {context.RulesNotes ?? "Sin notas adicionales"}";

        var jsonText = await GenerateJsonAsync(systemPrompt, userPrompt, cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(jsonText))
        {
            return null;
        }

        return ParseListingDraft(jsonText);
    }

    private async Task<string?> GenerateJsonAsync(
        string systemInstruction,
        string userPrompt,
        CancellationToken cancellationToken)
    {
        var baseUrl = _options.BaseUrl.TrimEnd('/');
        var model = Uri.EscapeDataString(_options.Model.Trim());
        var endpoint = $"{baseUrl}/models/{model}:generateContent";

        var requestBody = new
        {
            systemInstruction = new
            {
                parts = new[] { new { text = systemInstruction } }
            },
            contents = new[]
            {
                new
                {
                    role = "user",
                    parts = new[] { new { text = userPrompt } }
                }
            },
            generationConfig = new
            {
                temperature = 0.2,
                responseMimeType = "application/json"
            }
        };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.EffectiveTimeout);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(requestBody),
                    Encoding.UTF8,
                    "application/json")
            };
            request.Headers.Add("x-goog-api-key", _options.ApiKey.Trim());

            using var response = await _httpClient
                .SendAsync(request, timeout.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "El proveedor de IA respondió con estado HTTP {StatusCode}.",
                    (int)response.StatusCode);
                return null;
            }

            await using var stream = await response.Content
                .ReadAsStreamAsync(timeout.Token)
                .ConfigureAwait(false);
            using var document = await JsonDocument
                .ParseAsync(stream, cancellationToken: timeout.Token)
                .ConfigureAwait(false);

            return ExtractCandidateText(document.RootElement);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("El proveedor de IA excedió el tiempo máximo de espera.");
            return null;
        }
        catch (HttpRequestException exception)
        {
            _logger.LogWarning(
                "Error de red al comunicarse con el proveedor de IA. Tipo={ExceptionType}",
                exception.GetType().FullName);
            return null;
        }
        catch (JsonException)
        {
            _logger.LogWarning("El proveedor de IA devolvió una respuesta JSON no válida.");
            return null;
        }
    }

    private static string? ExtractCandidateText(JsonElement root)
    {
        if (!root.TryGetProperty("candidates", out var candidates) ||
            candidates.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var candidate in candidates.EnumerateArray())
        {
            if (!candidate.TryGetProperty("content", out var content) ||
                !content.TryGetProperty("parts", out var parts) ||
                parts.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var part in parts.EnumerateArray())
            {
                if (part.TryGetProperty("thought", out var thought) &&
                    thought.ValueKind == JsonValueKind.True)
                {
                    continue;
                }

                if (part.TryGetProperty("text", out var text) &&
                    text.ValueKind == JsonValueKind.String)
                {
                    return text.GetString();
                }
            }
        }

        return null;
    }

    private static AiSearchInterpretation? ParseSearchInterpretation(
        string rawJson,
        IReadOnlyList<AiUniversityOption> activeUniversities)
    {
        try
        {
            using var document = JsonDocument.Parse(CleanJsonFence(rawJson));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var validUniversityIds = activeUniversities.Select(u => u.Id).ToHashSet();
            Guid? universityId = null;

            if (root.TryGetProperty("universidadId", out var uniProp) &&
                uniProp.ValueKind == JsonValueKind.String &&
                Guid.TryParse(uniProp.GetString(), out var parsedUni) &&
                validUniversityIds.Contains(parsedUni))
            {
                universityId = parsedUni;
            }

            decimal? maxDistanceKm = TryReadPositiveDecimal(root, "distanciaMaxKm", maxValue: 50m);
            decimal? maxPriceMxn = TryReadPositiveDecimal(root, "precioMaxMxn", maxValue: 200000m);

            bool? soloIndividual = null;
            if (root.TryGetProperty("soloIndividual", out var soloProp) &&
                soloProp.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                soloIndividual = soloProp.GetBoolean();
            }

            ForWhom? forWhom = null;
            if (root.TryGetProperty("paraQuien", out var forWhomProp) &&
                forWhomProp.ValueKind == JsonValueKind.String &&
                Enum.TryParse<ForWhom>(forWhomProp.GetString(), ignoreCase: true, out var parsedForWhom) &&
                Enum.IsDefined(parsedForWhom))
            {
                forWhom = parsedForWhom;
            }

            string? summaryNote = null;
            if (root.TryGetProperty("resumenFiltro", out var noteProp) &&
                noteProp.ValueKind == JsonValueKind.String)
            {
                var trimmed = noteProp.GetString()?.Trim();
                if (!string.IsNullOrEmpty(trimmed))
                {
                    summaryNote = Truncate(trimmed, MaxSummaryNoteLength);
                }
            }

            return new AiSearchInterpretation(
                universityId,
                maxDistanceKm,
                maxPriceMxn,
                soloIndividual,
                forWhom,
                summaryNote);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static ListingDraftSuggestion? ParseListingDraft(string rawJson)
    {
        try
        {
            using var document = JsonDocument.Parse(CleanJsonFence(rawJson));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var zone = root.TryGetProperty("informacionZona", out var zoneProp) &&
                       zoneProp.ValueKind == JsonValueKind.String
                ? zoneProp.GetString()?.Trim()
                : null;

            var rules = root.TryGetProperty("reglasConvivencia", out var rulesProp) &&
                        rulesProp.ValueKind == JsonValueKind.String
                ? rulesProp.GetString()?.Trim()
                : null;

            if (string.IsNullOrWhiteSpace(zone) || string.IsNullOrWhiteSpace(rules))
            {
                return null;
            }

            return new ListingDraftSuggestion(
                Truncate(zone, MaxZoneInfoLength),
                Truncate(rules, MaxRulesLength));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static decimal? TryReadPositiveDecimal(
        JsonElement root,
        string propertyName,
        decimal maxValue)
    {
        if (!root.TryGetProperty(propertyName, out var prop))
        {
            return null;
        }

        decimal value;

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDecimal(out value))
        {
            return value is > 0m and <= 200000m && value <= maxValue
                ? Math.Round(value, 2, MidpointRounding.AwayFromZero)
                : null;
        }

        if (prop.ValueKind == JsonValueKind.String &&
            decimal.TryParse(
                prop.GetString(),
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out value) &&
            value > 0m &&
            value <= maxValue)
        {
            return Math.Round(value, 2, MidpointRounding.AwayFromZero);
        }

        return null;
    }

    private static string CleanJsonFence(string text)
    {
        var trimmed = text.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            return trimmed;
        }

        var firstNewline = trimmed.IndexOf('\n');
        var lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);

        if (firstNewline > 0 && lastFence > firstNewline)
        {
            return trimmed[(firstNewline + 1)..lastFence].Trim();
        }

        return trimmed;
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength].TrimEnd();

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
