using UniHome.Infrastructure.Security;

namespace UniHome.Infrastructure.Persistence.Mongo.Migrations;

/// <summary>
/// M16-001: colección de sistema para el key ring compartido de Data Protection.
/// No lleva índices adicionales: MongoDB ya indexa <c>_id</c>, que es el nombre
/// amigable de la clave. La colección se crea con esta migración para que el
/// usuario operativo de la API no necesite privilegios de creación en caliente.
/// </summary>
public static class MongoDataProtectionMigration
{
    public const string Version = "M16-001";
    public const string Name = "Data Protection M16 (key ring compartido)";
    public const string Description =
        "Crea data_protection_keys para el key ring compartido entre réplicas.";

    public static IReadOnlyList<MongoCollectionDefinition> Collections { get; } =
    [
        new(MongoDataProtectionKeyStore.CollectionName, [])
    ];

    public static MongoMigrationDefinition Definition { get; } = new(
        Version,
        Name,
        Description,
        Collections);
}
