using UniHome.Application.Devices;
using UniHome.Application.Devices.Abstractions;
using UniHome.Domain.Accounts;
using UniHome.Domain.Devices;
using UniHome.UnitTests.TestSupport;

namespace UniHome.UnitTests.Application;

public sealed class PushNotificationDispatcherTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private sealed record Setup(
        InMemoryAccountRepository Accounts,
        FakeDevicePushTokenRepository Tokens,
        FakePushNotificationSender Sender,
        PushNotificationDispatcher Dispatcher,
        Account Recipient,
        Account SenderAccount);

    private static async Task<Setup> CreateAsync(AccountStatus recipientStatus = AccountStatus.Active)
    {
        var accounts = new InMemoryAccountRepository();
        var recipient = CreateAccount("Ana López", "ana@uni.edu", recipientStatus);
        var sender = CreateAccount("Valeria Ruiz", "valeria@uni.edu", AccountStatus.Active);
        await accounts.AddAsync(recipient);
        await accounts.AddAsync(sender);

        var tokens = new FakeDevicePushTokenRepository();
        var pushSender = new FakePushNotificationSender();
        return new Setup(
            accounts,
            tokens,
            pushSender,
            new PushNotificationDispatcher(tokens, accounts, pushSender),
            recipient,
            sender);
    }

    private static Account CreateAccount(string name, string email, AccountStatus status) =>
        Account.Restore(
            Guid.NewGuid(),
            name,
            EmailAddress.Create(email),
            new DateOnly(2004, 5, 10),
            Gender.Mujer,
            "hash:Clave1234",
            new PrivacyAcceptance("2026-01", Now),
            status,
            isEmailConfirmed: true,
            Now,
            Now,
            emailVerification: null,
            verificationResendAttempts: []);

    [Fact]
    public async Task Dispatch_MensajeDeChat_EnviaATodosLosTokensDelDestinatarioConNombreYConversacion()
    {
        var setup = await CreateAsync();
        var conversationId = Guid.NewGuid();
        await setup.Tokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[tel1]", setup.Recipient.Id, PushPlatform.Android, Now));
        await setup.Tokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[tel2]", setup.Recipient.Id, PushPlatform.Ios, Now));
        await setup.Tokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[remitente]", setup.SenderAccount.Id, PushPlatform.Android, Now));

        await setup.Dispatcher.DispatchAsync(new ChatMessagePushJob(
            setup.Recipient.Id, setup.SenderAccount.Id, conversationId, "Hola, ¿sigue disponible la habitación?"));

        Assert.Equal(2, setup.Sender.Sent.Count);
        Assert.Equal(
            ["ExponentPushToken[tel1]", "ExponentPushToken[tel2]"],
            setup.Sender.Sent.Select(message => message.Token).Order());
        Assert.All(setup.Sender.Sent, message =>
        {
            Assert.Equal("Nuevo mensaje de Valeria Ruiz", message.Title);
            Assert.Equal("Hola, ¿sigue disponible la habitación?", message.Body);
            Assert.Equal(conversationId.ToString("D"), message.Data["conversationId"]);
            Assert.Equal("Valeria Ruiz", message.Data["otherName"]);
            // HU-070: nunca correo ni teléfono en el aviso.
            Assert.DoesNotContain(message.Data.Values, value => value.Contains('@', StringComparison.Ordinal));
        });
    }

    [Fact]
    public async Task Dispatch_ExpoReportaDeviceNotRegistered_BorraSoloEseToken()
    {
        var setup = await CreateAsync();
        await setup.Tokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[vivo]", setup.Recipient.Id, PushPlatform.Android, Now));
        await setup.Tokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[desinstalado]", setup.Recipient.Id, PushPlatform.Android, Now));
        setup.Sender.UnregisteredTokens.Add("ExponentPushToken[desinstalado]");

        await setup.Dispatcher.DispatchAsync(new ChatMessagePushJob(
            setup.Recipient.Id, setup.SenderAccount.Id, Guid.NewGuid(), "Hola"));

        var remaining = await setup.Tokens.ListByAccountAsync(setup.Recipient.Id);
        Assert.Equal("ExponentPushToken[vivo]", Assert.Single(remaining).Token);
    }

    [Fact]
    public async Task Dispatch_DestinatarioSinTokens_NoLlamaAlProveedor()
    {
        var setup = await CreateAsync();

        await setup.Dispatcher.DispatchAsync(new ChatMessagePushJob(
            setup.Recipient.Id, setup.SenderAccount.Id, Guid.NewGuid(), "Hola"));

        Assert.Empty(setup.Sender.Sent);
    }

    [Theory]
    [InlineData(AccountStatus.Suspended)]
    [InlineData(AccountStatus.Deleted)]
    public async Task Dispatch_DestinatarioNoActivo_NoEnvia(AccountStatus status)
    {
        var setup = await CreateAsync(status);
        await setup.Tokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[tel1]", setup.Recipient.Id, PushPlatform.Android, Now));

        await setup.Dispatcher.DispatchAsync(new ChatMessagePushJob(
            setup.Recipient.Id, setup.SenderAccount.Id, Guid.NewGuid(), "Hola"));

        Assert.Empty(setup.Sender.Sent);
    }

    [Fact]
    public async Task Dispatch_RemitenteInexistente_UsaNombreGenericoYRecortaElCuerpo()
    {
        var setup = await CreateAsync();
        await setup.Tokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[tel1]", setup.Recipient.Id, PushPlatform.Android, Now));

        await setup.Dispatcher.DispatchAsync(new ChatMessagePushJob(
            setup.Recipient.Id, Guid.NewGuid(), Guid.NewGuid(), new string('x', 500)));

        var message = Assert.Single(setup.Sender.Sent);
        Assert.Equal("Nuevo mensaje de UniHome", message.Title);
        Assert.Equal(PushNotificationDispatcher.MaxBodyLength, message.Body.Length);
    }
}
