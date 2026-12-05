namespace UniHome.Application.Verification.AutoDecision;

/// <summary>
/// Orquesta la resolución automática de expedientes en revisión cuando la
/// política ML/OCR + respaldo de 3 minutos está habilitada en el servidor.
/// </summary>
public interface IAutomaticExpedienteProcessor
{
    /// <summary>
    /// Evalúa un expediente específico y aplica la decisión automática si
    /// corresponde. Devuelve <c>true</c> solo si el expediente cambió de estado.
    /// </summary>
    Task<bool> TryProcessExpedienteAsync(
        Guid expedienteId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Recorre expedientes en estado <c>EnRevision</c> y aplica las decisiones
    /// automáticas listas (validación ML o vencimiento del respaldo de 3 min).
    /// Devuelve la cantidad de expedientes decididos en la corrida.
    /// </summary>
    Task<int> ProcessPendingAsync(CancellationToken cancellationToken = default);
}
