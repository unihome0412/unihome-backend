using UniHome.Application.AdminAudit;
using UniHome.Domain.AdminAudit;
using UniHome.UnitTests.TestSupport;

namespace UniHome.UnitTests.Application;

public sealed class AdminAuditRecorderTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task RecordAsync_ConDatosValidos_GuardaLaEntrada()
    {
        var repository = new FakeAdminAuditRepository();
        var recorder = new AdminAuditRecorder(repository, new FixedClock(Now));
        var actor = Guid.NewGuid();
        var target = Guid.NewGuid();

        await recorder.RecordAsync(actor, AdminAuditAction.CuentaSuspendida, target);

        var entry = Assert.Single(repository.Items);
        Assert.Equal(actor, entry.ActorAccountId);
        Assert.Equal(target, entry.TargetAccountId);
        Assert.Equal(AdminAuditAction.CuentaSuspendida, entry.Action);
        Assert.Equal(Now, entry.CreatedAt);
        Assert.Null(entry.Detail);
    }

    [Fact]
    public async Task RecordAsync_ConDetalle_LoConserva()
    {
        var repository = new FakeAdminAuditRepository();
        var recorder = new AdminAuditRecorder(repository, new FixedClock(Now));

        await recorder.RecordAsync(
            Guid.NewGuid(), AdminAuditAction.CuentaEditada, Guid.NewGuid(), "campos: correo, nombre");

        var entry = Assert.Single(repository.Items);
        Assert.Equal("campos: correo, nombre", entry.Detail);
    }
}
