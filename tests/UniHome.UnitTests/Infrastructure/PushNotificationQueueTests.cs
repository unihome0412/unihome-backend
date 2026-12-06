using Microsoft.Extensions.Options;
using UniHome.Application.Devices.Abstractions;
using UniHome.Infrastructure.Configuration;
using UniHome.Infrastructure.Push;

namespace UniHome.UnitTests.Infrastructure;

/// <summary>
/// Documenta mediante ejecución real las propiedades de la cola push actual:
/// es best-effort, acotada y de una sola réplica. No se simula una garantía de
/// entrega que la arquitectura no ofrece.
/// </summary>
public sealed class PushNotificationQueueTests
{
    private static readonly Guid RecipientId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public void Deshabilitada_NoAceptaTrabajos()
    {
        var queue = CreateQueue(enabled: false, capacity: 10);

        Assert.False(queue.TryEnqueue(Job()));
        Assert.False(queue.Reader.TryRead(out _));
    }

    [Fact]
    public void CapacidadLlena_DescartaSinLanzarNiBloquear()
    {
        var queue = CreateQueue(enabled: true, capacity: 1);

        Assert.True(queue.TryEnqueue(Job()));
        Assert.False(queue.TryEnqueue(Job()));
        Assert.True(queue.Reader.TryRead(out var first));
        Assert.NotNull(first);
        Assert.False(queue.Reader.TryRead(out _));
    }

    [Fact]
    public void TrabajoDuplicado_NoTieneDeduplicacionPersistente()
    {
        var queue = CreateQueue(enabled: true, capacity: 10);
        var job = Job();

        Assert.True(queue.TryEnqueue(job));
        Assert.True(queue.TryEnqueue(job));

        Assert.True(queue.Reader.TryRead(out var first));
        Assert.True(queue.Reader.TryRead(out var second));
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task ConsumidorUnico_LeeCadaTrabajoUnaSolaVezEnLaInstancia()
    {
        var queue = CreateQueue(enabled: true, capacity: 10);
        var jobs = Enumerable.Range(0, 8).Select(index =>
            new VisitPushJob(RecipientId, Guid.NewGuid(), (VisitPushKind)(index % 5)))
            .ToArray();

        foreach (var job in jobs)
        {
            Assert.True(queue.TryEnqueue(job));
        }

        var read = new List<PushNotificationJob>();
        while (queue.Reader.TryRead(out var job))
        {
            read.Add(job);
        }

        Assert.Equal(jobs.Length, read.Count);
        Assert.Equal(jobs, read);
        await Task.CompletedTask;
    }

    private static PushNotificationQueue CreateQueue(bool enabled, int capacity) =>
        new(Options.Create(new PushOptions
        {
            Enabled = enabled,
            QueueCapacity = capacity
        }));

    private static VisitPushJob Job() =>
        new(RecipientId, Guid.NewGuid(), VisitPushKind.NuevaSolicitud);
}
