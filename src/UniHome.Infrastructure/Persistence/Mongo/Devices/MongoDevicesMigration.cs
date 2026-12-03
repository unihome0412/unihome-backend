using UniHome.Infrastructure.Persistence.Mongo.Migrations;

namespace UniHome.Infrastructure.Persistence.Mongo.Devices;

/// <summary>
/// Migración M14-001: tokens de notificaciones push (ExpoPushToken) por cuenta.
/// El <c>_id</c> es el token, así que la unicidad no necesita índice extra; el
/// índice por cuenta y fecha sirve para enviar, aplicar el tope por cuenta y
/// borrar en cascada al eliminar la cuenta.
/// </summary>
public static class MongoDevicesMigration
{
    public const string Version = "M14-001";
    public const string Name = "Dispositivos M14 (tokens push)";
    public const string Description =
        "Crea dispositivos_push con índice por cuenta y fecha de actualización.";

    public static IReadOnlyList<MongoCollectionDefinition> Collections { get; } =
    [
        new(
            MongoDevicesSchema.PushTokensCollection,
            [
                new(
                    MongoDevicesSchema.AccountUpdatedAtIndex,
                    [
                        new(MongoDevicesSchema.AccountField, 1),
                        new(MongoDevicesSchema.UpdatedAtField, -1)
                    ])
            ])
    ];

    public static MongoMigrationDefinition Definition { get; } = new(
        Version,
        Name,
        Description,
        Collections);
}
