using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace UniHome.IntegrationTests;

/// <summary>
/// La ausencia de la clave de Data Protection no debe impedir el arranque de la
/// API móvil. Swagger se desactiva porque no puede compartir antiforgery entre
/// réplicas sin esa clave.
/// </summary>
public sealed class DataProtectionStartupTests
{
    private sealed class NoDataProtectionKeyFactory : ProductionApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            Environment.SetEnvironmentVariable("DataProtection__KeyEncryptionKey", null);
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["DataProtection:KeyEncryptionKey"] = string.Empty,
                    ["Api:EnableSwagger"] = "true"
                });
            });
        }
    }

    [Fact]
    public async Task SinClaveEnProduccion_ArrancaLaApiMovilYDesactivaSwagger()
    {
        using var factory = new NoDataProtectionKeyFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });

        using var live = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);

        using var swagger = await client.GetAsync("/swagger/login");
        Assert.Equal(HttpStatusCode.NotFound, swagger.StatusCode);
    }
}
