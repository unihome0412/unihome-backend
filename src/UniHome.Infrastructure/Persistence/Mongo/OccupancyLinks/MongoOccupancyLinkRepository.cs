using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using UniHome.Application.Identity.Exceptions;
using UniHome.Application.OccupancyLinks.Abstractions;
using UniHome.Domain.OccupancyLinks;

namespace UniHome.Infrastructure.Persistence.Mongo.OccupancyLinks;

[ExcludeFromCodeCoverage]
internal sealed class MongoOccupancyLinkRepository : IOccupancyLinkRepository
{
    private const int DuplicateKeyCode = 11000;

    private readonly MongoDbClientProvider _clientProvider;
    private readonly ILogger<MongoOccupancyLinkRepository> _logger;

    public MongoOccupancyLinkRepository(
        MongoDbClientProvider clientProvider,
        ILogger<MongoOccupancyLinkRepository> logger)
    {
        _clientProvider = clientProvider;
        _logger = logger;
    }

    public async Task<OccupancyLink?> FindAsync(
        Guid tenantAccountId,
        Guid unitId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
            var document = await collection
                .Find(Builders<OccupancyLinkDocument>.Filter.Eq(
                    item => item.Id,
                    BuildId(tenantAccountId, unitId)))
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            return document is null ? null : ToDomain(document);
        }
        catch (MongoException exception)
        {
            LogStorageFailure(exception);
            throw new StorageUnavailableException();
        }
    }

    public async Task<bool> TryActivateAsync(
        OccupancyLink link,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(link);

        if (link.Status != OccupancyStatus.Activo)
        {
            throw new ArgumentException("El vínculo a activar debe estar activo.", nameof(link));
        }

        try
        {
            var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
            var id = BuildId(link.TenantAccountId, link.UnitId);
            var filter = Builders<OccupancyLinkDocument>.Filter.And(
                Builders<OccupancyLinkDocument>.Filter.Eq(item => item.Id, id),
                Builders<OccupancyLinkDocument>.Filter.Ne(
                    item => item.Status,
                    OccupancyStatus.Activo.ToString()));
            var update = Builders<OccupancyLinkDocument>.Update
                .Set(document => document.Status, OccupancyStatus.Activo.ToString())
                .Set(document => document.JoinedAt, link.JoinedAt.UtcDateTime)
                .Unset(document => document.EndedAt)
                .Unset(document => document.EndedReason);

            // Reactivación de un vínculo previo: solo gana quien encuentra el
            // documento todavía inactivo. Un vínculo ya activo no se reescribe.
            var reactivated = await collection
                .UpdateOneAsync(filter, update, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (reactivated.ModifiedCount == 1)
            {
                return true;
            }

            // Vínculo nuevo. La unicidad nativa de _id evita duplicados; el
            // perdedor recibe duplicate key y compensa liberando su reserva.
            try
            {
                await collection
                    .InsertOneAsync(ToDocument(link), cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                return true;
            }
            catch (MongoWriteException exception) when (exception.WriteError?.Code == DuplicateKeyCode)
            {
                return false;
            }
        }
        catch (MongoException exception)
        {
            LogStorageFailure(exception);
            throw new StorageUnavailableException();
        }
    }

    public async Task<bool> TryEndActiveAsync(
        Guid tenantAccountId,
        Guid unitId,
        OccupancyEndReason reason,
        DateTimeOffset endedAt,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
            var filter = Builders<OccupancyLinkDocument>.Filter.And(
                Builders<OccupancyLinkDocument>.Filter.Eq(
                    item => item.Id,
                    BuildId(tenantAccountId, unitId)),
                Builders<OccupancyLinkDocument>.Filter.Eq(
                    item => item.Status,
                    OccupancyStatus.Activo.ToString()));
            var update = Builders<OccupancyLinkDocument>.Update
                .Set(document => document.Status, OccupancyStatus.Finalizado.ToString())
                .Set(document => document.EndedAt, endedAt.UtcDateTime)
                .Set(document => document.EndedReason, reason.ToString());

            var ended = await collection
                .UpdateOneAsync(filter, update, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            return ended.ModifiedCount == 1;
        }
        catch (MongoException exception)
        {
            LogStorageFailure(exception);
            throw new StorageUnavailableException();
        }
    }

    public async Task<IReadOnlyList<OccupancyLink>> ListActiveByUnitAsync(
        Guid unitId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
            var documents = await collection
                .Find(ActiveFilter(Builders<OccupancyLinkDocument>.Filter.Eq(
                    item => item.UnitId,
                    unitId.ToString("N", CultureInfo.InvariantCulture))))
                .Sort(Builders<OccupancyLinkDocument>.Sort.Ascending(item => item.JoinedAt))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return documents.Select(ToDomain).ToArray();
        }
        catch (MongoException exception)
        {
            LogStorageFailure(exception);
            throw new StorageUnavailableException();
        }
    }

    public async Task<IReadOnlyList<OccupancyLink>> ListActiveByTenantAsync(
        Guid tenantAccountId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
            var documents = await collection
                .Find(ActiveFilter(Builders<OccupancyLinkDocument>.Filter.Eq(
                    item => item.TenantAccountId,
                    tenantAccountId.ToString("N", CultureInfo.InvariantCulture))))
                .Sort(Builders<OccupancyLinkDocument>.Sort.Ascending(item => item.JoinedAt))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return documents.Select(ToDomain).ToArray();
        }
        catch (MongoException exception)
        {
            LogStorageFailure(exception);
            throw new StorageUnavailableException();
        }
    }

    public async Task<bool> HasActiveLinkAsync(
        Guid tenantAccountId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
            var count = await collection
                .CountDocumentsAsync(
                    ActiveFilter(Builders<OccupancyLinkDocument>.Filter.Eq(
                        item => item.TenantAccountId,
                        tenantAccountId.ToString("N", CultureInfo.InvariantCulture))),
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            return count > 0;
        }
        catch (MongoException exception)
        {
            LogStorageFailure(exception);
            throw new StorageUnavailableException();
        }
    }

    private static FilterDefinition<OccupancyLinkDocument> ActiveFilter(
        FilterDefinition<OccupancyLinkDocument> scope) =>
        Builders<OccupancyLinkDocument>.Filter.And(
            scope,
            Builders<OccupancyLinkDocument>.Filter.Eq(
                item => item.Status,
                OccupancyStatus.Activo.ToString()));

    private static string BuildId(Guid tenantAccountId, Guid unitId) =>
        $"{tenantAccountId:N}:{unitId:N}";

    private async Task<IMongoCollection<OccupancyLinkDocument>> GetCollectionAsync(
        CancellationToken cancellationToken)
    {
        if (!_clientProvider.IsConfigured)
        {
            throw new StorageUnavailableException();
        }

        var collection = _clientProvider
            .GetDatabase()
            .GetCollection<OccupancyLinkDocument>(MongoOccupancySchema.LinksCollection);
        await MongoIdentitySchemaGuard.EnsureAsync(collection, cancellationToken).ConfigureAwait(false);
        return collection;
    }

    private static OccupancyLinkDocument ToDocument(OccupancyLink link) =>
        new()
        {
            Id = BuildId(link.TenantAccountId, link.UnitId),
            TenantAccountId = link.TenantAccountId.ToString("N", CultureInfo.InvariantCulture),
            UnitId = link.UnitId.ToString("N", CultureInfo.InvariantCulture),
            Status = link.Status.ToString(),
            JoinedAt = link.JoinedAt.UtcDateTime,
            EndedAt = link.EndedAt?.UtcDateTime,
            EndedReason = link.EndedReason?.ToString()
        };

    private static OccupancyLink ToDomain(OccupancyLinkDocument document) =>
        OccupancyLink.Restore(
            Guid.ParseExact(document.TenantAccountId, "N"),
            Guid.ParseExact(document.UnitId, "N"),
            Enum.Parse<OccupancyStatus>(document.Status),
            new DateTimeOffset(DateTime.SpecifyKind(document.JoinedAt, DateTimeKind.Utc)),
            document.EndedAt is null
                ? null
                : new DateTimeOffset(DateTime.SpecifyKind(document.EndedAt.Value, DateTimeKind.Utc)),
            document.EndedReason is null
                ? null
                : Enum.Parse<OccupancyEndReason>(document.EndedReason));

    private void LogStorageFailure(MongoException exception)
    {
        _logger.LogWarning(
            "La operación de ocupación en MongoDB falló. Tipo={ExceptionType} TraceId={TraceId}",
            exception.GetType().FullName,
            Activity.Current?.Id);
    }
}
