using MongoDB.Bson;
using UniHome.Infrastructure.Persistence.Mongo;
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
using UniHome.Infrastructure.Security;

namespace UniHome.UnitTests.Infrastructure;

public sealed class MongoMigrationRegistryTests
{
    [Fact]
    public void RegistroPorDefecto_DebeContenerM01AM16EnOrden()
    {
        var registry = MongoMigrationRegistry.Default;

        Assert.Equal(
            [
                MongoIdentityMigration.Version,
                MongoPasswordResetMigration.Version,
                MongoUniversityMigration.Version,
                MongoPublicationMigration.Version,
                MongoVerificationMigration.Version,
                MongoExplorationMigration.Version,
                MongoChatMigration.Version,
                MongoOccupancyMigration.Version,
                MongoRentalsMigration.Version,
                MongoReparacionesMigration.Version,
                MongoNotificationsMigration.Version,
                MongoAdminAuditMigration.Version,
                MongoDevicesMigration.Version,
                MongoVisitsMigration.Version,
                MongoDataProtectionMigration.Version
            ],
            registry.Migrations.Select(migration => migration.Version));
        Assert.Equal(MongoIdentityMigration.Definition.Checksum, registry.Migrations[0].Checksum);
        Assert.Equal(MongoPasswordResetMigration.Definition.Checksum, registry.Migrations[1].Checksum);
        Assert.Equal(MongoUniversityMigration.Definition.Checksum, registry.Migrations[2].Checksum);
        Assert.Equal(MongoPublicationMigration.Definition.Checksum, registry.Migrations[3].Checksum);
        Assert.Equal(MongoVerificationMigration.Definition.Checksum, registry.Migrations[4].Checksum);
        Assert.Equal(MongoExplorationMigration.Definition.Checksum, registry.Migrations[5].Checksum);
        Assert.Equal(MongoChatMigration.Definition.Checksum, registry.Migrations[6].Checksum);
        Assert.Equal(MongoOccupancyMigration.Definition.Checksum, registry.Migrations[7].Checksum);
        Assert.Equal(MongoRentalsMigration.Definition.Checksum, registry.Migrations[8].Checksum);
        Assert.Equal(MongoReparacionesMigration.Definition.Checksum, registry.Migrations[9].Checksum);
        Assert.Equal(MongoNotificationsMigration.Definition.Checksum, registry.Migrations[10].Checksum);
        Assert.Equal(MongoAdminAuditMigration.Definition.Checksum, registry.Migrations[11].Checksum);
        Assert.Equal(MongoDevicesMigration.Definition.Checksum, registry.Migrations[12].Checksum);
        Assert.Equal(MongoVisitsMigration.Definition.Checksum, registry.Migrations[13].Checksum);
        Assert.Equal(MongoDataProtectionMigration.Definition.Checksum, registry.Migrations[14].Checksum);
        Assert.Contains(MongoIdentitySchema.AccountsCollection, registry.ManagedCollections);
        Assert.Contains(MongoIdentitySchema.AccountRecoveryCollection, registry.ManagedCollections);
        Assert.Contains(MongoUniversitySchema.Collection, registry.ManagedCollections);
        Assert.Contains(MongoPublicationSchema.PropertiesCollection, registry.ManagedCollections);
        Assert.Contains(MongoPublicationSchema.UnitsCollection, registry.ManagedCollections);
        Assert.Contains(MongoPublicationSchema.TermsCollection, registry.ManagedCollections);
        Assert.Contains(MongoVerificationSchema.ExpedientesCollection, registry.ManagedCollections);
        Assert.Contains(MongoVerificationSchema.DocumentsCollection, registry.ManagedCollections);
        Assert.Contains(MongoVerificationSchema.AuditCollection, registry.ManagedCollections);
        Assert.Contains(MongoExplorationSchema.FavoritesCollection, registry.ManagedCollections);
        Assert.Contains(MongoChatSchema.ConversationsCollection, registry.ManagedCollections);
        Assert.Contains(MongoChatSchema.MessagesCollection, registry.ManagedCollections);
        Assert.Contains(MongoOccupancySchema.LinksCollection, registry.ManagedCollections);
        Assert.Contains(MongoOccupancySchema.InvitationsCollection, registry.ManagedCollections);
        Assert.Contains(MongoRentalsSchema.RentPeriodsCollection, registry.ManagedCollections);
        Assert.Contains(MongoRentalsSchema.PaymentsCollection, registry.ManagedCollections);
        Assert.Contains(MongoNotificationsSchema.NotificationsCollection, registry.ManagedCollections);
        Assert.Contains(MongoReparacionesSchema.ReparacionesCollection, registry.ManagedCollections);
        Assert.Contains(MongoAdminAuditSchema.Collection, registry.ManagedCollections);
        Assert.Contains(MongoDevicesSchema.PushTokensCollection, registry.ManagedCollections);
        Assert.Contains(MongoVisitsSchema.SchedulesCollection, registry.ManagedCollections);
        Assert.Contains(MongoVisitsSchema.VisitsCollection, registry.ManagedCollections);
        Assert.Contains(MongoDataProtectionKeyStore.CollectionName, registry.ManagedCollections);
    }

    [Fact]
    public void M14_DebeCrearSoloDispositivosPushConIndicePorCuentaYFecha()
    {
        var migration = MongoDevicesMigration.Definition;

        Assert.Equal("M14-001", migration.Version);
        var collection = Assert.Single(migration.Collections);
        Assert.Equal("dispositivos_push", collection.Name);
        Assert.Null(collection.Validator);
        var index = Assert.Single(collection.Indexes);
        Assert.Equal(MongoDevicesSchema.AccountUpdatedAtIndex, index.Name);
        Assert.False(index.Unique);
        Assert.Equal(
            [("accountId", 1), ("actualizadoEn", -1)],
            index.Fields.Select(field => (field.Name, field.Direction)));
    }

    [Fact]
    public void M16_DebeCrearSoloLaColeccionDelKeyRingSinIndicesNiValidador()
    {
        var migration = MongoDataProtectionMigration.Definition;

        Assert.Equal("M16-001", migration.Version);
        var collection = Assert.Single(migration.Collections);
        Assert.Equal(MongoDataProtectionKeyStore.CollectionName, collection.Name);
        Assert.Empty(collection.Indexes);
        Assert.Null(collection.Validator);
    }

    [Fact]
    public void M15_DebeCrearHorariosYVisitasConValidadorEIndiceUnicoParcial()
    {
        var migration = MongoVisitsMigration.Definition;

        Assert.Equal("M15-001", migration.Version);
        Assert.Equal(
            ["horarios_visita", "visitas"],
            migration.Collections.Select(collection => collection.Name));
        Assert.All(migration.Collections, collection =>
        {
            Assert.NotNull(collection.Validator);
            Assert.Equal(MongoValidatorDefinition.StrictLevel, collection.Validator!.ValidationLevel);
            Assert.Equal(MongoValidatorDefinition.ErrorAction, collection.Validator.ValidationAction);
        });

        var schedules = migration.Collections[0];
        Assert.Empty(schedules.Indexes);

        var visits = migration.Collections[1];
        Assert.Equal(3, visits.Indexes.Count);

        var unique = Assert.Single(visits.Indexes, index => index.Unique);
        Assert.Equal(MongoVisitsSchema.ActiveSlotUniqueIndex, unique.Name);
        Assert.Equal(
            [("arrendadorId", 1), ("fechaIso", 1), ("hora", 1)],
            unique.Fields.Select(field => (field.Name, field.Direction)));
        Assert.Equal(new BsonDocument("activa", true), unique.PartialFilterExpression);
        Assert.All(visits.Indexes.Where(index => !index.Unique), index => Assert.Null(index.PartialFilterExpression));

        Assert.Equal(
            [("estudianteId", 1), ("creadoEn", -1), ("_id", -1)],
            visits.Indexes.Single(index => index.Name == MongoVisitsSchema.StudentCreatedIndex)
                .Fields.Select(field => (field.Name, field.Direction)));
        Assert.Equal(
            [("arrendadorId", 1), ("creadoEn", -1), ("_id", -1)],
            visits.Indexes.Single(index => index.Name == MongoVisitsSchema.LandlordCreatedIndex)
                .Fields.Select(field => (field.Name, field.Direction)));
    }

    [Fact]
    public void M15_ValidadorDeVisitas_DebeExigirTurnosDe0900A1800YActivaCoherente()
    {
        var validator = MongoVisitsMigration.Collections[1].Validator!.Filter.ToJson();

        Assert.Contains("^(09|1[0-8]):00$", validator, StringComparison.Ordinal);
        Assert.Contains("\"oneOf\"", validator, StringComparison.Ordinal);
        Assert.Contains("\"maxLength\" : 300", validator, StringComparison.Ordinal);
        Assert.Contains("\"maxLength\" : 120", validator, StringComparison.Ordinal);
    }

    [Fact]
    public void IndicesSinFiltroParcial_ConservanLaFormaDelChecksumAnterior()
    {
        // Agregar el soporte de filtro parcial no debe tocar ningún checksum
        // previo: todos los índices de M01…M14 siguen sin filtro.
        Assert.All(
            MongoMigrationRegistry.Default.Migrations
                .Where(migration => migration.Version != MongoVisitsMigration.Version)
                .SelectMany(migration => migration.Collections)
                .SelectMany(collection => collection.Indexes),
            index => Assert.Null(index.PartialFilterExpression));
    }

    [Fact]
    public void M13_DebeDeclararElValidadorJsonSchema()
    {
        // Regresión del bug real detectado al correr esta migración contra un
        // Mongo local: Definition se declaraba antes que Validator en el
        // archivo fuente, y la inicialización estática de C# en orden textual
        // capturaba null. Se corrigió reordenando los miembros; esta prueba
        // evita que alguien vuelva a introducir el mismo orden por accidente.
        var collection = Assert.Single(MongoAdminAuditMigration.Definition.Collections);

        Assert.NotNull(collection.Validator);
        Assert.Equal(MongoValidatorDefinition.StrictLevel, collection.Validator!.ValidationLevel);
        Assert.Equal(MongoValidatorDefinition.ErrorAction, collection.Validator.ValidationAction);
    }

    [Fact]
    public void MigracionesPublicadas_DebenConservarSuChecksum()
    {
        // El ledger de cualquier entorno (incluida la base de verificación de
        // Atlas) rechaza la migración si el checksum cambia. Estos valores son
        // la referencia contractual de M01-001...M07-001 y solo pueden cambiar
        // publicando una versión nueva, nunca reescribiendo una existente.
        var expected = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["M01-001"] = "6FE8415A25A62BFA8C2A6D2F12C591B6645FF388D69E1B5260298B940E08CC4D",
            ["M01-002"] = "C36167BBDB93A2A00BC1FB5140B01E2276B0F90078F96EE7187A28F0C2B45031",
            ["M03-001"] = "559FC5D2CB1F4307C5A12CE7A753DEEAE147C456C02C186A16DFF547D979CD44",
            ["M05-001"] = "190A17E494DE79980C9A7819E0B0A1145CD44177B8B99A9093368125889356D5",
            ["M06-001"] = "A4C76265FC753CAEF0EA0EE971063F1B8483696339A58FC53E8111665C35A33A",
            ["M07-001"] = "003D4CC39CCB6ACC6E44C8762AEEBD60C417A08C03ABA35B2AE585392F38887E",
            ["M08-001"] = "6AA8900080A8F0F4F12D56A7CD49CD31B6A145A9E067F9D306A7D14A7AFEFA66",
            ["M09-001"] = "097B741234F5DF9DF0F53E611BDF3C1D0D41F23197CF6466FEE6825707DCA237",
            ["M10-001"] = "41D877A8CB04A72A5D5C5C2F24EFEB22332D09E647D523919B90672B98AEE9C0",
            ["M12-001"] = "7D5024EA255550A1FEB797AF3398B125BB7C336BABA5E20D71513EABB39CC875",
            // M11-001 se introduce en este sprint (Sprint 8): todavía no está
            // publicada en ningún entorno, así que se referencia en vivo en
            // vez de fijar un literal (igual que M08-001...M12-001 en el
            // commit que las introdujo).
            [MongoReparacionesMigration.Version] = MongoReparacionesMigration.Definition.Checksum,
            // M13-001 (bitácora de auditoría, Bloque 4): misma situación,
            // tampoco está publicada aún.
            [MongoAdminAuditMigration.Version] = MongoAdminAuditMigration.Definition.Checksum,
            // M14-001 (tokens push): nueva, sin publicar en ningún entorno.
            [MongoDevicesMigration.Version] = MongoDevicesMigration.Definition.Checksum,
            // M15-001 (visitas): nueva, sin publicar en ningún entorno.
            [MongoVisitsMigration.Version] = MongoVisitsMigration.Definition.Checksum,
            // M16-001 (key ring de Data Protection): nueva, sin publicar aún.
            [MongoDataProtectionMigration.Version] = MongoDataProtectionMigration.Definition.Checksum
        };

        Assert.Equal(
            expected,
            MongoMigrationRegistry.Default.Migrations.ToDictionary(
                migration => migration.Version,
                migration => migration.Checksum,
                StringComparer.Ordinal));
    }

    [Fact]
    public void M07_DebeCrearSoloFavoritosConSusDosIndices()
    {
        var migration = MongoExplorationMigration.Definition;

        var collection = Assert.Single(migration.Collections);
        Assert.Equal(MongoExplorationSchema.FavoritesCollection, collection.Name);
        Assert.Equal(2, collection.Indexes.Count);

        var unique = Assert.Single(
            collection.Indexes,
            index => index.Name == MongoExplorationSchema.FavoriteUniqueIndex);
        Assert.True(unique.Unique);
        Assert.Equal(
            [
                MongoExplorationSchema.FavoriteAccountField,
                MongoExplorationSchema.FavoriteUnitField
            ],
            unique.Fields.Select(field => field.Name));

        var byAccount = Assert.Single(
            collection.Indexes,
            index => index.Name == MongoExplorationSchema.FavoriteAccountIndex);
        Assert.False(byAccount.Unique);
        Assert.Equal(
            [
                MongoExplorationSchema.FavoriteAccountField,
                MongoExplorationSchema.FavoriteCreatedAtField
            ],
            byAccount.Fields.Select(field => field.Name));
        Assert.Equal(-1, byAccount.Fields[1].Direction);
    }

    [Fact]
    public void M10_DebeCrearRentasYPagosConSusIndices()
    {
        var migration = MongoRentalsMigration.Definition;

        Assert.Equal(2, migration.Collections.Count);

        var rentPeriods = Assert.Single(
            migration.Collections,
            collection => collection.Name == MongoRentalsSchema.RentPeriodsCollection);
        var uniqueIndex = Assert.Single(rentPeriods.Indexes);
        Assert.Equal(MongoRentalsSchema.RentPeriodUniqueIndex, uniqueIndex.Name);
        Assert.True(uniqueIndex.Unique);
        Assert.Equal(
            [MongoRentalsSchema.RentPeriodUnitField, MongoRentalsSchema.RentPeriodPeriodoField],
            uniqueIndex.Fields.Select(field => field.Name));

        var payments = Assert.Single(
            migration.Collections,
            collection => collection.Name == MongoRentalsSchema.PaymentsCollection);
        var paymentIndex = Assert.Single(payments.Indexes);
        Assert.Equal(MongoRentalsSchema.PaymentPeriodTenantIndex, paymentIndex.Name);
        Assert.False(paymentIndex.Unique);
        Assert.Equal(
            [MongoRentalsSchema.PaymentRentPeriodField, MongoRentalsSchema.PaymentTenantField],
            paymentIndex.Fields.Select(field => field.Name));
    }

    [Fact]
    public void M12_DebeCrearNotificacionesConSuIndice()
    {
        var migration = MongoNotificationsMigration.Definition;

        var collection = Assert.Single(migration.Collections);
        Assert.Equal(MongoNotificationsSchema.NotificationsCollection, collection.Name);
        var index = Assert.Single(collection.Indexes);
        Assert.Equal(MongoNotificationsSchema.RecipientIndex, index.Name);
        Assert.False(index.Unique);
        Assert.Equal(
            [MongoNotificationsSchema.RecipientField],
            index.Fields.Select(field => field.Name));
    }

    [Fact]
    public void Versiones_Duplicadas_DebenRechazarse()
    {
        var first = CreateMigration("M01-001", "cuentas");
        var second = CreateMigration("M01-001", "sesiones_refresh");

        Assert.Throws<ArgumentException>(() => new MongoMigrationRegistry([first, second]));
    }

    [Fact]
    public void Coleccion_CompartidaEntreMigraciones_DebeRechazarse()
    {
        var first = CreateMigration("M01-001", "cuentas");
        var second = CreateMigration("M02-001", "cuentas");

        Assert.Throws<ArgumentException>(() => new MongoMigrationRegistry([first, second]));
    }

    [Fact]
    public void ColeccionDelLedger_DebeEstarReservada()
    {
        var migration = CreateMigration("M02-001", MongoIdentitySchema.MigrationLedgerCollection);

        Assert.Throws<ArgumentException>(() => new MongoMigrationRegistry([migration]));
    }

    [Fact]
    public void Registro_DebeOrdenarPorVersionYNoPorEntrada()
    {
        var later = CreateMigration("M02-001", "coleccion_b");
        var earlier = CreateMigration("M01-001", "coleccion_a");

        var registry = new MongoMigrationRegistry([later, earlier]);

        Assert.Equal(["M01-001", "M02-001"], registry.Migrations.Select(item => item.Version));
        Assert.Equal("M01-001", registry.GetUpTo("M02-001")[0].Version);
    }

    [Fact]
    public void Checksum_Divergente_DebeDetectarse()
    {
        var registry = new MongoMigrationRegistry([CreateMigration("M01-001", "cuentas")]);

        Assert.Throws<MongoMigrationDivergenceException>(() =>
            registry.EnsureLedgerChecksum("M01-001", "00"));
    }

    [Fact]
    public void Version_NoRegistrada_DebeRechazarse()
    {
        Assert.Throws<MongoMigrationRegistryException>(() =>
            MongoMigrationRegistry.Default.GetRequired("M99-001"));
    }

    private static MongoMigrationDefinition CreateMigration(string version, string collectionName) =>
        new(
            version,
            $"Migración {version}",
            "Prueba",
            [
                new MongoCollectionDefinition(
                    collectionName,
                    [
                        new MongoIndexDefinition(
                            $"ix_{collectionName}",
                            [new MongoIndexField("_id", 1)])
                    ])
            ]);
}
