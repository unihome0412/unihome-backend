using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Xunit;

namespace UniHome.IntegrationTests;

/// <summary>
/// Bloque 3 de la auditoría: OpenTelemetry/Azure Monitor debe activarse solo
/// si hay una cadena de conexión de Application Insights configurada. Sin
/// ella no debe registrarse ningún servicio de OpenTelemetry en el
/// contenedor de DI (no solo que el exportador falle en silencio).
/// </summary>
public sealed class ObservabilityRegistrationTests
{
    [Fact]
    public async Task SinCadenaDeConexion_NoRegistraServiciosDeOpenTelemetry()
    {
        await using var factory = new UniHomeApiFactory();
        using var scope = factory.Services.CreateScope();

        Assert.Null(scope.ServiceProvider.GetService<TracerProvider>());
        Assert.Null(scope.ServiceProvider.GetService<MeterProvider>());
    }

    [Fact]
    public async Task ConCadenaDeConexion_RegistraServiciosDeOpenTelemetry()
    {
        await using var factory = new ApplicationInsightsEnabledApiFactory();
        using var scope = factory.Services.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<TracerProvider>());
        Assert.NotNull(scope.ServiceProvider.GetService<MeterProvider>());
    }
}
