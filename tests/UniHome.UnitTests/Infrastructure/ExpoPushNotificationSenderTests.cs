using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UniHome.Application.Devices.Abstractions;
using UniHome.Infrastructure.Configuration;
using UniHome.Infrastructure.Push;

namespace UniHome.UnitTests.Infrastructure;

public sealed class ExpoPushNotificationSenderTests
{
    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string, HttpResponseMessage> _respond;

        public RecordingHandler(Func<HttpRequestMessage, string, HttpResponseMessage> respond)
        {
            _respond = respond;
        }

        public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request, body));
            return _respond(request, body);
        }
    }

    private static ExpoPushNotificationSender CreateSender(RecordingHandler handler, PushOptions? options = null) =>
        new(new HttpClient(handler), Options.Create(options ?? new PushOptions { Enabled = true }), NullLogger<ExpoPushNotificationSender>.Instance);

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static PushMessage Message(string token) =>
        new(token, "Nuevo mensaje de Valeria", "Hola", new Dictionary<string, string>
        {
            ["conversationId"] = "3f2504e0-4f89-11d3-9a0c-0305e82c3301",
            ["otherName"] = "Valeria"
        });

    private static string OkTickets(int count) =>
        "{\"data\":[" + string.Join(',', Enumerable.Repeat("{\"status\":\"ok\",\"id\":\"t\"}", count)) + "]}";

    [Fact]
    public async Task Send_ArmaElCuerpoQueEsperaExpo()
    {
        var handler = new RecordingHandler((_, _) => Json(OkTickets(1)));

        var result = await CreateSender(handler).SendAsync([Message("ExponentPushToken[abc]")]);

        Assert.Empty(result.UnregisteredTokens);
        var (request, body) = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(new Uri(PushOptions.DefaultEndpoint), request.RequestUri);
        Assert.Null(request.Headers.Authorization);

        using var document = JsonDocument.Parse(body);
        var message = Assert.Single(document.RootElement.EnumerateArray().ToArray());
        Assert.Equal("ExponentPushToken[abc]", message.GetProperty("to").GetString());
        Assert.Equal("Nuevo mensaje de Valeria", message.GetProperty("title").GetString());
        Assert.Equal("Hola", message.GetProperty("body").GetString());
        Assert.Equal("default", message.GetProperty("sound").GetString());
        Assert.Equal("default", message.GetProperty("channelId").GetString());
        Assert.Equal("high", message.GetProperty("priority").GetString());
        Assert.Equal(
            "3f2504e0-4f89-11d3-9a0c-0305e82c3301",
            message.GetProperty("data").GetProperty("conversationId").GetString());
    }

    [Fact]
    public async Task Send_ConAccessToken_EnviaAuthorizationBearer()
    {
        var handler = new RecordingHandler((_, _) => Json(OkTickets(1)));

        await CreateSender(handler, new PushOptions { Enabled = true, ExpoAccessToken = "expo-token-prueba" })
            .SendAsync([Message("ExponentPushToken[abc]")]);

        var authorization = Assert.Single(handler.Requests).Request.Headers.Authorization;
        Assert.Equal("Bearer", authorization!.Scheme);
        Assert.Equal("expo-token-prueba", authorization.Parameter);
    }

    [Fact]
    public async Task Send_TicketDeviceNotRegistered_DevuelveEseToken()
    {
        var handler = new RecordingHandler((_, _) => Json("""
            {"data":[
              {"status":"ok","id":"a"},
              {"status":"error","message":"no registrado","details":{"error":"DeviceNotRegistered"}},
              {"status":"error","message":"muy grande","details":{"error":"MessageTooBig"}}
            ]}
            """));

        var result = await CreateSender(handler).SendAsync(
        [
            Message("ExponentPushToken[ok]"),
            Message("ExponentPushToken[desinstalado]"),
            Message("ExponentPushToken[otro-error]")
        ]);

        Assert.Equal(["ExponentPushToken[desinstalado]"], result.UnregisteredTokens);
    }

    [Fact]
    public async Task Send_MasDeCienMensajes_LosEnviaEnLotes()
    {
        var handler = new RecordingHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body);
            return Json(OkTickets(document.RootElement.GetArrayLength()));
        });
        var messages = Enumerable.Range(0, 250).Select(i => Message($"ExponentPushToken[t{i}]")).ToArray();

        await CreateSender(handler).SendAsync(messages);

        Assert.Equal(
            [100, 100, 50],
            handler.Requests.Select(item => JsonDocument.Parse(item.Body).RootElement.GetArrayLength()));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "{}")]
    [InlineData(HttpStatusCode.TooManyRequests, "{}")]
    [InlineData(HttpStatusCode.OK, "no es json")]
    public async Task Send_RespuestaFallidaOIlegible_NoLanzaNiBorraTokens(HttpStatusCode status, string body)
    {
        var handler = new RecordingHandler((_, _) => new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        });

        var result = await CreateSender(handler).SendAsync([Message("ExponentPushToken[abc]")]);

        Assert.Empty(result.UnregisteredTokens);
    }

    [Theory]
    [InlineData("http://exp.host/--/api/v2/push/send")]
    [InlineData("no-es-url")]
    public async Task Send_EndpointSinHttps_NoEnviaNada(string endpoint)
    {
        var handler = new RecordingHandler((_, _) => Json(OkTickets(1)));

        var result = await CreateSender(handler, new PushOptions { Enabled = true, Endpoint = endpoint })
            .SendAsync([Message("ExponentPushToken[abc]")]);

        Assert.Empty(handler.Requests);
        Assert.Empty(result.UnregisteredTokens);
    }

    [Fact]
    public async Task Send_SinMensajes_NoLlamaAExpo()
    {
        var handler = new RecordingHandler((_, _) => Json(OkTickets(0)));

        await CreateSender(handler).SendAsync([]);

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public void Cola_ConPushApagado_NoEncola()
    {
        var queue = new PushNotificationQueue(Options.Create(new PushOptions { Enabled = false }));

        Assert.False(queue.TryEnqueue(new ChatMessagePushJob(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())));
        Assert.False(queue.Reader.TryRead(out _));
    }

    [Fact]
    public void Cola_Llena_DescartaSinLanzar()
    {
        var queue = new PushNotificationQueue(Options.Create(new PushOptions { Enabled = true, QueueCapacity = 1 }));

        var first = new ChatMessagePushJob(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Assert.True(queue.TryEnqueue(first));
        Assert.False(queue.TryEnqueue(new ChatMessagePushJob(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())));
        Assert.True(queue.Reader.TryRead(out var job));
        Assert.Equal(first, job);
    }
}
