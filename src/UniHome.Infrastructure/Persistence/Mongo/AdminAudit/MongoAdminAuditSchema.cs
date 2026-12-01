namespace UniHome.Infrastructure.Persistence.Mongo.AdminAudit;

/// <summary>Nombres físicos M13-001. Un cambio exige una migración nueva.</summary>
public static class MongoAdminAuditSchema
{
    public const string Collection = "bitacora_admin";

    public const string ActorField = "actorAccountId";
    public const string ActionField = "accion";
    public const string TargetField = "cuentaObjetivoId";
    public const string DetailField = "detalle";
    public const string TraceIdField = "trazaId";
    public const string CreatedAtField = "creadoEn";

    public const string TargetCreatedAtIndex = "ix_bitacora_admin_objetivo_fecha";
    public const string ActorCreatedAtIndex = "ix_bitacora_admin_actor_fecha";
}
