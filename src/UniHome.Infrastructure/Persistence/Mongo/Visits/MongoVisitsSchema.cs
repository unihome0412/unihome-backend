namespace UniHome.Infrastructure.Persistence.Mongo.Visits;

/// <summary>Nombres físicos M15-001. Un cambio exige una migración nueva.</summary>
public static class MongoVisitsSchema
{
    public const string SchedulesCollection = "horarios_visita";
    public const string VisitsCollection = "visitas";

    // horarios_visita (_id = arrendadorId)
    public const string SlotsByDayField = "turnosPorDia";
    public const string ScheduleUpdatedAtField = "actualizadoEn";

    // visitas
    public const string UnitField = "unitId";
    public const string LandlordField = "arrendadorId";
    public const string StudentField = "estudianteId";
    public const string DateField = "fechaIso";
    public const string HourField = "hora";
    public const string StartUtcField = "inicioUtc";
    public const string NoteField = "nota";
    public const string StatusField = "estado";
    public const string ActiveField = "activa";
    public const string ReasonField = "motivo";
    public const string CreatedAtField = "creadoEn";
    public const string UpdatedAtField = "actualizadoEn";

    /// <summary>
    /// Un turno por arrendador + fecha + hora entre las visitas activas. Parcial
    /// sobre <c>activa: true</c> (no sobre <c>estado: {$in: …}</c>, que solo se
    /// admite en filtros parciales desde MongoDB 6.0).
    /// </summary>
    public const string ActiveSlotUniqueIndex = "ux_visitas_arrendador_fecha_hora_activa";
    public const string StudentCreatedIndex = "ix_visitas_estudiante_creado";
    public const string LandlordCreatedIndex = "ix_visitas_arrendador_creado";
}
