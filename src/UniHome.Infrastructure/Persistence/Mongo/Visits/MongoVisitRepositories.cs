using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using UniHome.Application.Identity.Exceptions;
using UniHome.Application.Visits.Abstractions;
using UniHome.Domain.Visits;

namespace UniHome.Infrastructure.Persistence.Mongo.Visits;

[ExcludeFromCodeCoverage]
internal sealed class MongoVisitScheduleRepository : IVisitScheduleRepository
{
    private readonly MongoDbClientProvider _clientProvider;
    private readonly ILogger<MongoVisitScheduleRepository> _logger;

    public MongoVisitScheduleRepository(
        MongoDbClientProvider clientProvider,
        ILogger<MongoVisitScheduleRepository> logger)
    {
        _clientProvider = clientProvider;
        _logger = logger;
    }

    public async Task<LandlordVisitSchedule?> FindAsync(
        Guid landlordAccountId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
            var document = await collection
                .Find(Builders<VisitScheduleDocument>.Filter.Eq(item => item.Id, Key(landlordAccountId)))
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            return document is null ? null : ToDomain(document);
        }
        catch (MongoException exception)
        {
            MongoVisitLogging.LogFailure(_logger, exception);
            throw new StorageUnavailableException();
        }
    }

    public async Task SaveAsync(LandlordVisitSchedule schedule, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schedule);

        try
        {
            var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
            await collection
                .ReplaceOneAsync(
                    Builders<VisitScheduleDocument>.Filter.Eq(item => item.Id, Key(schedule.LandlordAccountId)),
                    ToDocument(schedule),
                    new ReplaceOptions { IsUpsert = true },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MongoException exception)
        {
            MongoVisitLogging.LogFailure(_logger, exception);
            throw new StorageUnavailableException();
        }
    }

    private async Task<IMongoCollection<VisitScheduleDocument>> GetCollectionAsync(CancellationToken cancellationToken)
    {
        if (!_clientProvider.IsConfigured)
        {
            throw new StorageUnavailableException();
        }

        var collection = _clientProvider
            .GetDatabase()
            .GetCollection<VisitScheduleDocument>(MongoVisitsSchema.SchedulesCollection);
        await MongoIdentitySchemaGuard.EnsureAsync(collection, cancellationToken).ConfigureAwait(false);
        return collection;
    }

    private static string Key(Guid id) => id.ToString("N", CultureInfo.InvariantCulture);

    private static VisitScheduleDocument ToDocument(LandlordVisitSchedule schedule) =>
        new()
        {
            Id = Key(schedule.LandlordAccountId),
            SlotsByDay = schedule.SlotsByDay.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.ToList(),
                StringComparer.Ordinal),
            UpdatedAt = (schedule.UpdatedAt ?? DateTimeOffset.UtcNow).UtcDateTime
        };

    private static LandlordVisitSchedule ToDomain(VisitScheduleDocument document)
    {
        var hours = new Dictionary<DayOfWeek, IReadOnlyList<int>>();

        foreach (var (code, slots) in document.SlotsByDay)
        {
            if (!VisitCalendar.TryParseWeekday(code, out var day))
            {
                continue;
            }

            hours[day] = slots
                .Select(slot => VisitCalendar.TryParseSlot(slot, out var hour) ? hour : -1)
                .Where(hour => hour >= 0)
                .ToArray();
        }

        return LandlordVisitSchedule.Restore(
            Guid.ParseExact(document.Id, "N"),
            hours,
            new DateTimeOffset(DateTime.SpecifyKind(document.UpdatedAt, DateTimeKind.Utc)));
    }
}

[ExcludeFromCodeCoverage]
internal sealed class MongoVisitRequestRepository : IVisitRequestRepository
{
    private static readonly FilterDefinitionBuilder<VisitRequestDocument> Filter =
        Builders<VisitRequestDocument>.Filter;

    private readonly MongoDbClientProvider _clientProvider;
    private readonly ILogger<MongoVisitRequestRepository> _logger;

    public MongoVisitRequestRepository(
        MongoDbClientProvider clientProvider,
        ILogger<MongoVisitRequestRepository> logger)
    {
        _clientProvider = clientProvider;
        _logger = logger;
    }

    public async Task<bool> TryAddAsync(VisitRequest visit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(visit);

        try
        {
            var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
            await collection.InsertOneAsync(ToDocument(visit), cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            // ux_visitas_arrendador_fecha_hora_activa: otra visita activa ganó el turno.
            return false;
        }
        catch (MongoException exception)
        {
            MongoVisitLogging.LogFailure(_logger, exception);
            throw new StorageUnavailableException();
        }
    }

    public async Task<VisitRequest?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
            var document = await collection
                .Find(Filter.Eq(item => item.Id, Key(id)))
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            return document is null ? null : ToDomain(document);
        }
        catch (MongoException exception)
        {
            MongoVisitLogging.LogFailure(_logger, exception);
            throw new StorageUnavailableException();
        }
    }

    public async Task<bool> TryUpdateStatusAsync(
        VisitRequest visit,
        VisitStatus expectedStatus,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(visit);

        try
        {
            var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
            var result = await collection
                .UpdateOneAsync(
                    Filter.Eq(item => item.Id, Key(visit.Id)) &
                    Filter.Eq(item => item.Status, expectedStatus.ToString()),
                    Builders<VisitRequestDocument>.Update
                        .Set(item => item.Status, visit.Status.ToString())
                        .Set(item => item.Active, visit.IsActive)
                        .Set(item => item.Reason, visit.CancelReason)
                        .Set(item => item.UpdatedAt, visit.UpdatedAt.UtcDateTime),
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            return result.ModifiedCount == 1;
        }
        catch (MongoException exception)
        {
            MongoVisitLogging.LogFailure(_logger, exception);
            throw new StorageUnavailableException();
        }
    }

    public async Task<long> CountPendingByStudentAsync(
        Guid studentAccountId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
            return await collection
                .CountDocumentsAsync(
                    Filter.Eq(item => item.StudentAccountId, Key(studentAccountId)) &
                    Filter.Eq(item => item.Status, nameof(VisitStatus.Pendiente)),
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MongoException exception)
        {
            MongoVisitLogging.LogFailure(_logger, exception);
            throw new StorageUnavailableException();
        }
    }

    public async Task<IReadOnlyList<VisitSlotKey>> ListActiveSlotsAsync(
        Guid landlordAccountId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
            var documents = await collection
                .Find(
                    Filter.Eq(item => item.LandlordAccountId, Key(landlordAccountId)) &
                    Filter.Eq(item => item.Active, true) &
                    Filter.Gte(item => item.Date, VisitCalendar.FormatDate(from)) &
                    Filter.Lte(item => item.Date, VisitCalendar.FormatDate(to)))
                .Project(Builders<VisitRequestDocument>.Projection
                    .Include(item => item.Date)
                    .Include(item => item.Hour))
                .As<VisitRequestDocument>()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var slots = new List<VisitSlotKey>(documents.Count);

            foreach (var document in documents)
            {
                if (VisitCalendar.TryParseDate(document.Date, out var date) &&
                    VisitCalendar.TryParseSlot(document.Hour, out var hour))
                {
                    slots.Add(new VisitSlotKey(date, hour));
                }
            }

            return slots;
        }
        catch (MongoException exception)
        {
            MongoVisitLogging.LogFailure(_logger, exception);
            throw new StorageUnavailableException();
        }
    }

    public async Task<IReadOnlyList<VisitRequest>> ListAsync(
        Guid accountId,
        VisitListRole role,
        VisitCursor? after,
        int limit,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
            var filter = role == VisitListRole.Arrendador
                ? Filter.Eq(item => item.LandlordAccountId, Key(accountId))
                : Filter.Eq(item => item.StudentAccountId, Key(accountId));

            if (after is not null)
            {
                var createdAt = after.CreatedAt.UtcDateTime;
                filter &= Filter.Lt(item => item.CreatedAt, createdAt) |
                          (Filter.Eq(item => item.CreatedAt, createdAt) &
                           Filter.Lt(item => item.Id, Key(after.Id)));
            }

            var documents = await collection
                .Find(filter)
                .Sort(Builders<VisitRequestDocument>.Sort
                    .Descending(item => item.CreatedAt)
                    .Descending(item => item.Id))
                .Limit(limit)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return documents.Select(ToDomain).ToArray();
        }
        catch (MongoException exception)
        {
            MongoVisitLogging.LogFailure(_logger, exception);
            throw new StorageUnavailableException();
        }
    }

    public async Task<long> CancelActiveForAccountAsync(
        Guid accountId,
        string reason,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        try
        {
            var collection = await GetCollectionAsync(cancellationToken).ConfigureAwait(false);
            var key = Key(accountId);
            var result = await collection
                .UpdateManyAsync(
                    (Filter.Eq(item => item.StudentAccountId, key) |
                     Filter.Eq(item => item.LandlordAccountId, key)) &
                    Filter.Eq(item => item.Active, true),
                    Builders<VisitRequestDocument>.Update
                        .Set(item => item.Status, nameof(VisitStatus.Cancelada))
                        .Set(item => item.Active, false)
                        .Set(item => item.Reason, reason)
                        .Set(item => item.UpdatedAt, now.UtcDateTime),
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            return result.ModifiedCount;
        }
        catch (MongoException exception)
        {
            MongoVisitLogging.LogFailure(_logger, exception);
            throw new StorageUnavailableException();
        }
    }

    private async Task<IMongoCollection<VisitRequestDocument>> GetCollectionAsync(CancellationToken cancellationToken)
    {
        if (!_clientProvider.IsConfigured)
        {
            throw new StorageUnavailableException();
        }

        var collection = _clientProvider
            .GetDatabase()
            .GetCollection<VisitRequestDocument>(MongoVisitsSchema.VisitsCollection);
        await MongoIdentitySchemaGuard.EnsureAsync(collection, cancellationToken).ConfigureAwait(false);
        return collection;
    }

    private static string Key(Guid id) => id.ToString("N", CultureInfo.InvariantCulture);

    private static VisitRequestDocument ToDocument(VisitRequest visit) =>
        new()
        {
            Id = Key(visit.Id),
            UnitId = Key(visit.UnitId),
            LandlordAccountId = Key(visit.LandlordAccountId),
            StudentAccountId = Key(visit.StudentAccountId),
            Date = VisitCalendar.FormatDate(visit.Date),
            Hour = visit.Time,
            StartUtc = visit.StartUtc.UtcDateTime,
            Note = visit.Note,
            Status = visit.Status.ToString(),
            Active = visit.IsActive,
            Reason = visit.CancelReason,
            CreatedAt = visit.CreatedAt.UtcDateTime,
            UpdatedAt = visit.UpdatedAt.UtcDateTime
        };

    private static VisitRequest ToDomain(VisitRequestDocument document)
    {
        _ = VisitCalendar.TryParseDate(document.Date, out var date);
        _ = VisitCalendar.TryParseSlot(document.Hour, out var hour);

        return VisitRequest.Restore(
            Guid.ParseExact(document.Id, "N"),
            Guid.ParseExact(document.UnitId, "N"),
            Guid.ParseExact(document.LandlordAccountId, "N"),
            Guid.ParseExact(document.StudentAccountId, "N"),
            date,
            hour,
            document.Note,
            Enum.Parse<VisitStatus>(document.Status),
            document.Reason,
            new DateTimeOffset(DateTime.SpecifyKind(document.CreatedAt, DateTimeKind.Utc)),
            new DateTimeOffset(DateTime.SpecifyKind(document.UpdatedAt, DateTimeKind.Utc)));
    }
}

internal static class MongoVisitLogging
{
    public static void LogFailure(ILogger logger, MongoException exception) =>
        logger.LogWarning(
            "La operación de visitas en MongoDB falló. Tipo={ExceptionType} TraceId={TraceId}",
            exception.GetType().FullName,
            Activity.Current?.Id);
}
