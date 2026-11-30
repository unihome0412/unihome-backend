using UniHome.Application.AdminAudit;
using UniHome.Application.Common;
using UniHome.Application.Identity.Admin;
using UniHome.Domain.AdminAudit;
using UniHome.UnitTests.TestSupport;

namespace UniHome.UnitTests.Application;

public sealed class EditAccountServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 10, 0, 0, TimeSpan.Zero);

    private static EditAccountService CreateService(
        InMemoryAccountRepository accounts,
        RecordingVerificationEmailSender? emailSender = null,
        FakeAdminAuditRepository? auditRepository = null) =>
        new(
            accounts,
            new FixedClock(Now),
            new FixedVerificationCodeGenerator("123456"),
            new Base64VerificationCodeProtector(),
            emailSender ?? new RecordingVerificationEmailSender(),
            new AdminAuditRecorder(auditRepository ?? new FakeAdminAuditRepository(), new FixedClock(Now)));

    [Fact]
    public async Task EditAsync_ConDatosValidos_ActualizaNombreYCorreo()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        await accounts.AddAsync(account);
        var service = CreateService(accounts);

        var result = await service.EditAsync(Guid.NewGuid(), account.Id, "Nuevo Nombre", "nuevo@uni.edu");

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal("Nuevo Nombre", result.Value!.FullName);
        Assert.Equal("nuevo@uni.edu", result.Value.Email.Value);
    }

    [Fact]
    public async Task EditAsync_CuentaInexistente_DevuelveNotFound()
    {
        var service = CreateService(new InMemoryAccountRepository());

        var result = await service.EditAsync(Guid.NewGuid(), Guid.NewGuid(), "Nombre", "correo@uni.edu");

        Assert.Equal(OperationStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task EditAsync_ConCorreoInvalido_DevuelveValidationFailed()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        await accounts.AddAsync(account);
        var service = CreateService(accounts);

        var result = await service.EditAsync(Guid.NewGuid(), account.Id, "Nombre", "no-es-un-correo");

        Assert.Equal(OperationStatus.ValidationFailed, result.Status);
        Assert.True(result.ValidationErrors.ContainsKey("correo"));
    }

    [Fact]
    public async Task EditAsync_ConNombreInvalido_DevuelveValidationFailed()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        await accounts.AddAsync(account);
        var service = CreateService(accounts);

        var result = await service.EditAsync(Guid.NewGuid(), account.Id, " ", "otro@uni.edu");

        Assert.Equal(OperationStatus.ValidationFailed, result.Status);
        Assert.True(result.ValidationErrors.ContainsKey("nombreCompleto"));
    }

    [Fact]
    public async Task EditAsync_ConCorreoYaUsadoPorOtraCuenta_DevuelveValidationFailed()
    {
        var accounts = new InMemoryAccountRepository();
        var existing = AccountTestData.Create("existente@uni.edu");
        await accounts.AddAsync(existing);
        var target = AccountTestData.Create("objetivo@uni.edu");
        await accounts.AddAsync(target);
        var service = CreateService(accounts);

        var result = await service.EditAsync(Guid.NewGuid(), target.Id, "Nombre", "existente@uni.edu");

        Assert.Equal(OperationStatus.ValidationFailed, result.Status);
        Assert.True(result.ValidationErrors.ContainsKey("correo"));
    }

    [Fact]
    public async Task EditAsync_ConElMismoCorreoPropio_DebePermitirlo()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        await accounts.AddAsync(account);
        var service = CreateService(accounts);

        var result = await service.EditAsync(Guid.NewGuid(), account.Id, "Nuevo Nombre", "ana@uni.edu");

        Assert.Equal(OperationStatus.Success, result.Status);
    }

    [Fact]
    public async Task EditAsync_ConElMismoCorreoPropio_NoTocaLaConfirmacionExistente()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu", emailConfirmed: true);
        await accounts.AddAsync(account);
        var emailSender = new RecordingVerificationEmailSender();
        var service = CreateService(accounts, emailSender);

        var result = await service.EditAsync(Guid.NewGuid(), account.Id, "Nuevo Nombre", "ana@uni.edu");

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.True(result.Value!.IsEmailConfirmed);
        Assert.Empty(emailSender.Messages);
    }

    [Fact]
    public async Task EditAsync_CambiaElCorreo_ResetaLaConfirmacionYEnviaUnVerificadorNuevo()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu", emailConfirmed: true);
        await accounts.AddAsync(account);
        var emailSender = new RecordingVerificationEmailSender();
        var service = CreateService(accounts, emailSender);

        var result = await service.EditAsync(Guid.NewGuid(), account.Id, "Nuevo Nombre", "nuevo@uni.edu");

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.False(result.Value!.IsEmailConfirmed);
        Assert.Null(result.Value.EmailConfirmedAt);
        var message = Assert.Single(emailSender.Messages);
        Assert.Equal("nuevo@uni.edu", message.Email);
    }

    [Fact]
    public async Task EditAsync_CambiaNombreYCorreo_RegistraLaBitacoraSinDatosPersonales()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu", emailConfirmed: true);
        await accounts.AddAsync(account);
        var auditRepository = new FakeAdminAuditRepository();
        var caller = Guid.NewGuid();
        var service = CreateService(accounts, auditRepository: auditRepository);

        var result = await service.EditAsync(caller, account.Id, "Nuevo Nombre", "nuevo@uni.edu");

        Assert.Equal(OperationStatus.Success, result.Status);
        var entry = Assert.Single(auditRepository.Items);
        Assert.Equal(caller, entry.ActorAccountId);
        Assert.Equal(AdminAuditAction.CuentaEditada, entry.Action);
        Assert.Equal(account.Id, entry.TargetAccountId);
        Assert.Equal("campos: correo, nombre", entry.Detail);
        Assert.DoesNotContain("nuevo@uni.edu", entry.Detail);
        Assert.DoesNotContain("Nuevo Nombre", entry.Detail);
        Assert.DoesNotContain("ana@uni.edu", entry.Detail);
    }

    [Fact]
    public async Task EditAsync_SinCambios_NoRegistraBitacora()
    {
        var accounts = new InMemoryAccountRepository();
        var account = AccountTestData.Create("ana@uni.edu");
        await accounts.AddAsync(account);
        var auditRepository = new FakeAdminAuditRepository();
        var service = CreateService(accounts, auditRepository: auditRepository);

        var result = await service.EditAsync(Guid.NewGuid(), account.Id, account.FullName, "ana@uni.edu");

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Empty(auditRepository.Items);
    }
}
