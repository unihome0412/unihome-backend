using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UniHome.Application.Chat.SendMessage;
using UniHome.Application.Common;
using UniHome.Application.Devices;
using UniHome.Application.Devices.Abstractions;
using UniHome.Domain.Chat;
using UniHome.Infrastructure.Configuration;
using UniHome.Infrastructure.Push;
using UniHome.Infrastructure.Redis;
using UniHome.Domain.Accounts;
using UniHome.Domain.Devices;
using UniHome.Domain.Units;
using UniHome.UnitTests.TestSupport;

namespace UniHome.UnitTests.Application;

public sealed class PushNotificationDispatcherTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private sealed record Setup(
        InMemoryAccountRepository Accounts,
        FakeUnitRepository Units,
        FakeDevicePushTokenRepository Tokens,
        FakePushNotificationSender Sender,
        PushNotificationDispatcher Dispatcher,
        Account Recipient,
        Account SenderAccount,
        Unit Unit);

    private static async Task<Setup> CreateAsync(AccountStatus recipientStatus = AccountStatus.Active)
    {
        var accounts = new InMemoryAccountRepository();
        var recipient = CreateAccount("Ana López", "ana@uni.edu", recipientStatus);
        var sender = CreateAccount("Valeria Ruiz", "valeria@uni.edu", AccountStatus.Active);
        await accounts.AddAsync(recipient);
        await accounts.AddAsync(sender);

        var units = new FakeUnitRepository();
        var unit = CreateUnit(UnitType.Habitacion, Occupancy.Individual, recipient.Id);
        await units.AddAsync(unit);

        var tokens = new FakeDevicePushTokenRepository();
        var pushSender = new FakePushNotificationSender();
        return new Setup(
            accounts,
            units,
            tokens,
            pushSender,
            new PushNotificationDispatcher(tokens, accounts, units, pushSender),
            recipient,
            sender,
            unit);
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

    private static Unit CreateUnit(UnitType type, Occupancy occupancy, Guid ownerId) =>
        Unit.Create(
            Guid.NewGuid(), ownerId, Guid.NewGuid(), type, occupancy,
            occupancy == Occupancy.Individual ? 1 : 3, 3500m, 12m, ForWhom.Mixto,
            BathroomType.Privado, FurnitureType.SinMuebles,
            furnitureItems: null, template: null, Now);

    private static ChatMessagePushJob ChatJob(Setup setup, Guid conversationId) =>
        new(setup.Recipient.Id, setup.SenderAccount.Id, conversationId, setup.Unit.Id);

    [Fact]
    public async Task Dispatch_MensajeDeChat_EnviaATodosLosTokensDelDestinatarioConElDataQuePideLaApp()
    {
        var setup = await CreateAsync();
        var conversationId = Guid.NewGuid();
        await setup.Tokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[tel1]", setup.Recipient.Id, PushPlatform.Android, Now));
        await setup.Tokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[tel2]", setup.Recipient.Id, PushPlatform.Ios, Now));
        await setup.Tokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[remitente]", setup.SenderAccount.Id, PushPlatform.Android, Now));

        await setup.Dispatcher.DispatchAsync(ChatJob(setup, conversationId));

        Assert.Equal(
            ["ExponentPushToken[tel1]", "ExponentPushToken[tel2]"],
            setup.Sender.Sent.Select(message => message.Token).Order());
        Assert.All(setup.Sender.Sent, message =>
        {
            Assert.Equal("Nuevo mensaje de Valeria Ruiz", message.Title);
            Assert.Equal("Toca para ver el mensaje", message.Body);
            Assert.Equal(conversationId.ToString("D"), message.Data["conversationId"]);
            Assert.Equal("Valeria Ruiz", message.Data["otherName"]);
            Assert.Equal("Habitación Individual", message.Data["unitTitle"]);
            Assert.Equal(3, message.Data.Count);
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

        await setup.Dispatcher.DispatchAsync(ChatJob(setup, Guid.NewGuid()));

        var remaining = await setup.Tokens.ListByAccountAsync(setup.Recipient.Id);
        Assert.Equal("ExponentPushToken[vivo]", Assert.Single(remaining).Token);
    }

    [Fact]
    public async Task Dispatch_DestinatarioSinTokens_NoLlamaAlProveedor()
    {
        var setup = await CreateAsync();

        await setup.Dispatcher.DispatchAsync(ChatJob(setup, Guid.NewGuid()));

        Assert.Empty(setup.Sender.Sent);
    }

    [Theory]
    [InlineData(AccountStatus.Suspended)]
    [InlineData(AccountStatus.Deleted)]
    public async Task Dispatch_DestinatarioNoActivo_NoEnvia(AccountStatus status)
    {
        var setup = await CreateAsync(status);
        await setup.Tokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[tel1]", setup.Recipient.Id, PushPlatform.Android, Now));

        await setup.Dispatcher.DispatchAsync(ChatJob(setup, Guid.NewGuid()));

        Assert.Empty(setup.Sender.Sent);
    }

    [Fact]
    public async Task Dispatch_RemitenteYUnidadInexistentes_UsaNombreGenericoYOmiteUnitTitle()
    {
        var setup = await CreateAsync();
        await setup.Tokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[tel1]", setup.Recipient.Id, PushPlatform.Android, Now));

        await setup.Dispatcher.DispatchAsync(new ChatMessagePushJob(
            setup.Recipient.Id, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));

        var message = Assert.Single(setup.Sender.Sent);
        Assert.Equal("Nuevo mensaje de UniHome", message.Title);
        Assert.Equal(PushNotificationDispatcher.ChatMessageBody, message.Body);
        Assert.False(message.Data.ContainsKey("unitTitle"));
        Assert.True(message.Data.ContainsKey("conversationId"));
    }

    [Theory]
    [InlineData(UnitType.Habitacion, Occupancy.Individual, "Habitación Individual")]
    [InlineData(UnitType.Habitacion, Occupancy.Compartida, "Habitación Compartida")]
    [InlineData(UnitType.Departamento, Occupancy.Compartida, "Departamento Compartido")]
    [InlineData(UnitType.Estudio, Occupancy.Individual, "Estudio Individual")]
    public void BuildUnitTitle_UsaSoloTipoYOcupacion(UnitType type, Occupancy occupancy, string expected)
    {
        Assert.Equal(expected, PushNotificationDispatcher.BuildUnitTitle(CreateUnit(type, occupancy, Guid.NewGuid())));
    }

    private sealed class RecordingExpoHandler : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            Bodies.Add(body);
            using var document = JsonDocument.Parse(body);
            var tickets = string.Join(
                ',',
                Enumerable.Repeat("{\"status\":\"ok\",\"id\":\"t\"}", document.RootElement.GetArrayLength()));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"data\":[" + tickets + "]}", Encoding.UTF8, "application/json")
            };
        }
    }

    [Fact]
    public async Task FlujoCompleto_ElTextoDelMensajeDeChatNuncaLlegaAlJsonQueSeEnviaAExpo()
    {
        var setup = await CreateAsync();
        await setup.Tokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[tel1]", setup.Recipient.Id, PushPlatform.Android, Now));

        var conversations = new FakeConversationRepository();
        var conversation = Conversation.Start(setup.Unit.Id, setup.Recipient.Id, setup.SenderAccount.Id, Now);
        conversations.Items.Add(conversation);
        var queue = new CapturingPushNotificationQueue();
        var chat = new SendMessageService(
            conversations,
            new FakeMessageRepository(),
            new InMemoryDistributedRateLimiter(new FixedClock(Now)),
            new FixedClock(Now),
            queue);

        const string secretText = "Mi CLABE es 012345678901234567, nos vemos en Av. Juárez 15";
        var sent = await chat.SendAsync(setup.SenderAccount.Id, conversation.Id, secretText);
        Assert.Equal(OperationStatus.Success, sent.Status);

        var handler = new RecordingExpoHandler();
        var expo = new ExpoPushNotificationSender(
            new HttpClient(handler),
            Options.Create(new PushOptions { Enabled = true }),
            NullLogger<ExpoPushNotificationSender>.Instance);
        var dispatcher = new PushNotificationDispatcher(setup.Tokens, setup.Accounts, setup.Units, expo);

        await dispatcher.DispatchAsync(Assert.Single(queue.Jobs));

        var body = Assert.Single(handler.Bodies);
        Assert.DoesNotContain("CLABE", body, StringComparison.Ordinal);
        Assert.DoesNotContain("012345678901234567", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Juárez", body, StringComparison.Ordinal);
        // System.Text.Json escapa los acentos como secuencias \u: se revisa también esa forma.
        Assert.DoesNotContain("Ju\\u00E1rez", body, StringComparison.OrdinalIgnoreCase);

        using var document = JsonDocument.Parse(body);
        var message = Assert.Single(document.RootElement.EnumerateArray().ToArray());
        Assert.Equal("Nuevo mensaje de Valeria Ruiz", message.GetProperty("title").GetString());
        Assert.Equal("Toca para ver el mensaje", message.GetProperty("body").GetString());
        Assert.Equal(conversation.Id.ToString("D"), message.GetProperty("data").GetProperty("conversationId").GetString());
        Assert.Equal("Valeria Ruiz", message.GetProperty("data").GetProperty("otherName").GetString());
        Assert.Equal("Habitación Individual", message.GetProperty("data").GetProperty("unitTitle").GetString());
    }

    [Theory]
    [InlineData(VisitPushKind.NuevaSolicitud, "Tienes una nueva solicitud de visita")]
    [InlineData(VisitPushKind.CanceladaPorEstudiante, "Una visita fue cancelada")]
    [InlineData(VisitPushKind.Confirmada, "Tu visita fue confirmada")]
    [InlineData(VisitPushKind.Rechazada, "Tu solicitud de visita fue rechazada")]
    [InlineData(VisitPushKind.CanceladaPorArrendador, "Tu visita fue cancelada")]
    public async Task Dispatch_Visita_EnviaTextoFijoConVisitaIdYSinDatosPersonales(VisitPushKind kind, string body)
    {
        var setup = await CreateAsync();
        var visitId = Guid.NewGuid();
        await setup.Tokens.UpsertAsync(DevicePushToken.Create("ExponentPushToken[tel]", setup.Recipient.Id, PushPlatform.Android, Now));

        await setup.Dispatcher.DispatchAsync(new VisitPushJob(setup.Recipient.Id, visitId, kind));

        var message = Assert.Single(setup.Sender.Sent);
        Assert.Equal(PushNotificationDispatcher.VisitTitle, message.Title);
        Assert.Equal(body, message.Body);
        Assert.Equal(visitId.ToString("D"), message.Data["visitaId"]);
        Assert.Equal("visita", message.Data["tipo"]);
        Assert.Equal(2, message.Data.Count);
        Assert.DoesNotContain(setup.SenderAccount.FullName, message.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(setup.Recipient.FullName, message.Body, StringComparison.Ordinal);
        Assert.DoesNotContain('@', message.Body);
    }
}
