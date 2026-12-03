using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using UniHome.Domain.Chat;
using UniHome.Domain.Devices;
using UniHome.Domain.Units;

namespace UniHome.IntegrationTests;

/// <summary>
/// EP-M14-01/02: registro y baja de tokens push, y entrega del aviso push al
/// enviar un mensaje de chat. La Expo Push API se sustituye por
/// <see cref="TestSupport.CapturingPushNotificationSender"/>.
/// </summary>
public sealed class DevicesEndpointTests : IClassFixture<UniHomeApiFactory>
{
    private const string Route = "/api/v1/dispositivos/push-token";
    private static readonly TimeSpan PushTimeout = TimeSpan.FromSeconds(10);

    private readonly UniHomeApiFactory _factory;
    private readonly HttpClient _client;

    public DevicesEndpointTests(UniHomeApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private static string NewToken() => $"ExponentPushToken[{Guid.NewGuid():N}]";

    private async Task<(Guid AccountId, string AccessToken)> SeedSessionAsync()
    {
        var account = await AuthTestHelpers.SeedAccountAsync(_factory, AuthTestHelpers.UniqueEmail());
        return (account.Id, AuthTestHelpers.CreateSessionToken(_factory, account.Id));
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string? accessToken, object body)
    {
        var request = new HttpRequestMessage(method, Route) { Content = JsonContent.Create(body) };
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        return _client.SendAsync(request);
    }

    [Fact]
    public async Task Registrar_TokenValido_Responde204YLoGuardaParaLaCuentaDelJwt()
    {
        var (accountId, accessToken) = await SeedSessionAsync();
        var token = NewToken();

        using var response = await SendAsync(HttpMethod.Post, accessToken, new { token, plataforma = "android" });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var stored = _factory.PushTokens.Find(token);
        Assert.NotNull(stored);
        Assert.Equal(accountId, stored!.AccountId);
        Assert.Equal(PushPlatform.Android, stored.Platform);
    }

    [Fact]
    public async Task Registrar_IgnoraCualquierAccountIdEnElBody()
    {
        var (accountId, accessToken) = await SeedSessionAsync();
        var token = NewToken();

        using var response = await SendAsync(
            HttpMethod.Post,
            accessToken,
            new { token, plataforma = "ios", accountId = Guid.NewGuid() });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(accountId, _factory.PushTokens.Find(token)!.AccountId);
    }

    [Fact]
    public async Task Registrar_MismoTelefonoConOtraCuenta_ReasignaElToken()
    {
        var first = await SeedSessionAsync();
        var second = await SeedSessionAsync();
        var token = NewToken();

        using var firstResponse = await SendAsync(HttpMethod.Post, first.AccessToken, new { token, plataforma = "android" });
        using var secondResponse = await SendAsync(HttpMethod.Post, second.AccessToken, new { token, plataforma = "android" });

        Assert.Equal(HttpStatusCode.NoContent, secondResponse.StatusCode);
        Assert.Equal(second.AccountId, _factory.PushTokens.Find(token)!.AccountId);
        Assert.Empty(await _factory.PushTokens.ListByAccountAsync(first.AccountId));
    }

    [Theory]
    [InlineData(null, "android")]
    [InlineData("", "android")]
    [InlineData("token-cualquiera", "android")]
    [InlineData("ExponentPushToken[abc]", "web")]
    [InlineData("ExponentPushToken[abc]", null)]
    public async Task Registrar_EntradaInvalida_Responde400(string? token, string? plataforma)
    {
        var (_, accessToken) = await SeedSessionAsync();

        using var response = await SendAsync(HttpMethod.Post, accessToken, new { token, plataforma });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Registrar_CuerpoMayorA2KB_Responde413()
    {
        var (_, accessToken) = await SeedSessionAsync();
        var oversized = $"{{\"token\":\"ExponentPushToken[abc]\",\"plataforma\":\"android\",\"relleno\":\"{new string('x', 3000)}\"}}";
        using var request = new HttpRequestMessage(HttpMethod.Post, Route)
        {
            Content = new StringContent(oversized, Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task SinSesion_AmbasOperaciones_Responden401()
    {
        var token = NewToken();

        using var post = await SendAsync(HttpMethod.Post, null, new { token, plataforma = "android" });
        using var delete = await SendAsync(HttpMethod.Delete, null, new { token });

        Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, delete.StatusCode);
        // El middleware global marca no-store en toda la ruta, también en errores.
        Assert.Equal("no-store", post.Headers.CacheControl?.ToString());
        Assert.Equal("no-store", delete.Headers.CacheControl?.ToString());
        Assert.Null(_factory.PushTokens.Find(token));
    }

    [Fact]
    public async Task Eliminar_TokenPropio_Responde204YLoBorra()
    {
        var (_, accessToken) = await SeedSessionAsync();
        var token = NewToken();
        using var register = await SendAsync(HttpMethod.Post, accessToken, new { token, plataforma = "android" });

        using var response = await SendAsync(HttpMethod.Delete, accessToken, new { token });
        using var again = await SendAsync(HttpMethod.Delete, accessToken, new { token });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        Assert.Null(_factory.PushTokens.Find(token));
    }

    [Fact]
    public async Task Eliminar_TokenDeOtraCuenta_Responde204SinBorrarlo()
    {
        var owner = await SeedSessionAsync();
        var attacker = await SeedSessionAsync();
        var token = NewToken();
        using var register = await SendAsync(HttpMethod.Post, owner.AccessToken, new { token, plataforma = "android" });

        using var response = await SendAsync(HttpMethod.Delete, attacker.AccessToken, new { token });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(owner.AccountId, _factory.PushTokens.Find(token)!.AccountId);
    }

    [Fact]
    public async Task Eliminar_TokenInvalido_Responde400()
    {
        var (_, accessToken) = await SeedSessionAsync();

        using var response = await SendAsync(HttpMethod.Delete, accessToken, new { token = "no-es-un-token" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task EliminarCuenta_BorraEnCascadaSusTokensPush()
    {
        var email = AuthTestHelpers.UniqueEmail();
        var account = await AuthTestHelpers.SeedAccountAsync(_factory, email);
        var accessToken = AuthTestHelpers.CreateSessionToken(_factory, account.Id);
        var token = NewToken();
        using var register = await SendAsync(HttpMethod.Post, accessToken, new { token, plataforma = "android" });
        Assert.NotNull(_factory.PushTokens.Find(token));

        using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/v1/cuentas/mi-cuenta")
        {
            Content = JsonContent.Create(new
            {
                contrasena = AuthTestHelpers.Password,
                confirmacionPerdidaInformacion = true
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Null(_factory.PushTokens.Find(token));
    }

    [Fact]
    public async Task EnviarMensajeDeChat_EntregaPushAlOtroParticipanteSinElTextoDelMensaje()
    {
        var owner = await SeedSessionAsync();
        var requester = await SeedSessionAsync();
        var ownerPhone = NewToken();
        var requesterPhone = NewToken();
        using var ownerRegister = await SendAsync(HttpMethod.Post, owner.AccessToken, new { token = ownerPhone, plataforma = "android" });
        using var requesterRegister = await SendAsync(HttpMethod.Post, requester.AccessToken, new { token = requesterPhone, plataforma = "ios" });

        var unit = Unit.Create(
            Guid.NewGuid(), owner.AccountId, Guid.NewGuid(), UnitType.Departamento, Occupancy.Compartida,
            3, 4200m, 40m, ForWhom.Mixto, BathroomType.Compartido, FurnitureType.SinMuebles,
            furnitureItems: null, template: null, DateTimeOffset.UtcNow);
        await _factory.Units.AddAsync(unit);
        var conversation = Conversation.Start(unit.Id, owner.AccountId, requester.AccountId, DateTimeOffset.UtcNow);
        await _factory.Conversations.SaveAsync(conversation);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/conversaciones/{conversation.Id}/mensajes")
        {
            Content = JsonContent.Create(new { texto = "Hola, ¿sigue disponible la habitación?" })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", requester.AccessToken);
        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var push = await _factory.PushSender.WaitForTokenAsync(ownerPhone, PushTimeout);
        Assert.NotNull(push);
        Assert.StartsWith("Nuevo mensaje de ", push!.Title, StringComparison.Ordinal);
        Assert.Equal("Toca para ver el mensaje", push.Body);
        Assert.Equal(conversation.Id, Guid.Parse(push.Data["conversationId"]));
        Assert.Equal("Departamento Compartido", push.Data["unitTitle"]);
        Assert.False(string.IsNullOrWhiteSpace(push.Data["otherName"]));
        // El texto del mensaje no va en ningún campo del aviso (title, body ni data).
        Assert.DoesNotContain("disponible", push.Title, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("disponible", push.Body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(push.Data.Values, value => value.Contains("disponible", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(_factory.PushSender.Sent, message => message.Token == requesterPhone);

        // La respuesta del chat no cambia por el push.
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Hola, ¿sigue disponible la habitación?", json.RootElement.GetProperty("texto").GetString());
    }
}
