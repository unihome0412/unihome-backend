using MongoDB.Bson.Serialization.Attributes;

namespace UniHome.Infrastructure.Persistence.Mongo.Devices;

[BsonIgnoreExtraElements]
public sealed class DevicePushTokenDocument
{
    /// <summary>ExpoPushToken; la llave garantiza un solo dueño por teléfono.</summary>
    [BsonId]
    public string Token { get; set; } = string.Empty;

    [BsonElement(MongoDevicesSchema.AccountField)]
    public string AccountId { get; set; } = string.Empty;

    [BsonElement(MongoDevicesSchema.PlatformField)]
    public string Platform { get; set; } = string.Empty;

    [BsonElement(MongoDevicesSchema.UpdatedAtField)]
    public DateTime UpdatedAt { get; set; }
}
