using UniHome.Domain.AdminAudit;

namespace UniHome.UnitTests.Domain;

public sealed class AdminAuditEntryTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_ConDatosValidos_AsignaTodosLosCampos()
    {
        var actor = Guid.NewGuid();
        var target = Guid.NewGuid();

        var entry = AdminAuditEntry.Create(
            actor, AdminAuditAction.CuentaSuspendida, target, "campos: correo", "trace-1", Now);

        Assert.NotEqual(Guid.Empty, entry.Id);
        Assert.Equal(actor, entry.ActorAccountId);
        Assert.Equal(AdminAuditAction.CuentaSuspendida, entry.Action);
        Assert.Equal(target, entry.TargetAccountId);
        Assert.Equal("campos: correo", entry.Detail);
        Assert.Equal("trace-1", entry.TraceId);
        Assert.Equal(Now, entry.CreatedAt);
    }

    [Fact]
    public void Create_SinActor_DebeRechazarse()
    {
        Assert.Throws<ArgumentException>(() =>
            AdminAuditEntry.Create(
                Guid.Empty, AdminAuditAction.CuentaSuspendida, Guid.NewGuid(), null, null, Now));
    }

    [Fact]
    public void Create_SinObjetivo_DebeRechazarse()
    {
        Assert.Throws<ArgumentException>(() =>
            AdminAuditEntry.Create(
                Guid.NewGuid(), AdminAuditAction.CuentaSuspendida, Guid.Empty, null, null, Now));
    }

    [Fact]
    public void Create_ConDetalleDemasiadoLargo_DebeRechazarse()
    {
        var detail = new string('a', AdminAuditEntry.MaxDetailLength + 1);

        Assert.Throws<ArgumentException>(() =>
            AdminAuditEntry.Create(
                Guid.NewGuid(), AdminAuditAction.CuentaEditada, Guid.NewGuid(), detail, null, Now));
    }

    [Fact]
    public void Restore_DebeConservarTodosLosCampos()
    {
        var id = Guid.NewGuid();
        var actor = Guid.NewGuid();
        var target = Guid.NewGuid();

        var entry = AdminAuditEntry.Restore(
            id, actor, AdminAuditAction.CuentaEliminada, target, null, null, Now);

        Assert.Equal(id, entry.Id);
        Assert.Equal(AdminAuditAction.CuentaEliminada, entry.Action);
        Assert.Null(entry.Detail);
    }
}
