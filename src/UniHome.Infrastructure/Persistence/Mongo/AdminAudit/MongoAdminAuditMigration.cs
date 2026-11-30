using MongoDB.Bson;
using UniHome.Domain.AdminAudit;
using UniHome.Infrastructure.Persistence.Mongo.Migrations;

namespace UniHome.Infrastructure.Persistence.Mongo.AdminAudit;

/// <summary>
/// Migración M13-001: bitácora de auditoría de acciones administrativas
/// (Bloque 4 de la auditoría de seguridad). Primera migración del proyecto
/// que declara un <see cref="MongoValidatorDefinition"/> real — hasta ahora
/// ningún otro módulo lo necesitó; el tipo existía preparado desde antes
/// para este caso (ver su comentario XML). El validador rechaza escrituras
/// con <c>accion</c> fuera del enum o sin los campos obligatorios; el 503
/// cuando la migración no está aplicada lo sigue dando la verificación de
/// índices del schema guard, igual que en los demás módulos.
/// </summary>
public static class MongoAdminAuditMigration
{
    public const string Version = "M13-001";
    public const string Name = "Bitácora de auditoría administrativa M13";
    public const string Description =
        "Crea bitacora_admin con índices por cuenta objetivo y por actor, y un validador " +
        "$jsonSchema que exige los campos de cada entrada.";

    // El validador debe declararse antes que Definition: la inicialización de
    // propiedades estáticas en C# corre en orden textual, y Definition lo
    // referencia en su propio inicializador. Declararlo después haría que
    // Definition capturara null (se confirmó corriendo la migración real
    // contra un Mongo local: la colección se creaba sin validador).
    private static MongoValidatorDefinition Validator { get; } = new(
        BsonDocument.Parse($$"""
        {
          "$jsonSchema": {
            "bsonType": "object",
            "required": [
              "_id",
              "{{MongoAdminAuditSchema.ActorField}}",
              "{{MongoAdminAuditSchema.ActionField}}",
              "{{MongoAdminAuditSchema.TargetField}}",
              "{{MongoAdminAuditSchema.CreatedAtField}}"
            ],
            "properties": {
              "_id": { "bsonType": "string" },
              "{{MongoAdminAuditSchema.ActorField}}": { "bsonType": "string" },
              "{{MongoAdminAuditSchema.ActionField}}": {
                "bsonType": "string",
                "enum": [
                  "{{nameof(AdminAuditAction.CuentaSuspendida)}}",
                  "{{nameof(AdminAuditAction.CuentaReactivada)}}",
                  "{{nameof(AdminAuditAction.CuentaEditada)}}",
                  "{{nameof(AdminAuditAction.CuentaEliminada)}}"
                ]
              },
              "{{MongoAdminAuditSchema.TargetField}}": { "bsonType": "string" },
              "{{MongoAdminAuditSchema.DetailField}}": { "bsonType": ["string", "null"] },
              "{{MongoAdminAuditSchema.TraceIdField}}": { "bsonType": ["string", "null"] },
              "{{MongoAdminAuditSchema.CreatedAtField}}": { "bsonType": "date" }
            }
          }
        }
        """));

    public static MongoMigrationDefinition Definition { get; } = new(
        Version,
        Name,
        Description,
        [
            new MongoCollectionDefinition(
                MongoAdminAuditSchema.Collection,
                [
                    new MongoIndexDefinition(
                        MongoAdminAuditSchema.TargetCreatedAtIndex,
                        [
                            new MongoIndexField(MongoAdminAuditSchema.TargetField, 1),
                            new MongoIndexField(MongoAdminAuditSchema.CreatedAtField, -1)
                        ]),
                    new MongoIndexDefinition(
                        MongoAdminAuditSchema.ActorCreatedAtIndex,
                        [
                            new MongoIndexField(MongoAdminAuditSchema.ActorField, 1),
                            new MongoIndexField(MongoAdminAuditSchema.CreatedAtField, -1)
                        ])
                ],
                Validator)
        ]);
}
