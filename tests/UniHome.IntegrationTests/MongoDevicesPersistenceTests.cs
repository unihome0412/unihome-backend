using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using UniHome.Application.Devices.Abstractions;
using UniHome.Domain.Devices;
using UniHome.Infrastructure.Persistence.Mongo.Devices;
using UniHome.Infrastructure.Persistence.Mongo.Migrations;
using UniHome.IntegrationTests.TestSupport;

namespace UniHome.IntegrationTests;

/// <summary>
/// Prueba real y opt-in de M14 contra MongoDB: exige M14-001 aplicada, usa una
/// base aislada y elimina solo sus documentos. Con la factory Mongo el push está
/// apagado (configuración limpia), así que nunca se llama a Expo.
/// </summary>
public sealed class MongoDevicesPersistenceTests
{
    [MongoIntegrationFact]
    public async Task FlujoM14_DebePersistirReasignarYBorrarTokensPush()
    {
        using var client = MongoIntegrationEnvironment.CreateClient();
        var database = MongoIntegrationEnvironment.GetDatabase(client);
        var migration = new MongoMigrationRunner(database, MongoDevicesMigration.Definition);
        Assert.Empty((await migration.PlanAsync()).Writes);

        var firstAccount = Guid.NewGuid();
        var secondAccount = Guid.NewGuid();
        var shared = $"ExponentPushToken[{Guid.NewGuid():N}]";
        var other = $"ExponentPushToken[{Guid.NewGuid():N}]";
        var collection = database.GetCollection<BsonDocument>(MongoDevicesSchema.PushTokensCollection);

        using var factory = new MongoBackedApiFactory();
        var repository = factory.Services.GetRequiredService<IDevicePushTokenRepository>();
        var now = DateTimeOffset.UtcNow;

        try
        {
            await repository.UpsertAsync(DevicePushToken.Create(shared, firstAccount, PushPlatform.Android, now));
            await repository.UpsertAsync(DevicePushToken.Create(other, firstAccount, PushPlatform.Ios, now.AddMinutes(1)));

            var firstTokens = await repository.ListByAccountAsync(firstAccount);
            Assert.Equal([other, shared], firstTokens.Select(item => item.Token));

            // Mismo teléfono con otra cuenta: se reasigna, no se duplica.
            await repository.UpsertAsync(DevicePushToken.Create(shared, secondAccount, PushPlatform.Android, now.AddMinutes(2)));
            Assert.Equal(1, await collection.CountDocumentsAsync(new BsonDocument("_id", shared)));
            Assert.Equal([shared], (await repository.ListByAccountAsync(secondAccount)).Select(item => item.Token));
            Assert.Equal([other], (await repository.ListByAccountAsync(firstAccount)).Select(item => item.Token));

            // Una cuenta no puede borrar el token de otra.
            await repository.RemoveAsync(firstAccount, shared);
            Assert.Single(await repository.ListByAccountAsync(secondAccount));

            await repository.RemoveAllForAccountAsync(firstAccount);
            Assert.Empty(await repository.ListByAccountAsync(firstAccount));

            await repository.RemoveTokensAsync([shared]);
            Assert.Empty(await repository.ListByAccountAsync(secondAccount));
        }
        finally
        {
            await collection.DeleteManyAsync(
                Builders<BsonDocument>.Filter.In("_id", new[] { shared, other }));
        }
    }
}
