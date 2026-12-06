using MongoDB.Bson;
using MongoDB.Driver;
using UniHome.Application.Identity.Exceptions;
using UniHome.Infrastructure.Persistence.Mongo.AdminAudit;
using UniHome.Infrastructure.Persistence.Mongo.Chat;
using UniHome.Infrastructure.Persistence.Mongo.Devices;
using UniHome.Infrastructure.Persistence.Mongo.Migrations;
using UniHome.Infrastructure.Persistence.Mongo.Exploration;
using UniHome.Infrastructure.Persistence.Mongo.Notifications;
using UniHome.Infrastructure.Persistence.Mongo.OccupancyLinks;
using UniHome.Infrastructure.Persistence.Mongo.PasswordResets;
using UniHome.Infrastructure.Persistence.Mongo.Publications;
using UniHome.Infrastructure.Persistence.Mongo.Rentals;
using UniHome.Infrastructure.Persistence.Mongo.Reparaciones;
using UniHome.Infrastructure.Persistence.Mongo.Universities;
using UniHome.Infrastructure.Persistence.Mongo.Verification;
using UniHome.Infrastructure.Persistence.Mongo.Visits;

namespace UniHome.Infrastructure.Persistence.Mongo;

/// <summary>
/// Fail-closed sin DDL ni caché: verifica índices antes de utilizar cada colección
/// operativa (identidad, recuperación y universidades). La identidad de ejecución
/// necesita listIndexes, no createIndex/createCollection.
/// Las lecturas de autorización por <c>_id</c> son la excepción deliberada: no
/// dependen de índices secundarios y validan los campos de seguridad en
/// <see cref="MongoAccessStateMapper"/>; las escrituras, rotaciones y readiness
/// siguen ejecutando este guard.
/// </summary>
internal static class MongoIdentitySchemaGuard
{
    private static readonly MongoCollectionDefinition[] Definitions =
    [
        .. MongoIdentityMigration.Definition.Collections,
        MongoPasswordResetIndexes.Definition,
        MongoUniversityIndexes.Definition,
        .. MongoPublicationIndexes.Definitions,
        MongoExplorationIndexes.Definition,
        .. MongoVerificationIndexes.Definitions,
        .. MongoOccupancyIndexes.Definitions,
        .. MongoChatIndexes.Definitions,
        .. MongoRentalsIndexes.Definitions,
        .. MongoNotificationsIndexes.Definitions,
        .. MongoReparacionesIndexes.Definitions,
        .. MongoAdminAuditMigration.Definition.Collections,
        .. MongoDevicesMigration.Collections,
        .. MongoVisitsMigration.Collections,
        .. MongoDataProtectionMigration.Collections
    ];

    public static async Task EnsureAsync<TDocument>(
        IMongoCollection<TDocument> collection,
        CancellationToken cancellationToken = default)
    {
        var collectionName = collection.CollectionNamespace.CollectionName;
        var definition = Definitions.SingleOrDefault(item => item.Name == collectionName)
            ?? throw new StorageUnavailableException();

        using var cursor = await collection.Indexes.ListAsync(cancellationToken).ConfigureAwait(false);
        var indexes = new List<BsonDocument>();
        while (await cursor.MoveNextAsync(cancellationToken).ConfigureAwait(false))
        {
            indexes.AddRange(cursor.Current);
        }

        var inspection = MongoIndexCatalog.Inspect(definition, indexes);
        if (inspection.Missing.Count > 0 || inspection.Issues.Count > 0)
        {
            throw new StorageUnavailableException();
        }
    }
}
