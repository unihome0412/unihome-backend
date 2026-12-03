namespace UniHome.Domain.Visits;

/// <summary>
/// EP-M15: estado de una solicitud de visita. Pendiente y Confirmada son los
/// estados activos (ocupan el turno del arrendador); Rechazada y Cancelada lo
/// liberan.
/// </summary>
public enum VisitStatus
{
    Pendiente,
    Confirmada,
    Rechazada,
    Cancelada
}

/// <summary>Papel con el que una cuenta participa en una visita.</summary>
public enum VisitActor
{
    Estudiante,
    Arrendador
}

/// <summary>Resultado de intentar una transición de estado.</summary>
public enum VisitTransitionResult
{
    Applied,
    InvalidTransition,
    ReasonRequired,
    ReasonTooLong
}
