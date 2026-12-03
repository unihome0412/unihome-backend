namespace UniHome.Infrastructure.Configuration;

/// <summary>
/// Configuración del proveedor de IA generativa (Gemini API REST).
/// La clave (<see cref="ApiKey"/>) debe llegar únicamente por variables de
/// entorno, secretos de Azure Container Apps o User Secrets — nunca en
/// appsettings ni en el repositorio.
/// </summary>
public sealed class GenerativeAiOptions
{
    public const string SectionName = "Ai";
    public const string DefaultModel = "gemini-3.5-flash-lite";
    public const string DefaultBaseUrl = "https://generativelanguage.googleapis.com/v1beta";
    public const int DefaultTimeoutSeconds = 15;
    public const int MinTimeoutSeconds = 3;
    public const int MaxTimeoutSeconds = 30;

    public string ApiKey { get; set; } = string.Empty;

    public string Model { get; set; } = DefaultModel;

    public string BaseUrl { get; set; } = DefaultBaseUrl;

    public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ApiKey) &&
        !string.IsNullOrWhiteSpace(Model) &&
        Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) &&
        string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    public TimeSpan EffectiveTimeout => TimeSpan.FromSeconds(
        Math.Clamp(
            TimeoutSeconds > 0 ? TimeoutSeconds : DefaultTimeoutSeconds,
            MinTimeoutSeconds,
            MaxTimeoutSeconds));
}
