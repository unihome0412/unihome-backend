using UniHome.Domain.Verification;

namespace UniHome.Application.Verification.AutoDecision;

public enum AutomaticVerificationOutcome
{
    KeepPending,
    ApproveByMl,
    ApproveByTimeoutFallback,
    RejectByMl
}

public sealed record AutomaticVerificationVerdict(
    AutomaticVerificationOutcome Outcome,
    string? RejectionReason,
    string AuditDetail)
{
    public static readonly AutomaticVerificationVerdict Pending =
        new(AutomaticVerificationOutcome.KeepPending, null, string.Empty);
}

/// <summary>
/// Política determinista del servidor para decidir expedientes de primera
/// publicación a partir de las señales de análisis documental (OCR/ELA/metadatos)
/// y la regla de respaldo de 3 minutos. El cliente móvil nunca puede invocar ni
/// alterar esta evaluación.
/// </summary>
public static class AutomaticVerificationPolicy
{
    /// <summary>
    /// Identificador de actor del sistema para decisiones automáticas en
    /// auditoría y trazabilidad de expediente.
    /// </summary>
    public static readonly Guid SystemActorId =
        new("00000000-0000-4000-8000-000000000001");

    public const string SystemActorRole = "Sistema";

    public const string EditionDetectedRejectionReason =
        "Se detectaron señales de edición o alteración en uno de los documentos enviados. " +
        "Toma una fotografía original y nítida de tu INE y comprobante de propiedad e inténtalo de nuevo.";

    public const string NameMismatchRejectionReason =
        "El nombre detectado en la INE no coincide con el comprobante de propiedad. " +
        "Verifica que ambos documentos correspondan a la misma persona y vuelve a subirlos.";

    public const string IllegibleDocumentRejectionReason =
        "No fue posible leer con claridad uno de los documentos enviados. " +
        "Sube fotografías nítidas o un PDF legible e inténtalo de nuevo.";

    public const string ApprovedByMlAuditDetail =
        "Expediente aprobado automáticamente por verificación ML/OCR.";

    public const string ApprovedByTimeoutAuditDetail =
        "Expediente aprobado automáticamente por respaldo al cumplirse el tiempo máximo de revisión (3 minutos).";

    public static AutomaticVerificationVerdict Evaluate(
        Expediente expediente,
        DateTimeOffset now,
        VerificationAutoDecisionOptions options)
    {
        ArgumentNullException.ThrowIfNull(expediente);
        ArgumentNullException.ThrowIfNull(options);

        if (!options.Enabled ||
            expediente.State != EstadoExpediente.EnRevision ||
            !expediente.DocumentsReceived)
        {
            return AutomaticVerificationVerdict.Pending;
        }

        var ine = expediente.FindDocument(TipoDocumentoVerificacion.Ine);
        var proof = expediente.FindDocument(TipoDocumentoVerificacion.Comprobante);

        if (ine is null || proof is null)
        {
            return AutomaticVerificationVerdict.Pending;
        }

        if (options.RejectOnSuspiciousSignals)
        {
            if (ine.EdicionDetectada || proof.EdicionDetectada)
            {
                return new AutomaticVerificationVerdict(
                    AutomaticVerificationOutcome.RejectByMl,
                    EditionDetectedRejectionReason,
                    $"Expediente rechazado automáticamente por señales de edición. Motivo: {EditionDetectedRejectionReason}");
            }

            if (expediente.EffectiveNameComparison == ResultadoComparacionNombres.DiferenciaDetectada)
            {
                return new AutomaticVerificationVerdict(
                    AutomaticVerificationOutcome.RejectByMl,
                    NameMismatchRejectionReason,
                    $"Expediente rechazado automáticamente por diferencia de nombres. Motivo: {NameMismatchRejectionReason}");
            }

            if (ine.EstadoOcr == EstadoAnalisisDocumento.Fallido ||
                proof.EstadoOcr == EstadoAnalisisDocumento.Fallido)
            {
                return new AutomaticVerificationVerdict(
                    AutomaticVerificationOutcome.RejectByMl,
                    IllegibleDocumentRejectionReason,
                    $"Expediente rechazado automáticamente por documento ilegible. Motivo: {IllegibleDocumentRejectionReason}");
            }
        }

        var bothOcrCompleted =
            ine.EstadoOcr == EstadoAnalisisDocumento.Completado &&
            proof.EstadoOcr == EstadoAnalisisDocumento.Completado;

        if (expediente.AutomaticReviewCompleted &&
            bothOcrCompleted &&
            !expediente.IsSuspicious &&
            expediente.EffectiveNameComparison == ResultadoComparacionNombres.CoincidenciaOrientativa)
        {
            return new AutomaticVerificationVerdict(
                AutomaticVerificationOutcome.ApproveByMl,
                null,
                ApprovedByMlAuditDetail);
        }

        var submittedAt = expediente.SubmittedAt ?? expediente.UpdatedAt;

        if (now - submittedAt < options.EffectiveFallbackTimeout)
        {
            return AutomaticVerificationVerdict.Pending;
        }

        // El tiempo por sí solo no acredita identidad ni propiedad. El respaldo
        // solo aprueba con evidencia legible y consistente; un documento no
        // disponible, ilegible, editado, sospechoso o con nombres distintos se
        // queda para revisión humana.
        var hasSufficientEvidence =
            bothOcrCompleted &&
            !expediente.IsSuspicious &&
            !ine.EdicionDetectada &&
            !proof.EdicionDetectada &&
            expediente.EffectiveNameComparison ==
                ResultadoComparacionNombres.CoincidenciaOrientativa;

        return hasSufficientEvidence
            ? new AutomaticVerificationVerdict(
                AutomaticVerificationOutcome.ApproveByTimeoutFallback,
                null,
                ApprovedByTimeoutAuditDetail)
            : AutomaticVerificationVerdict.Pending;
    }
}
