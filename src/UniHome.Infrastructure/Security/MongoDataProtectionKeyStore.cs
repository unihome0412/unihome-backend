using System.Diagnostics;
using Microsoft.Extensions.Logging;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;
using UniHome.Infrastructure.Persistence.Mongo;

namespace UniHome.Infrastructure.Security;

/// <summary>
/// Key ring de Data Protection en una colección de sistema de MongoDB. El
/// <c>_id</c> es el nombre amigable de la clave, por lo que MongoDB ya garantiza
/// unicidad sin un índice adicional. La colección se crea en el primer upsert;
/// no se ejecuta DDL ni se modifica el esquema de negocio al arrancar.
/// </summary>
internal sealed class MongoDataProtectionKeyStore : IDataProtectionKeyStore
{
    public const string CollectionName = "data_protection_keys";

    private readonly MongoDbClientProvider _clientProvider;
    private readonly ILogger<MongoDataProtectionKeyStore> _logger;

    public MongoDataProtectionKeyStore(
        MongoDbClientProvider clientProvider,
        ILogger<MongoDataProtectionKeyStore> logger)
    {
        _clientProvider = clientProvider;
        _logger = logger;
    }

    public bool IsAvailable => _clientProvider.IsConfigured;

    public IReadOnlyList<StoredDataProtectionKey> ReadAll() =>
        ReadAllAsync().GetAwaiter().GetResult();

    public void Upsert(StoredDataProtectionKey key) =>
        UpsertAsync(key).GetAwaiter().GetResult();

    private async Task<IReadOnlyList<StoredDataProtectionKey>> ReadAllAsync()
    {
        try
        {
            var collection = await GetCollectionAsync().ConfigureAwait(false);
            var documents = await collection
                .Find(FilterDefinition<DataProtectionKeyDocument>.Empty)
                .ToListAsync()
                .ConfigureAwait(false);

            return documents
                .Select(document => new StoredDataProtectionKey(
                    document.Id,
                    document.Ciphertext,
                    document.Nonce,
                    document.Tag,
                    document.KeyVersion))
                .ToArray();
        }
        catch (MongoException exception)
        {
            LogFailure(exception);
            throw new InvalidOperationException(
                "No se pudo leer el key ring compartido de Data Protection.");
        }
    }

    private async Task UpsertAsync(StoredDataProtectionKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(key.FriendlyName);

        try
        {
            var collection = await GetCollectionAsync().ConfigureAwait(false);
            var document = new DataProtectionKeyDocument
            {
                Id = key.FriendlyName,
                Ciphertext = key.Ciphertext,
                Nonce = key.Nonce,
                Tag = key.Tag,
                KeyVersion = key.KeyVersion,
                UpdatedAtUtc = DateTime.UtcNow
            };

            await collection
                .ReplaceOneAsync(
                    Builders<DataProtectionKeyDocument>.Filter.Eq(
                        item => item.Id,
                        key.FriendlyName),
                    document,
                    new ReplaceOptions { IsUpsert = true })
                .ConfigureAwait(false);
        }
        catch (MongoException exception)
        {
            LogFailure(exception);
            throw new InvalidOperationException(
                "No se pudo persistir el key ring compartido de Data Protection.");
        }
    }

    private async Task<IMongoCollection<DataProtectionKeyDocument>> GetCollectionAsync()
    {
        if (!_clientProvider.IsConfigured)
        {
            throw new InvalidOperationException(
                "MongoDB no está configurado para el key ring compartido de Data Protection.");
        }

        var collection = _clientProvider
            .GetDatabase()
            .GetCollection<DataProtectionKeyDocument>(CollectionName);

        // La colección la crea M16-001; el guard falla cerrado si la migración
        // no está aplicada. La API no ejecuta DDL en caliente.
        await MongoIdentitySchemaGuard
            .EnsureAsync(collection)
            .ConfigureAwait(false);

        return collection;
    }

    private void LogFailure(MongoException exception)
    {
        _logger.LogWarning(
            "La operación del key ring de Data Protection falló. Tipo={ExceptionType} TraceId={TraceId}",
            exception.GetType().FullName,
            Activity.Current?.Id);
    }

    [BsonIgnoreExtraElements]
    private sealed class DataProtectionKeyDocument
    {
        [BsonId]
        public string Id { get; set; } = string.Empty;

        [BsonElement("ciphertext")]
        public string Ciphertext { get; set; } = string.Empty;

        [BsonElement("nonce")]
        public string Nonce { get; set; } = string.Empty;

        [BsonElement("tag")]
        public string Tag { get; set; } = string.Empty;

        [BsonElement("keyVersion")]
        public int KeyVersion { get; set; }

        [BsonElement("updatedAt")]
        public DateTime UpdatedAtUtc { get; set; }
    }
}
