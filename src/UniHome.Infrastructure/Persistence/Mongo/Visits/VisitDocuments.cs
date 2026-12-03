using MongoDB.Bson.Serialization.Attributes;

namespace UniHome.Infrastructure.Persistence.Mongo.Visits;

[BsonIgnoreExtraElements]
public sealed class VisitScheduleDocument
{
    /// <summary>Id del arrendador ("N").</summary>
    [BsonId]
    public string Id { get; set; } = string.Empty;

    /// <summary>Código de día (NFC) → turnos "HH:00" ordenados.</summary>
    [BsonElement(MongoVisitsSchema.SlotsByDayField)]
    public Dictionary<string, List<string>> SlotsByDay { get; set; } = new(StringComparer.Ordinal);

    [BsonElement(MongoVisitsSchema.ScheduleUpdatedAtField)]
    public DateTime UpdatedAt { get; set; }
}

[BsonIgnoreExtraElements]
public sealed class VisitRequestDocument
{
    [BsonId]
    public string Id { get; set; } = string.Empty;

    [BsonElement(MongoVisitsSchema.UnitField)]
    public string UnitId { get; set; } = string.Empty;

    [BsonElement(MongoVisitsSchema.LandlordField)]
    public string LandlordAccountId { get; set; } = string.Empty;

    [BsonElement(MongoVisitsSchema.StudentField)]
    public string StudentAccountId { get; set; } = string.Empty;

    [BsonElement(MongoVisitsSchema.DateField)]
    public string Date { get; set; } = string.Empty;

    [BsonElement(MongoVisitsSchema.HourField)]
    public string Hour { get; set; } = string.Empty;

    [BsonElement(MongoVisitsSchema.StartUtcField)]
    public DateTime StartUtc { get; set; }

    [BsonElement(MongoVisitsSchema.NoteField)]
    public string? Note { get; set; }

    [BsonElement(MongoVisitsSchema.StatusField)]
    public string Status { get; set; } = string.Empty;

    [BsonElement(MongoVisitsSchema.ActiveField)]
    public bool Active { get; set; }

    [BsonElement(MongoVisitsSchema.ReasonField)]
    public string? Reason { get; set; }

    [BsonElement(MongoVisitsSchema.CreatedAtField)]
    public DateTime CreatedAt { get; set; }

    [BsonElement(MongoVisitsSchema.UpdatedAtField)]
    public DateTime UpdatedAt { get; set; }
}
