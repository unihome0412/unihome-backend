using UniHome.Infrastructure.Configuration;
using UniHome.Infrastructure.Persistence.Mongo;

namespace UniHome.UnitTests.Infrastructure;

/// <summary>
/// Un entorno desplegable no debe arrancar si el WriteConcern efectivo no
/// confirma mayoría. Development puede usar un Mongo local sin esa garantía.
/// </summary>
public sealed class MongoWriteConcernGuardTests
{
    [Fact]
    public void Development_SinMajority_NoBloquea()
    {
        var options = CreateOptions("mongodb://localhost:27017");

        MongoWriteConcernGuard.EnsureDurable(options, isDevelopment: true);
    }

    [Fact]
    public void Production_ConMajority_NoBloquea()
    {
        var options = CreateOptions("mongodb://localhost:27017/?w=majority");

        MongoWriteConcernGuard.EnsureDurable(options, isDevelopment: false);
    }

    [Fact]
    public void Production_SinMajority_BloqueaSinExponerLaUri()
    {
        var options = CreateOptions(
            "mongodb://usuario:secreto-de-prueba@localhost:27017/?retryWrites=true");

        var exception = Assert.Throws<InvalidOperationException>(
            () => MongoWriteConcernGuard.EnsureDurable(options, isDevelopment: false));

        Assert.Contains("w=majority", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secreto-de-prueba", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("mongodb://", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Production_ConJournalDesactivado_Bloquea()
    {
        var options = CreateOptions(
            "mongodb://localhost:27017/?w=majority&journal=false");

        var exception = Assert.Throws<InvalidOperationException>(
            () => MongoWriteConcernGuard.EnsureDurable(options, isDevelopment: false));

        Assert.Contains("journal=false", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Production_SinConfigurar_NoBloqueaParaQueReadinessReporteNoConfigurado()
    {
        MongoWriteConcernGuard.EnsureDurable(new MongoDbOptions(), isDevelopment: false);
    }

    [Fact]
    public void Production_ConUriInvalida_BloqueaSinExponerElValor()
    {
        var options = CreateOptions("no-es-una-uri-de-mongodb");

        var exception = Assert.Throws<InvalidOperationException>(
            () => MongoWriteConcernGuard.EnsureDurable(options, isDevelopment: false));

        Assert.Contains("no es válida", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("no-es-una-uri-de-mongodb", exception.Message, StringComparison.Ordinal);
    }

    private static MongoDbOptions CreateOptions(string connectionString) =>
        new()
        {
            ConnectionString = connectionString,
            DatabaseName = "unihome_test"
        };
}
