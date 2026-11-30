using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using UniHome.Application.AdminAudit.Abstractions;
using UniHome.Application.Identity.Exceptions;
using UniHome.Domain.AdminAudit;

namespace UniHome.Infrastructure.Persistence.Mongo.AdminAudit;

[ExcludeFromCodeCoverage]
internal sealed class MongoAdminAuditRepository : IAdminAuditRepository
{
    private readonly MongoDbClientProvider _clientProvider;
    private readonly ILogger<MongoAdminAuditRepository> _logger;

    public MongoAdminAuditRepository(
        MongoDbClientProvider clientProvider,
        ILogger<MongoAdminAuditRepository> logger)
    {
        _clientProvider = clientProvider;
        _logger = logger;
    }

    public async Task AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        try
        {
            var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
            await collection
                .InsertOneAsync(ToDocument(entry), cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // A diferencia de los demás repositorios, nunca se relanza: la
            // bitácora jamás debe bloquear ni revertir la acción administrativa
            // que ya se completó (suspender, reactivar, editar, eliminar).
            // No se registran los ids de cuenta en el mensaje (mismo criterio
            // que LogStorageFailure en los demás repositorios): el TraceId ya
            // permite cruzar con la telemetría completa de la petición.
            _logger.LogError(
                exception,
                "No se pudo registrar la bitácora de auditoría administrativa. TraceId={TraceId}",
                entry.TraceId);
        }
    }

    private async Task<IMongoCollection<AdminAuditDocument>> GetCollectionAsync(
        CancellationToken cancellationToken)
    {
        if (!_clientProvider.IsConfigured)
        {
            throw new StorageUnavailableException();
        }

        var collection = _clientProvider
            .GetDatabase()
            .GetCollection<AdminAuditDocument>(MongoAdminAuditSchema.Collection);
        await MongoIdentitySchemaGuard.EnsureAsync(collection, cancellationToken).ConfigureAwait(false);
        return collection;
    }

    private static AdminAuditDocument ToDocument(AdminAuditEntry entry) =>
        new()
        {
            Id = entry.Id.ToString("N", CultureInfo.InvariantCulture),
            ActorAccountId = entry.ActorAccountId.ToString("N", CultureInfo.InvariantCulture),
            Action = entry.Action.ToString(),
            TargetAccountId = entry.TargetAccountId.ToString("N", CultureInfo.InvariantCulture),
            Detail = entry.Detail,
            TraceId = entry.TraceId,
            CreatedAt = entry.CreatedAt.UtcDateTime
        };
}
