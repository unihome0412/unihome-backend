using UniHome.Application.Common;
using UniHome.Application.Verification.Abstractions;
using UniHome.Application.Verification.AutoDecision;
using UniHome.Domain.Verification;

namespace UniHome.Application.Verification.Documents;

/// <summary>
/// EP-M06-03 (HU-026): estado de verificación del propio solicitante. Expone
/// únicamente recepción, progreso automático, decisión y motivo; nunca señales de
/// riesgo, OCR, ELA ni datos de otros usuarios.
/// </summary>
public sealed class GetMyExpedienteService
{
    private readonly IVerificationRepository _expedientes;
    private readonly IAutomaticExpedienteProcessor? _autoProcessor;

    public GetMyExpedienteService(
        IVerificationRepository expedientes,
        IAutomaticExpedienteProcessor? autoProcessor = null)
    {
        _expedientes = expedientes;
        _autoProcessor = autoProcessor;
    }

    public async Task<OperationResult<MiExpedienteView>> GetAsync(
        Guid ownerAccountId,
        CancellationToken cancellationToken = default)
    {
        var expediente = await _expedientes
            .FindByOwnerAsync(ownerAccountId, cancellationToken)
            .ConfigureAwait(false);

        if (expediente is not null &&
            expediente.State == EstadoExpediente.EnRevision &&
            _autoProcessor is not null &&
            await _autoProcessor
                .TryProcessExpedienteAsync(expediente.Id, cancellationToken)
                .ConfigureAwait(false))
        {
            expediente = await _expedientes
                .FindByOwnerAsync(ownerAccountId, cancellationToken)
                .ConfigureAwait(false);
        }

        return expediente is null
            ? OperationResult<MiExpedienteView>.NotFound()
            : OperationResult<MiExpedienteView>.Success(
                MiExpedienteView.FromDomain(expediente));
    }
}
