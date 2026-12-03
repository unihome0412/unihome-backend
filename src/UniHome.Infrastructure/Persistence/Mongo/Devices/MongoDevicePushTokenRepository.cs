using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using UniHome.Application.Devices.Abstractions;
using UniHome.Application.Identity.Exceptions;
using UniHome.Domain.Devices;

namespace UniHome.Infrastructure.Persistence.Mongo.Devices;

[ExcludeFromCodeCoverage]
internal sealed class MongoDevicePushTokenRepository : IDevicePushTokenRepository
{
    private readonly MongoDbClientProvider _clientProvider;
    private readonly ILogger<MongoDevicePushTokenRepository> _logger;

    public MongoDevicePushTokenRepository(
        MongoDbClientProvider clientProvider,
        ILogger<MongoDevicePushTokenRepository> logger)
    {
        _clientProvider = clientProvider;
        _logger = logger;
    }

    public Task UpsertAsync(DevicePushToken pushToken, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pushToken);

        return ExecuteAsync(
            collection => collection.ReplaceOneAsync(
                Builders<DevicePushTokenDocument>.Filter.Eq(item => item.Token, pushToken.Token),
                ToDocument(pushToken),
                new ReplaceOptions { IsUpsert = true },
                cancellationToken),
            cancellationToken);
    }

    public Task RemoveAsync(Guid accountId, string token, CancellationToken cancellationToken = default)
    {
        var filter = Builders<DevicePushTokenDocument>.Filter.And(
            Builders<DevicePushTokenDocument>.Filter.Eq(item => item.Token, token),
            Builders<DevicePushTokenDocument>.Filter.Eq(item => item.AccountId, FormatId(accountId)));

        return ExecuteAsync(
            collection => collection.DeleteOneAsync(filter, cancellationToken),
            cancellationToken);
    }

    public Task RemoveAllForAccountAsync(Guid accountId, CancellationToken cancellationToken = default) =>
        ExecuteAsync(
            collection => collection.DeleteManyAsync(
                Builders<DevicePushTokenDocument>.Filter.Eq(item => item.AccountId, FormatId(accountId)),
                cancellationToken),
            cancellationToken);

    public Task RemoveTokensAsync(IReadOnlyCollection<string> tokens, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tokens);

        if (tokens.Count == 0)
        {
            return Task.CompletedTask;
        }

        return ExecuteAsync(
            collection => collection.DeleteManyAsync(
                Builders<DevicePushTokenDocument>.Filter.In(item => item.Token, tokens),
                cancellationToken),
            cancellationToken);
    }

    public async Task<IReadOnlyList<DevicePushToken>> ListByAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<DevicePushToken> result = [];

        await ExecuteAsync(
                async collection =>
                {
                    var documents = await collection
                        .Find(Builders<DevicePushTokenDocument>.Filter.Eq(
                            item => item.AccountId,
                            FormatId(accountId)))
                        .Sort(Builders<DevicePushTokenDocument>.Sort.Descending(item => item.UpdatedAt))
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);
                    result = documents.Select(ToDomain).ToArray();
                },
                cancellationToken)
            .ConfigureAwait(false);

        return result;
    }

    private async Task ExecuteAsync(
        Func<IMongoCollection<DevicePushTokenDocument>, Task> operation,
        CancellationToken cancellationToken)
    {
        try
        {
            var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
            await operation(collection).ConfigureAwait(false);
        }
        catch (MongoException exception)
        {
            _logger.LogWarning(
                "La operación de tokens push en MongoDB falló. Tipo={ExceptionType} TraceId={TraceId}",
                exception.GetType().FullName,
                Activity.Current?.Id);
            throw new StorageUnavailableException();
        }
    }

    private async Task<IMongoCollection<DevicePushTokenDocument>> GetCollectionAsync(
        CancellationToken cancellationToken)
    {
        if (!_clientProvider.IsConfigured)
        {
            throw new StorageUnavailableException();
        }

        var collection = _clientProvider
            .GetDatabase()
            .GetCollection<DevicePushTokenDocument>(MongoDevicesSchema.PushTokensCollection);
        await MongoIdentitySchemaGuard.EnsureAsync(collection, cancellationToken).ConfigureAwait(false);
        return collection;
    }

    private static string FormatId(Guid id) => id.ToString("N", CultureInfo.InvariantCulture);

    private static DevicePushTokenDocument ToDocument(DevicePushToken pushToken) =>
        new()
        {
            Token = pushToken.Token,
            AccountId = FormatId(pushToken.AccountId),
            Platform = pushToken.Platform.ToString(),
            UpdatedAt = pushToken.UpdatedAt.UtcDateTime
        };

    private static DevicePushToken ToDomain(DevicePushTokenDocument document) =>
        DevicePushToken.Restore(
            document.Token,
            Guid.ParseExact(document.AccountId, "N"),
            Enum.Parse<PushPlatform>(document.Platform),
            new DateTimeOffset(DateTime.SpecifyKind(document.UpdatedAt, DateTimeKind.Utc)));
}
