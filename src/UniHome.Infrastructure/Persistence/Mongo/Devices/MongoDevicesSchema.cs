namespace UniHome.Infrastructure.Persistence.Mongo.Devices;

/// <summary>Nombres físicos M14. Un cambio exige una migración nueva.</summary>
public static class MongoDevicesSchema
{
    public const string PushTokensCollection = "dispositivos_push";

    /// <summary>El <c>_id</c> es el propio ExpoPushToken (único por definición).</summary>
    public const string AccountField = "accountId";
    public const string PlatformField = "plataforma";
    public const string UpdatedAtField = "actualizadoEn";

    public const string AccountUpdatedAtIndex = "ix_dispositivos_push_cuenta_actualizado";
}
