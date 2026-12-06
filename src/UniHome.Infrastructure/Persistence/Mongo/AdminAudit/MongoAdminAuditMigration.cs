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
    //
    // Plantilla verbatim con marcadores para evitar raw strings que el parser
    // C# de Semgrep no puede analizar por completo. El JSON resultante es el
    // mismo que el de la migración publicada.
    private const string ValidatorJson = @"{
      ""$jsonSchema"": {
        ""bsonType"": ""object"",
        ""required"": [
          ""_id"",
          ""__ACTOR__"",
          ""__ACTION__"",
          ""__TARGET__"",
          ""__CREATED_AT__""
        ],
        ""properties"": {
          ""_id"": { ""bsonType"": ""string"" },
          ""__ACTOR__"": { ""bsonType"": ""string"" },
          ""__ACTION__"": {
            ""bsonType"": ""string"",
            ""enum"": [
              ""__SUSPENDIDA__"",
              ""__REACTIVADA__"",
              ""__EDITADA__"",
              ""__ELIMINADA__""
            ]
          },
          ""__TARGET__"": { ""bsonType"": ""string"" },
          ""__DETAIL__"": { ""bsonType"": [""string"", ""null""] },
          ""__TRACE_ID__"": { ""bsonType"": [""string"", ""null""] },
          ""__CREATED_AT__"": { ""bsonType"": ""date"" }
        }
      }
    }";

    private static MongoValidatorDefinition Validator { get; } = new(
        BsonDocument.Parse(
            ValidatorJson
                .Replace(
                    "__ACTOR__",
                    MongoAdminAuditSchema.ActorField,
                    StringComparison.Ordinal)
                .Replace(
                    "__ACTION__",
                    MongoAdminAuditSchema.ActionField,
                    StringComparison.Ordinal)
                .Replace(
                    "__TARGET__",
                    MongoAdminAuditSchema.TargetField,
                    StringComparison.Ordinal)
                .Replace(
                    "__CREATED_AT__",
                    MongoAdminAuditSchema.CreatedAtField,
                    StringComparison.Ordinal)
                .Replace(
                    "__DETAIL__",
                    MongoAdminAuditSchema.DetailField,
                    StringComparison.Ordinal)
                .Replace(
                    "__TRACE_ID__",
                    MongoAdminAuditSchema.TraceIdField,
                    StringComparison.Ordinal)
                .Replace(
                    "__SUSPENDIDA__",
                    nameof(AdminAuditAction.CuentaSuspendida),
                    StringComparison.Ordinal)
                .Replace(
                    "__REACTIVADA__",
                    nameof(AdminAuditAction.CuentaReactivada),
                    StringComparison.Ordinal)
                .Replace(
                    "__EDITADA__",
                    nameof(AdminAuditAction.CuentaEditada),
                    StringComparison.Ordinal)
                .Replace(
                    "__ELIMINADA__",
                    nameof(AdminAuditAction.CuentaEliminada),
                    StringComparison.Ordinal)));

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
