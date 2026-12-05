using UniHome.Application.Common;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Verification.Abstractions;
using UniHome.Application.Verification.Admin;
using UniHome.Domain.Verification;

namespace UniHome.Application.Verification.AutoDecision;

/// <summary>
/// Aplica la política de verificación automática (ML/OCR + fallback de 3 min)
/// reutilizando el mismo flujo atómico con CAS, compensación, auditoría e
/// invalidación de caché pública de <see cref="DecideExpedienteService"/>.
/// </summary>
public sealed class AutoDecideExpedienteService : IAutomaticExpedienteProcessor
{
    private const int BatchSize = 50;

    private readonly IVerificationRepository _expedientes;
    private readonly DecideExpedienteService _decide;
    private readonly ISystemClock _clock;
    private readonly VerificationAutoDecisionOptions _options;

    public AutoDecideExpedienteService(
        IVerificationRepository expedientes,
        DecideExpedienteService decide,
        ISystemClock clock,
        VerificationAutoDecisionOptions options)
    {
        _expedientes = expedientes;
        _decide = decide;
        _clock = clock;
        _options = options;
    }

    public async Task<bool> TryProcessExpedienteAsync(
        Guid expedienteId,
        CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled || expedienteId == Guid.Empty)
        {
            return false;
        }

        var expediente = await _expedientes
            .FindByIdAsync(expedienteId, cancellationToken)
            .ConfigureAwait(false);

        if (expediente is null)
        {
            return false;
        }

        return await EvaluateAndApplyAsync(expediente, cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> ProcessPendingAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            return 0;
        }

        var pending = await _expedientes
            .ListAsync(
                EstadoExpediente.EnRevision,
                suspiciousFirst: false,
                skip: 0,
                limit: BatchSize,
                cancellationToken)
            .ConfigureAwait(false);

        var decided = 0;

        foreach (var expediente in pending)
        {
            if (await EvaluateAndApplyAsync(expediente, cancellationToken).ConfigureAwait(false))
            {
                decided++;
            }
        }

        return decided;
    }

    private async Task<bool> EvaluateAndApplyAsync(
        Expediente expediente,
        CancellationToken cancellationToken)
    {
        var verdict = AutomaticVerificationPolicy.Evaluate(expediente, _clock.UtcNow, _options);

        switch (verdict.Outcome)
        {
            case AutomaticVerificationOutcome.ApproveByMl:
            case AutomaticVerificationOutcome.ApproveByTimeoutFallback:
                {
                    var result = await _decide
                        .ApproveAutomaticallyAsync(
                            expediente.Id,
                            AutomaticVerificationPolicy.SystemActorId,
                            AutomaticVerificationPolicy.SystemActorRole,
                            verdict.AuditDetail,
                            cancellationToken)
                        .ConfigureAwait(false);

                    return result.Status == OperationStatus.Success;
                }

            case AutomaticVerificationOutcome.RejectByMl:
                {
                    var result = await _decide
                        .RejectAutomaticallyAsync(
                            expediente.Id,
                            AutomaticVerificationPolicy.SystemActorId,
                            AutomaticVerificationPolicy.SystemActorRole,
                            verdict.RejectionReason,
                            verdict.AuditDetail,
                            cancellationToken)
                        .ConfigureAwait(false);

                    return result.Status == OperationStatus.Success;
                }

            default:
                return false;
        }
    }
}
