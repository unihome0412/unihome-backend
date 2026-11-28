using Microsoft.AspNetCore.Hosting;

namespace UniHome.IntegrationTests;

/// <summary>
/// Misma fábrica que <see cref="UniHomeApiFactory"/> pero con una cadena de
/// conexión de Application Insights configurada, para probar que
/// OpenTelemetry se registra cuando sí hay cadena (a diferencia de la
/// fábrica base, donde no hay ninguna y por tanto queda desactivado). La
/// cadena no es real: tiene la forma válida de una cadena de Application
/// Insights, pero la clave de instrumentación es un GUID de prueba y el
/// host nunca llega a enviar datos porque las pruebas no esperan a que el
/// exportador haga un flush de red.
///
/// Se configura por variable de entorno, no por <c>ConfigureAppConfiguration</c>:
/// Program.cs lee <c>Observability:ApplicationInsightsConnectionString</c>
/// directamente de <c>builder.Configuration</c> antes de que
/// <see cref="WebApplicationFactory{TEntryPoint}"/> pueda inyectar
/// configuración de prueba (mismo motivo documentado en
/// <see cref="ProductionApiFactory"/> para Jwt/VerificationCode/Redis).
/// </summary>
public sealed class ApplicationInsightsEnabledApiFactory : UniHomeApiFactory
{
    public const string TestConnectionString =
        "InstrumentationKey=00000000-0000-0000-0000-000000000000";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Environment.SetEnvironmentVariable(
            "Observability__ApplicationInsightsConnectionString", TestConnectionString);

        base.ConfigureWebHost(builder);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Environment.SetEnvironmentVariable("Observability__ApplicationInsightsConnectionString", null);
    }
}
