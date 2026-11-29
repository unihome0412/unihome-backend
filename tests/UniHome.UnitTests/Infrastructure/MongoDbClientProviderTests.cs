using Microsoft.Extensions.Options;
using MongoDB.Driver;
using UniHome.Infrastructure.Configuration;
using UniHome.Infrastructure.Persistence.Mongo;

namespace UniHome.UnitTests.Infrastructure;

public sealed class MongoDbClientProviderTests
{
    [Fact]
    public void Settings_FuerzanLecturaDelPrimario()
    {
        var provider = CreateProvider("mongodb://localhost:27017");

        var settings = provider.CreateSettings();

        Assert.Equal(ReadPreferenceMode.Primary, settings.ReadPreference.ReadPreferenceMode);
    }

    [Fact]
    public void Settings_NoSobrescribenElWriteConcernDelConnectionString()
    {
        var provider = CreateProvider(
            "mongodb://localhost:27017/?w=majority&journal=true&wtimeoutMS=5000");

        var settings = provider.CreateSettings();

        Assert.Equal("majority", settings.WriteConcern.W.ToString());
        Assert.True(settings.WriteConcern.Journal);
        Assert.Equal(TimeSpan.FromSeconds(5), settings.WriteConcern.WTimeout);
    }

    [Fact]
    public void Settings_SinWriteConcernExplicito_NoInventanMayoria()
    {
        var provider = CreateProvider("mongodb://localhost:27017");

        var settings = provider.CreateSettings();

        // El cliente no fija majority; MongoWriteConcernGuard lo exige fuera
        // de Development antes de permitir el arranque.
        Assert.Null(settings.WriteConcern.W);
        Assert.Null(settings.WriteConcern.Journal);
        Assert.False(MongoDbClientProvider.HasDurableWriteConcern(settings));
    }

    [Theory]
    [InlineData("mongodb://localhost:27017/?w=majority", true)]
    [InlineData("mongodb://localhost:27017/?w=majority&journal=true", true)]
    [InlineData("mongodb://localhost:27017/?w=majority&journal=false", false)]
    [InlineData("mongodb://localhost:27017/?w=1", false)]
    [InlineData("mongodb://localhost:27017", false)]
    public void HasDurableWriteConcern_SoloAceptaMayoriaSinJournalDesactivado(
        string connectionString,
        bool expected)
    {
        var provider = CreateProvider(connectionString);
        var settings = provider.CreateSettings();

        Assert.Equal(expected, MongoDbClientProvider.HasDurableWriteConcern(settings));
    }

    private static MongoDbClientProvider CreateProvider(string connectionString) =>
        new(Options.Create(new MongoDbOptions
        {
            ConnectionString = connectionString,
            DatabaseName = "unihome_test"
        }));
}
