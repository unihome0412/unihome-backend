using MongoDB.Bson.Serialization.Attributes;

namespace UniHome.Infrastructure.Persistence.Mongo.AdminAudit;

[BsonIgnoreExtraElements]
public sealed class AdminAuditDocument
{
    [BsonId]
    public string Id { get; set; } = string.Empty;

    [BsonElement(MongoAdminAuditSchema.ActorField)]
    public string ActorAccountId { get; set; } = string.Empty;

    [BsonElement(MongoAdminAuditSchema.ActionField)]
    public string Action { get; set; } = string.Empty;

    [BsonElement(MongoAdminAuditSchema.TargetField)]
    public string TargetAccountId { get; set; } = string.Empty;

    [BsonElement(MongoAdminAuditSchema.DetailField)]
    [BsonIgnoreIfNull]
    public string? Detail { get; set; }

    [BsonElement(MongoAdminAuditSchema.TraceIdField)]
    [BsonIgnoreIfNull]
    public string? TraceId { get; set; }

    [BsonElement(MongoAdminAuditSchema.CreatedAtField)]
    public DateTime CreatedAt { get; set; }
}
