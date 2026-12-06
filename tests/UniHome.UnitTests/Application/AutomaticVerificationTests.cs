using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using UniHome.Application.Abstractions.Caching;
using UniHome.Application.Common;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Verification.Admin;
using UniHome.Application.Verification.AutoDecision;
using UniHome.Application.Verification.Documents;
using UniHome.Domain.Properties;
using UniHome.Domain.Units;
using UniHome.Domain.Verification;
using UniHome.Infrastructure.Verification;
using UniHome.UnitTests.TestSupport;

namespace UniHome.UnitTests.Application;

public sealed class AutomaticVerificationTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 4, 18, 0, 0, TimeSpan.Zero);

    private sealed class MutableClock : ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = BaseNow;
    }

    private sealed class CapturingCacheInvalidator : IPublicCacheInvalidator
    {
        public List<string> EvictedTags { get; } = [];

        public Task EvictAsync(string tag, CancellationToken cancellationToken = default)
        {
            EvictedTags.Add(tag);
            return Task.CompletedTask;
        }
    }

    private sealed class StubProcessor : IAutomaticExpedienteProcessor
    {
        public int Calls { get; private set; }

        public int NextResult { get; set; } = 1;

        public Exception? Throw { get; set; }

        public Task<bool> TryProcessExpedienteAsync(
            Guid expedienteId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<int> ProcessPendingAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Throw is not null)
            {
                throw Throw;
            }

            return Task.FromResult(NextResult);
        }
    }

    [Fact]
    public void Options_ValidaLimitesYAcotaTiemposEfectivos()
    {
        var defaults = new VerificationAutoDecisionOptions();
        Assert.False(defaults.Enabled);
        Assert.True(defaults.IsValid());
        Assert.Equal(TimeSpan.FromSeconds(180), defaults.EffectiveFallbackTimeout);
        Assert.Equal(TimeSpan.FromSeconds(15), defaults.EffectivePollInterval);

        var invalidLow = new VerificationAutoDecisionOptions
        {
            FallbackTimeoutSeconds = 0,
            PollIntervalSeconds = 0
        };
        Assert.False(invalidLow.IsValid());
        Assert.Equal(TimeSpan.FromSeconds(180), invalidLow.EffectiveFallbackTimeout);
        Assert.Equal(TimeSpan.FromSeconds(15), invalidLow.EffectivePollInterval);

        var invalidHigh = new VerificationAutoDecisionOptions
        {
            FallbackTimeoutSeconds = 99999,
            PollIntervalSeconds = 99999
        };
        Assert.False(invalidHigh.IsValid());
        Assert.Equal(TimeSpan.FromSeconds(3600), invalidHigh.EffectiveFallbackTimeout);
        Assert.Equal(TimeSpan.FromSeconds(300), invalidHigh.EffectivePollInterval);
    }

    [Fact]
    public void Policy_DeshabilitadaONoEnRevision_MantienePendiente()
    {
        var expediente = CreateInReviewExpediente(
            ineName: "Ana Pérez López",
            proofName: "Ana Pérez López",
            ineOcr: EstadoAnalisisDocumento.Completado,
            proofOcr: EstadoAnalisisDocumento.Completado);

        var disabled = AutomaticVerificationPolicy.Evaluate(
            expediente,
            BaseNow.AddMinutes(5),
            new VerificationAutoDecisionOptions { Enabled = false });
        Assert.Equal(AutomaticVerificationOutcome.KeepPending, disabled.Outcome);

        var pending = Expediente.Create(
            Guid.NewGuid(),
            "UH-2026-PEND01",
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            BaseNow);
        var notInReview = AutomaticVerificationPolicy.Evaluate(
            pending,
            BaseNow.AddMinutes(5),
            new VerificationAutoDecisionOptions { Enabled = true });
        Assert.Equal(AutomaticVerificationOutcome.KeepPending, notInReview.Outcome);
    }

    [Fact]
    public void Policy_AprobadoORechazado_NoSeReevaluaNiSeRevoca()
    {
        var options = new VerificationAutoDecisionOptions { Enabled = true };
        var approved = CreateInReviewExpediente(
            ineName: "Ana Pérez López",
            proofName: "Ana Pérez López",
            ineOcr: EstadoAnalisisDocumento.Completado,
            proofOcr: EstadoAnalisisDocumento.Completado);
        approved.Approve(Guid.NewGuid(), BaseNow.AddMinutes(1));

        var approvedVerdict = AutomaticVerificationPolicy.Evaluate(
            approved,
            BaseNow.AddMinutes(5),
            options);

        Assert.Equal(AutomaticVerificationOutcome.KeepPending, approvedVerdict.Outcome);

        var rejected = CreateInReviewExpediente(
            ineName: "Ana Pérez López",
            proofName: "Ana Pérez López",
            ineOcr: EstadoAnalisisDocumento.Completado,
            proofOcr: EstadoAnalisisDocumento.Completado);
        rejected.Reject("Revisión humana", Guid.NewGuid(), BaseNow.AddMinutes(1));

        var rejectedVerdict = AutomaticVerificationPolicy.Evaluate(
            rejected,
            BaseNow.AddMinutes(5),
            options);

        Assert.Equal(AutomaticVerificationOutcome.KeepPending, rejectedVerdict.Outcome);
    }

    [Fact]
    public void Policy_AnalisisLimpioConCoincidencia_ApruebaPorMlInmediatamente()
    {
        var expediente = CreateInReviewExpediente(
            ineName: "Ana Pérez López",
            proofName: "Ana Pérez López",
            ineOcr: EstadoAnalisisDocumento.Completado,
            proofOcr: EstadoAnalisisDocumento.Completado);

        var verdict = AutomaticVerificationPolicy.Evaluate(
            expediente,
            BaseNow,
            new VerificationAutoDecisionOptions { Enabled = true });

        Assert.Equal(AutomaticVerificationOutcome.ApproveByMl, verdict.Outcome);
        Assert.Null(verdict.RejectionReason);
        Assert.Equal(AutomaticVerificationPolicy.ApprovedByMlAuditDetail, verdict.AuditDetail);
    }

    [Fact]
    public void Policy_ConSenalDeEdicionDiferenciaONoLegible_RechazaConMotivoClaro()
    {
        var options = new VerificationAutoDecisionOptions { Enabled = true };

        var edited = CreateInReviewExpediente(
            ineName: "Ana Pérez López",
            proofName: "Ana Pérez López",
            ineOcr: EstadoAnalisisDocumento.Completado,
            proofOcr: EstadoAnalisisDocumento.Completado,
            ineEdited: true);
        var editedVerdict = AutomaticVerificationPolicy.Evaluate(edited, BaseNow, options);
        Assert.Equal(AutomaticVerificationOutcome.RejectByMl, editedVerdict.Outcome);
        Assert.Equal(AutomaticVerificationPolicy.EditionDetectedRejectionReason, editedVerdict.RejectionReason);

        var mismatch = CreateInReviewExpediente(
            ineName: "Ana Pérez López",
            proofName: "Carlos Gómez Ruiz",
            ineOcr: EstadoAnalisisDocumento.Completado,
            proofOcr: EstadoAnalisisDocumento.Completado);
        var mismatchVerdict = AutomaticVerificationPolicy.Evaluate(mismatch, BaseNow, options);
        Assert.Equal(AutomaticVerificationOutcome.RejectByMl, mismatchVerdict.Outcome);
        Assert.Equal(AutomaticVerificationPolicy.NameMismatchRejectionReason, mismatchVerdict.RejectionReason);

        var failedOcr = CreateInReviewExpediente(
            ineName: null,
            proofName: "Ana Pérez López",
            ineOcr: EstadoAnalisisDocumento.Fallido,
            proofOcr: EstadoAnalisisDocumento.Completado);
        var failedVerdict = AutomaticVerificationPolicy.Evaluate(failedOcr, BaseNow, options);
        Assert.Equal(AutomaticVerificationOutcome.RejectByMl, failedVerdict.Outcome);
        Assert.Equal(AutomaticVerificationPolicy.IllegibleDocumentRejectionReason, failedVerdict.RejectionReason);

        var ignoreSuspicious = new VerificationAutoDecisionOptions
        {
            Enabled = true,
            RejectOnSuspiciousSignals = false
        };
        var keptBeforeTimeout = AutomaticVerificationPolicy.Evaluate(edited, BaseNow, ignoreSuspicious);
        Assert.Equal(AutomaticVerificationOutcome.KeepPending, keptBeforeTimeout.Outcome);
    }

    [Fact]
    public void Policy_InconclusoSinEvidencia_NoApruebaPorElSoloPasoDelTiempo()
    {
        var options = new VerificationAutoDecisionOptions
        {
            Enabled = true,
            FallbackTimeoutSeconds = 180
        };
        var expediente = CreateInReviewExpediente(
            ineName: null,
            proofName: null,
            ineOcr: EstadoAnalisisDocumento.NoDisponible,
            proofOcr: EstadoAnalisisDocumento.NoDisponible);

        var beforeTimeout = AutomaticVerificationPolicy.Evaluate(
            expediente,
            BaseNow.AddSeconds(179),
            options);
        Assert.Equal(AutomaticVerificationOutcome.KeepPending, beforeTimeout.Outcome);

        var atTimeout = AutomaticVerificationPolicy.Evaluate(
            expediente,
            BaseNow.AddSeconds(180),
            options);
        Assert.Equal(AutomaticVerificationOutcome.KeepPending, atTimeout.Outcome);
    }

    [Fact]
    public void Policy_TimeoutConOcrCompletadoYNombreCoincidente_ApruebaPorRespaldo()
    {
        var options = new VerificationAutoDecisionOptions
        {
            Enabled = true,
            FallbackTimeoutSeconds = 180
        };
        var expediente = CreateInReviewExpediente(
            ineName: "Ana Pérez López",
            proofName: "Ana Pérez López",
            ineOcr: EstadoAnalisisDocumento.Completado,
            proofOcr: EstadoAnalisisDocumento.Completado,
            editionStatus: EstadoAnalisisDocumento.Pendiente);

        var atTimeout = AutomaticVerificationPolicy.Evaluate(
            expediente,
            BaseNow.AddSeconds(180),
            options);

        Assert.Equal(AutomaticVerificationOutcome.ApproveByTimeoutFallback, atTimeout.Outcome);
        Assert.Equal(AutomaticVerificationPolicy.ApprovedByTimeoutAuditDetail, atTimeout.AuditDetail);
    }

    [Fact]
    public async Task AutoDecideService_ProcesaLoteMixtoYActualizaUnidadesAuditoriaYCache()
    {
        var clock = new MutableClock { UtcNow = BaseNow.AddSeconds(200) };
        var repo = new FakeVerificationRepository();
        var units = new FakeUnitRepository();
        var audit = new FakeVerificationAuditRepository();
        var cache = new CapturingCacheInvalidator();

        var decide = new DecideExpedienteService(repo, units, audit, cache, clock);
        var options = new VerificationAutoDecisionOptions
        {
            Enabled = true,
            FallbackTimeoutSeconds = 180
        };
        var service = new AutoDecideExpedienteService(repo, decide, clock, options);

        // 1) Aprobación inmediata por ML
        var mlClean = await SeedExpedienteAndUnitAsync(
            repo, units, BaseNow.AddSeconds(190),
            "Ana Pérez López", "Ana Pérez López",
            EstadoAnalisisDocumento.Completado, EstadoAnalisisDocumento.Completado);

        // 2) Rechazo inmediato por ML (edición)
        var mlEdited = await SeedExpedienteAndUnitAsync(
            repo, units, BaseNow.AddSeconds(190),
            "Luis Díaz Mora", "Luis Díaz Mora",
            EstadoAnalisisDocumento.Completado, EstadoAnalisisDocumento.Completado,
            ineEdited: true);

        // 3) Inconcluso con solo 30s transcurridos -> debe permanecer EnRevision
        var stillWaiting = await SeedExpedienteAndUnitAsync(
            repo, units, BaseNow.AddSeconds(170),
            null, null,
            EstadoAnalisisDocumento.NoDisponible, EstadoAnalisisDocumento.NoDisponible);

        // 4) Inconcluso con 200s (> 180s) sin evidencia -> permanece EnRevision
        var timedOut = await SeedExpedienteAndUnitAsync(
            repo, units, BaseNow,
            null, null,
            EstadoAnalisisDocumento.NoDisponible, EstadoAnalisisDocumento.NoDisponible);

        var processed = await service.ProcessPendingAsync();

        Assert.Equal(2, processed);
        Assert.Equal(EstadoExpediente.Aprobado, (await repo.FindByIdAsync(mlClean.Id))!.State);
        Assert.Equal(EstadoExpediente.Rechazado, (await repo.FindByIdAsync(mlEdited.Id))!.State);
        Assert.Equal(EstadoExpediente.EnRevision, (await repo.FindByIdAsync(stillWaiting.Id))!.State);
        Assert.Equal(EstadoExpediente.EnRevision, (await repo.FindByIdAsync(timedOut.Id))!.State);

        Assert.Equal(PublicationState.Aprobada, (await units.FindByIdAsync(mlClean.PublicationId))!.PublicationState);
        Assert.Equal(PublicationState.Rechazada, (await units.FindByIdAsync(mlEdited.PublicationId))!.PublicationState);
        Assert.Equal(PublicationState.EnRevision, (await units.FindByIdAsync(stillWaiting.PublicationId))!.PublicationState);
        Assert.Equal(PublicationState.EnRevision, (await units.FindByIdAsync(timedOut.PublicationId))!.PublicationState);

        Assert.Equal(2, cache.EvictedTags.Count);
        Assert.DoesNotContain(audit.Entries, e =>
            e.ExpedienteId == timedOut.Id &&
            e.Detail == AutomaticVerificationPolicy.ApprovedByTimeoutAuditDetail);
    }

    [Fact]
    public async Task AutoDecideService_DosReplicasSobreElMismoExpediente_SoloUnaAplicaLaDecision()
    {
        var clock = new MutableClock { UtcNow = BaseNow.AddSeconds(1) };
        var repo = new FakeVerificationRepository();
        var units = new FakeUnitRepository();
        var audit = new FakeVerificationAuditRepository();
        var cache = new CapturingCacheInvalidator();
        var options = new VerificationAutoDecisionOptions { Enabled = true };

        var expediente = await SeedExpedienteAndUnitAsync(
            repo, units, BaseNow,
            "Ana Pérez López", "Ana Pérez López",
            EstadoAnalisisDocumento.Completado, EstadoAnalisisDocumento.Completado);

        var replicaA = new AutoDecideExpedienteService(
            repo,
            new DecideExpedienteService(repo, units, audit, cache, clock),
            clock,
            options);
        var replicaB = new AutoDecideExpedienteService(
            repo,
            new DecideExpedienteService(repo, units, audit, cache, clock),
            clock,
            options);

        var results = await Task.WhenAll(
            replicaA.TryProcessExpedienteAsync(expediente.Id),
            replicaB.TryProcessExpedienteAsync(expediente.Id));

        Assert.Single(results, applied => applied);
        Assert.Equal(EstadoExpediente.Aprobado, (await repo.FindByIdAsync(expediente.Id))!.State);
        Assert.Single(audit.Entries, entry =>
            entry.ExpedienteId == expediente.Id &&
            entry.Detail == AutomaticVerificationPolicy.ApprovedByMlAuditDetail);
    }

    [Fact]
    public async Task AutoDecideService_DeshabilitadoOInexistente_NoModificaNada()
    {
        var clock = new MutableClock();
        var repo = new FakeVerificationRepository();
        var decide = new DecideExpedienteService(
            repo,
            new FakeUnitRepository(),
            new FakeVerificationAuditRepository(),
            new CapturingCacheInvalidator(),
            clock);

        var disabled = new AutoDecideExpedienteService(
            repo, decide, clock, new VerificationAutoDecisionOptions { Enabled = false });
        Assert.False(await disabled.TryProcessExpedienteAsync(Guid.NewGuid()));
        Assert.Equal(0, await disabled.ProcessPendingAsync());

        var enabled = new AutoDecideExpedienteService(
            repo, decide, clock, new VerificationAutoDecisionOptions { Enabled = true });
        Assert.False(await enabled.TryProcessExpedienteAsync(Guid.Empty));
        Assert.False(await enabled.TryProcessExpedienteAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task GetMyExpedienteService_ConAutoProcessor_SinEvidenciaNoApruebaYSiguePendiente()
    {
        var clock = new MutableClock { UtcNow = BaseNow.AddMinutes(3) };
        var repo = new FakeVerificationRepository();
        var units = new FakeUnitRepository();
        var decide = new DecideExpedienteService(
            repo, units, new FakeVerificationAuditRepository(), new CapturingCacheInvalidator(), clock);
        var processor = new AutoDecideExpedienteService(
            repo, decide, clock, new VerificationAutoDecisionOptions { Enabled = true });

        var expediente = await SeedExpedienteAndUnitAsync(
            repo, units, BaseNow,
            null, null,
            EstadoAnalisisDocumento.NoDisponible, EstadoAnalisisDocumento.NoDisponible);

        var getMy = new GetMyExpedienteService(repo, processor);
        var result = await getMy.GetAsync(expediente.OwnerAccountId);

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal(EstadoExpediente.EnRevision, result.Value!.Estado);
        Assert.True(result.Value.DecisionPendiente);
    }

    [Fact]
    public async Task Worker_EjecutaIteracionManejaErroresYRespetaDeshabilitado()
    {
        var stub = new StubProcessor();
        var services = new ServiceCollection();
        services.AddSingleton<IAutomaticExpedienteProcessor>(stub);
        using var provider = services.BuildServiceProvider();
        var scopeFactory = provider.GetRequiredService<IServiceScopeFactory>();

        var disabledWorker = new VerificationAutoDecisionWorker(
            scopeFactory,
            new VerificationAutoDecisionOptions { Enabled = false },
            NullLogger<VerificationAutoDecisionWorker>.Instance);
        await disabledWorker.StartAsync(CancellationToken.None);
        await disabledWorker.StopAsync(CancellationToken.None);
        Assert.Equal(0, stub.Calls);

        var enabledWorker = new VerificationAutoDecisionWorker(
            scopeFactory,
            new VerificationAutoDecisionOptions { Enabled = true },
            NullLogger<VerificationAutoDecisionWorker>.Instance);
        await enabledWorker.RunIterationAsync(CancellationToken.None);
        Assert.Equal(1, stub.Calls);

        stub.Throw = new InvalidOperationException("error transitorio");
        await enabledWorker.RunIterationAsync(CancellationToken.None);
        Assert.Equal(2, stub.Calls);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        stub.Throw = new OperationCanceledException(cts.Token);
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            enabledWorker.RunIterationAsync(cts.Token));
    }

    private static Expediente CreateInReviewExpediente(
        string? ineName,
        string? proofName,
        EstadoAnalisisDocumento ineOcr,
        EstadoAnalisisDocumento proofOcr,
        bool ineEdited = false,
        DateTimeOffset? submittedAt = null,
        EstadoAnalisisDocumento editionStatus = EstadoAnalisisDocumento.Completado)
    {
        var when = submittedAt ?? BaseNow;
        var expediente = Expediente.Create(
            Guid.NewGuid(),
            $"UH-2026-{Guid.NewGuid():N}"[..20],
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            when);

        var ine = DocumentoVerificacion.Create(
                TipoDocumentoVerificacion.Ine,
                "doc-ine",
                "ine.png",
                "image/png",
                128,
                new string('A', 64),
                1,
                when)
            .WithAnalysis(
                ineName,
                ineOcr,
                editionStatus,
                ineEdited,
                elaDisponible: true,
                metadatosDisponibles: true,
                editionSignals: ineEdited ? ["Metadatos indican edición."] : [],
                detalleAnalisis: null);

        var proof = DocumentoVerificacion.Create(
                TipoDocumentoVerificacion.Comprobante,
                "doc-proof",
                "comprobante.png",
                "image/png",
                128,
                new string('B', 64),
                1,
                when)
            .WithAnalysis(
                proofName,
                proofOcr,
                editionStatus,
                edicionDetectada: false,
                elaDisponible: true,
                metadatosDisponibles: true,
                editionSignals: [],
                detalleAnalisis: null);

        expediente.AddOrReplaceDocument(ine, when);
        expediente.AddOrReplaceDocument(proof, when);
        return expediente;
    }

    private static async Task<Expediente> SeedExpedienteAndUnitAsync(
        FakeVerificationRepository repo,
        FakeUnitRepository units,
        DateTimeOffset submittedAt,
        string? ineName,
        string? proofName,
        EstadoAnalisisDocumento ineOcr,
        EstadoAnalisisDocumento proofOcr,
        bool ineEdited = false)
    {
        var expediente = CreateInReviewExpediente(
            ineName, proofName, ineOcr, proofOcr, ineEdited, submittedAt);

        var unit = Unit.Restore(
            expediente.PublicationId,
            expediente.PropertyId,
            expediente.OwnerAccountId,
            Guid.NewGuid(),
            UnitType.Habitacion,
            Occupancy.Individual,
            1,
            3500m,
            14m,
            ForWhom.Mixto,
            BathroomType.Privado,
            FurnitureType.Amueblado,
            ["Cama"],
            null,
            "Zona",
            "Reglas",
            [],
            [new UnitPhoto("foto-1", "image/png", 10, "hash-1", 0, true, submittedAt)],
            PublicationState.EnRevision,
            submittedAt,
            UnitAvailability.Disponible);

        await units.AddAsync(unit);
        await repo.AddAsync(expediente);
        return expediente;
    }
}
