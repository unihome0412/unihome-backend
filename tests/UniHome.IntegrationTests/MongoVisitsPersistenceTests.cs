using System.Text;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using UniHome.Application.Visits.Abstractions;
using UniHome.Domain.Visits;
using UniHome.Infrastructure.Persistence.Mongo.Migrations;
using UniHome.Infrastructure.Persistence.Mongo.Visits;
using UniHome.IntegrationTests.TestSupport;

namespace UniHome.IntegrationTests;

/// <summary>
/// Pruebas reales y opt-in de M15 contra MongoDB: exigen M15-001 aplicada
/// (nunca la aplican), usan cuentas aleatorias y borran solo sus documentos.
/// Cubren lo que los dobles en memoria no pueden garantizar: el índice único
/// parcial bajo concurrencia real y el validador <c>$jsonSchema</c>.
/// </summary>
public sealed class MongoVisitsPersistenceTests
{
    private static readonly DateOnly Date = new(2030, 1, 10);
    private static readonly DateTimeOffset Now = new(2029, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [MongoIntegrationFact]
    public async Task M15_DebeEstarAplicadaSinEscriturasPendientes()
    {
        using var client = MongoIntegrationEnvironment.CreateClient();
        var database = MongoIntegrationEnvironment.GetDatabase(client);
        var migration = new MongoMigrationRunner(database, MongoVisitsMigration.Definition);

        Assert.Empty((await migration.PlanAsync()).Writes);
    }

    [MongoIntegrationFact]
    public async Task SolicitudesSimultaneasAlMismoTurnoDelArrendador_SoloUnaSeInserta()
    {
        using var factory = new MongoBackedApiFactory();
        var repository = factory.Services.GetRequiredService<IVisitRequestRepository>();
        var landlord = Guid.NewGuid();
        var created = new List<Guid>();

        try
        {
            // Ocho estudiantes, ocho unidades distintas del mismo arrendador,
            // misma fecha y hora, al mismo tiempo.
            var visits = Enumerable.Range(0, 8)
                .Select(_ => VisitRequest.Create(Guid.NewGuid(), landlord, Guid.NewGuid(), Date, 18, null, Now))
                .ToArray();
            created.AddRange(visits.Select(visit => visit.Id));

            var results = await Task.WhenAll(visits.Select(visit => Task.Run(() => repository.TryAddAsync(visit))));

            Assert.Equal(1, results.Count(inserted => inserted));
            var slots = await repository.ListActiveSlotsAsync(landlord, Date, Date);
            Assert.Equal(new VisitSlotKey(Date, 18), Assert.Single(slots));

            // Cancelar libera el turno: la misma combinación vuelve a aceptarse.
            var winner = visits[Array.IndexOf(results, true)];
            var stored = (await repository.FindByIdAsync(winner.Id))!;
            Assert.Equal(
                VisitTransitionResult.Applied,
                stored.Transition(VisitActor.Estudiante, VisitStatus.Cancelada, "Ya no puedo", Now));
            Assert.True(await repository.TryUpdateStatusAsync(stored, VisitStatus.Pendiente));
            Assert.False(await repository.TryUpdateStatusAsync(stored, VisitStatus.Pendiente));

            var again = VisitRequest.Create(Guid.NewGuid(), landlord, Guid.NewGuid(), Date, 18, null, Now);
            created.Add(again.Id);
            Assert.True(await repository.TryAddAsync(again));

            // Otro arrendador en el mismo turno no choca.
            var otherLandlord = VisitRequest.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Date, 18, null, Now);
            created.Add(otherLandlord.Id);
            Assert.True(await repository.TryAddAsync(otherLandlord));
        }
        finally
        {
            await DeleteVisitsAsync(created);
        }
    }

    [MongoIntegrationFact]
    public async Task Repositorio_ListaConCursorCuentaPendientesYCancelaEnCascada()
    {
        using var factory = new MongoBackedApiFactory();
        var repository = factory.Services.GetRequiredService<IVisitRequestRepository>();
        var landlord = Guid.NewGuid();
        var student = Guid.NewGuid();
        var visits = Enumerable.Range(0, 3)
            .Select(index => VisitRequest.Create(
                Guid.NewGuid(), landlord, student, Date, 9 + index, $"nota {index}", Now.AddMinutes(index)))
            .ToArray();

        try
        {
            foreach (var visit in visits)
            {
                Assert.True(await repository.TryAddAsync(visit));
            }

            Assert.Equal(3, await repository.CountPendingByStudentAsync(student));

            var first = await repository.ListAsync(student, VisitListRole.Estudiante, null, 2);
            var cursor = new VisitCursor(first[^1].CreatedAt, first[^1].Id);
            var second = await repository.ListAsync(student, VisitListRole.Estudiante, cursor, 2);
            Assert.Equal([visits[2].Id, visits[1].Id], first.Select(visit => visit.Id));
            Assert.Equal([visits[0].Id], second.Select(visit => visit.Id));
            Assert.Equal(3, (await repository.ListAsync(landlord, VisitListRole.Arrendador, null, 10)).Count);
            Assert.Empty(await repository.ListAsync(landlord, VisitListRole.Estudiante, null, 10));

            Assert.Equal(3, await repository.CancelActiveForAccountAsync(landlord, "Cuenta no disponible", Now));
            Assert.Empty(await repository.ListActiveSlotsAsync(landlord, Date, Date));
            Assert.Equal(0, await repository.CountPendingByStudentAsync(student));
        }
        finally
        {
            await DeleteVisitsAsync(visits.Select(visit => visit.Id));
        }
    }

    [MongoIntegrationFact]
    public async Task Validador_RechazaTurnoFueraDeRangoYActivaIncoherente()
    {
        using var client = MongoIntegrationEnvironment.CreateClient();
        var collection = MongoIntegrationEnvironment.GetDatabase(client)
            .GetCollection<BsonDocument>(MongoVisitsSchema.VisitsCollection);
        var ids = new List<string>();

        BsonDocument Document(string hour, string status, bool active)
        {
            var id = Guid.NewGuid().ToString("N");
            ids.Add(id);
            return new BsonDocument
            {
                ["_id"] = id,
                ["unitId"] = Guid.NewGuid().ToString("N"),
                ["arrendadorId"] = Guid.NewGuid().ToString("N"),
                ["estudianteId"] = Guid.NewGuid().ToString("N"),
                ["fechaIso"] = "2030-01-10",
                ["hora"] = hour,
                ["inicioUtc"] = DateTime.UtcNow,
                ["nota"] = BsonNull.Value,
                ["estado"] = status,
                ["activa"] = active,
                ["motivo"] = BsonNull.Value,
                ["creadoEn"] = DateTime.UtcNow,
                ["actualizadoEn"] = DateTime.UtcNow
            };
        }

        try
        {
            await collection.InsertOneAsync(Document("18:00", "Pendiente", true));

            await Assert.ThrowsAsync<MongoWriteException>(() =>
                collection.InsertOneAsync(Document("19:00", "Pendiente", true)));
            await Assert.ThrowsAsync<MongoWriteException>(() =>
                collection.InsertOneAsync(Document("08:00", "Pendiente", true)));
            await Assert.ThrowsAsync<MongoWriteException>(() =>
                collection.InsertOneAsync(Document("10:00", "Cancelada", true)));
            await Assert.ThrowsAsync<MongoWriteException>(() =>
                collection.InsertOneAsync(Document("10:00", "Confirmada", false)));
            await Assert.ThrowsAsync<MongoWriteException>(() =>
                collection.InsertOneAsync(Document("10:00", "Otro", false)));
        }
        finally
        {
            await collection.DeleteManyAsync(Builders<BsonDocument>.Filter.In("_id", ids));
        }
    }

    [MongoIntegrationFact]
    public async Task Horario_GuardaYLeeDiasConAcentoAunqueLleguenEnNfd()
    {
        using var factory = new MongoBackedApiFactory();
        var repository = factory.Services.GetRequiredService<IVisitScheduleRepository>();
        var landlord = Guid.NewGuid();
        var slotsByDay = new Dictionary<string, IReadOnlyList<string?>?>(StringComparer.Ordinal)
        {
            ["Mié".Normalize(NormalizationForm.FormD)] = ["09:00", "18:00"],
            ["Sáb"] = ["10:00"]
        };

        try
        {
            await repository.SaveAsync(LandlordVisitSchedule.Create(landlord, null, null, slotsByDay, Now));
            var stored = await repository.FindAsync(landlord);

            Assert.NotNull(stored);
            Assert.Equal(["Mié", "Sáb"], stored!.Days);
            Assert.True(stored.Allows(DayOfWeek.Wednesday, 18));
            Assert.True(stored.Allows(DayOfWeek.Saturday, 10));
        }
        finally
        {
            using var client = MongoIntegrationEnvironment.CreateClient();
            await MongoIntegrationEnvironment.GetDatabase(client)
                .GetCollection<BsonDocument>(MongoVisitsSchema.SchedulesCollection)
                .DeleteOneAsync(new BsonDocument("_id", landlord.ToString("N")));
        }
    }

    private static async Task DeleteVisitsAsync(IEnumerable<Guid> ids)
    {
        using var client = MongoIntegrationEnvironment.CreateClient();
        await MongoIntegrationEnvironment.GetDatabase(client)
            .GetCollection<BsonDocument>(MongoVisitsSchema.VisitsCollection)
            .DeleteManyAsync(Builders<BsonDocument>.Filter.In("_id", ids.Select(id => id.ToString("N"))));
    }
}
