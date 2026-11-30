namespace UniHome.Api.Configuration;

/// <summary>
/// Observabilidad con OpenTelemetry (Bloque 3 de la auditoría). Desactivada
/// por completo si falta la cadena de conexión: no se registra ningún
/// servicio de OpenTelemetry/Azure Monitor en ese caso, no solo se omite la
/// exportación. El recurso de Application Insights en Azure no se crea por
/// este cambio de código; se crea en una ventana separada, con aprobación
/// explícita (ver Memoria.md y el PR del Bloque 3).
/// </summary>
public sealed class ObservabilityOptions
{
    public const string SectionName = "Observability";

    /// <summary>
    /// Cadena de conexión de Application Insights
    /// (<c>InstrumentationKey=...;IngestionEndpoint=...</c>). Nunca tiene un
    /// valor por defecto ni se guarda en <c>appsettings.json</c>; viene de
    /// variables de entorno o del secreto del Container App.
    /// </summary>
    public string? ApplicationInsightsConnectionString { get; set; }

    public bool IsEnabled => !string.IsNullOrWhiteSpace(ApplicationInsightsConnectionString);
}
