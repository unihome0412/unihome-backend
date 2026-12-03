using MongoDB.Bson;
using UniHome.Domain.Visits;
using UniHome.Infrastructure.Persistence.Mongo.Migrations;

namespace UniHome.Infrastructure.Persistence.Mongo.Visits;

/// <summary>
/// Migración M15-001: horarios y solicitudes de visita. Crea
/// <c>horarios_visita</c> (un documento por arrendador) y <c>visitas</c>, ambas
/// con validador <c>$jsonSchema</c>, y en <c>visitas</c> el índice único
/// parcial que impide dos visitas activas del mismo arrendador en la misma
/// fecha y hora. Las fechas se guardan en UTC (<c>inicioUtc</c>, <c>creadoEn</c>,
/// <c>actualizadoEn</c>); <c>fechaIso</c> y <c>hora</c> son la fecha y hora
/// locales de America/Mexico_City que eligió el estudiante.
/// </summary>
public static class MongoVisitsMigration
{
    public const string Version = "M15-001";
    public const string Name = "Visitas M15";
    public const string Description =
        "Crea horarios_visita y visitas con validador $jsonSchema; en visitas, índice único parcial " +
        "por arrendador, fecha y hora sobre visitas activas e índices de listado por estudiante y arrendador.";

    private const string SlotPattern = "^(09|1[0-8]):00$";
    private const string DatePattern = "^[0-9]{4}-[0-9]{2}-[0-9]{2}$";

    // Igual que en M13: los validadores van antes que Definition, porque la
    // inicialización estática corre en orden textual.
    private static MongoValidatorDefinition ScheduleValidator { get; } = new(BuildScheduleValidator());

    private static MongoValidatorDefinition VisitValidator { get; } = new(BuildVisitValidator());

    public static IReadOnlyList<MongoCollectionDefinition> Collections { get; } =
    [
        new(MongoVisitsSchema.SchedulesCollection, [], ScheduleValidator),
        new(
            MongoVisitsSchema.VisitsCollection,
            [
                new(
                    MongoVisitsSchema.ActiveSlotUniqueIndex,
                    [
                        new(MongoVisitsSchema.LandlordField, 1),
                        new(MongoVisitsSchema.DateField, 1),
                        new(MongoVisitsSchema.HourField, 1)
                    ],
                    unique: true,
                    partialFilterExpression: new BsonDocument(MongoVisitsSchema.ActiveField, true)),
                new(
                    MongoVisitsSchema.StudentCreatedIndex,
                    [
                        new(MongoVisitsSchema.StudentField, 1),
                        new(MongoVisitsSchema.CreatedAtField, -1),
                        new("_id", -1)
                    ]),
                new(
                    MongoVisitsSchema.LandlordCreatedIndex,
                    [
                        new(MongoVisitsSchema.LandlordField, 1),
                        new(MongoVisitsSchema.CreatedAtField, -1),
                        new("_id", -1)
                    ])
            ],
            VisitValidator)
    ];

    public static MongoMigrationDefinition Definition { get; } = new(
        Version,
        Name,
        Description,
        Collections);

    private static BsonDocument BuildScheduleValidator()
    {
        var dayProperties = new BsonDocument();

        foreach (var code in VisitCalendar.WeekdayCodes)
        {
            dayProperties.Add(code, new BsonDocument
            {
                { "bsonType", "array" },
                { "maxItems", VisitCalendar.SlotCount },
                { "uniqueItems", true },
                { "items", new BsonDocument { { "bsonType", "string" }, { "pattern", SlotPattern } } }
            });
        }

        return new BsonDocument("$jsonSchema", new BsonDocument
        {
            { "bsonType", "object" },
            {
                "required",
                new BsonArray { "_id", MongoVisitsSchema.SlotsByDayField, MongoVisitsSchema.ScheduleUpdatedAtField }
            },
            {
                "properties", new BsonDocument
                {
                    { "_id", new BsonDocument("bsonType", "string") },
                    {
                        MongoVisitsSchema.SlotsByDayField, new BsonDocument
                        {
                            { "bsonType", "object" },
                            { "additionalProperties", false },
                            { "properties", dayProperties }
                        }
                    },
                    { MongoVisitsSchema.ScheduleUpdatedAtField, new BsonDocument("bsonType", "date") }
                }
            }
        });
    }

    private static BsonDocument BuildVisitValidator()
    {
        static BsonArray Statuses(params VisitStatus[] statuses) =>
            new(statuses.Select(status => status.ToString()));

        return new BsonDocument("$jsonSchema", new BsonDocument
        {
            { "bsonType", "object" },
            {
                "required", new BsonArray
                {
                    "_id",
                    MongoVisitsSchema.UnitField,
                    MongoVisitsSchema.LandlordField,
                    MongoVisitsSchema.StudentField,
                    MongoVisitsSchema.DateField,
                    MongoVisitsSchema.HourField,
                    MongoVisitsSchema.StartUtcField,
                    MongoVisitsSchema.StatusField,
                    MongoVisitsSchema.ActiveField,
                    MongoVisitsSchema.CreatedAtField,
                    MongoVisitsSchema.UpdatedAtField
                }
            },
            {
                "properties", new BsonDocument
                {
                    { "_id", new BsonDocument("bsonType", "string") },
                    { MongoVisitsSchema.UnitField, new BsonDocument("bsonType", "string") },
                    { MongoVisitsSchema.LandlordField, new BsonDocument("bsonType", "string") },
                    { MongoVisitsSchema.StudentField, new BsonDocument("bsonType", "string") },
                    {
                        MongoVisitsSchema.DateField,
                        new BsonDocument { { "bsonType", "string" }, { "pattern", DatePattern } }
                    },
                    {
                        MongoVisitsSchema.HourField,
                        new BsonDocument { { "bsonType", "string" }, { "pattern", SlotPattern } }
                    },
                    { MongoVisitsSchema.StartUtcField, new BsonDocument("bsonType", "date") },
                    {
                        MongoVisitsSchema.NoteField, new BsonDocument
                        {
                            { "bsonType", new BsonArray { "string", "null" } },
                            { "maxLength", VisitRequest.MaxNoteLength }
                        }
                    },
                    {
                        MongoVisitsSchema.StatusField, new BsonDocument
                        {
                            { "bsonType", "string" },
                            {
                                "enum", Statuses(
                                    VisitStatus.Pendiente, VisitStatus.Confirmada,
                                    VisitStatus.Rechazada, VisitStatus.Cancelada)
                            }
                        }
                    },
                    { MongoVisitsSchema.ActiveField, new BsonDocument("bsonType", "bool") },
                    {
                        MongoVisitsSchema.ReasonField, new BsonDocument
                        {
                            { "bsonType", new BsonArray { "string", "null" } },
                            { "maxLength", VisitRequest.MaxReasonLength }
                        }
                    },
                    { MongoVisitsSchema.CreatedAtField, new BsonDocument("bsonType", "date") },
                    { MongoVisitsSchema.UpdatedAtField, new BsonDocument("bsonType", "date") }
                }
            },
            {
                // activa debe coincidir con el estado: el índice único parcial
                // depende de que una visita Rechazada o Cancelada nunca quede activa.
                "oneOf", new BsonArray
                {
                    new BsonDocument("properties", new BsonDocument
                    {
                        {
                            MongoVisitsSchema.StatusField,
                            new BsonDocument("enum", Statuses(VisitStatus.Pendiente, VisitStatus.Confirmada))
                        },
                        { MongoVisitsSchema.ActiveField, new BsonDocument("enum", new BsonArray { true }) }
                    }),
                    new BsonDocument("properties", new BsonDocument
                    {
                        {
                            MongoVisitsSchema.StatusField,
                            new BsonDocument("enum", Statuses(VisitStatus.Rechazada, VisitStatus.Cancelada))
                        },
                        { MongoVisitsSchema.ActiveField, new BsonDocument("enum", new BsonArray { false }) }
                    })
                }
            }
        });
    }
}
