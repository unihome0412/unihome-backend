using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using UniHome.Application.Verification.AutoDecision;

namespace UniHome.Infrastructure.Verification;

/// <summary>
/// Worker periódico que evalúa expedientes en <c>EnRevision</c> para aplicar la
/// aprobación/rechazo automático por ML/OCR o el respaldo de 3 minutos incluso
/// cuando el solicitante cerró la app. Solo corre si
/// <see cref="VerificationAutoDecisionOptions.Enabled"/> es <c>true</c>.
/// </summary>
public sealed class VerificationAutoDecisionWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly VerificationAutoDecisionOptions _options;
    private readonly ILogger<VerificationAutoDecisionWorker> _logger;

    public VerificationAutoDecisionWorker(
        IServiceScopeFactory scopeFactory,
        VerificationAutoDecisionOptions options,
        ILogger<VerificationAutoDecisionWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(_options.EffectivePollInterval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await RunIterationAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Apagado normal del host.
        }
    }

    public async Task RunIterationAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var processor = scope.ServiceProvider
                .GetRequiredService<IAutomaticExpedienteProcessor>();
            var processed = await processor
                .ProcessPendingAsync(stoppingToken)
                .ConfigureAwait(false);

            if (processed > 0)
            {
                _logger.LogInformation(
                    "Evaluación automática de expedientes completada. Procesados={Processed}",
                    processed);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Un fallo transitorio en un ciclo nunca debe detener el worker.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            _logger.LogWarning(
                "Error transitorio durante la evaluación automática de expedientes. Tipo={ExceptionType}",
                exception.GetType().FullName);
        }
    }
}
