using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UniHome.Application.Devices.Abstractions;
using UniHome.Infrastructure.Configuration;

namespace UniHome.Infrastructure.Push;

/// <summary>
/// Adaptador de la Expo Push API (<c>POST /--/api/v2/push/send</c>). Envía en
/// lotes de hasta <see cref="MaxMessagesPerRequest"/> y devuelve los tokens que
/// Expo marca con <c>DeviceNotRegistered</c>. Un lote fallido (HTTP no exitoso
/// o respuesta ilegible) se registra y se omite sin lanzar, para no perder los
/// demás lotes. Los logs nunca incluyen tokens ni el contenido del mensaje.
/// </summary>
public sealed class ExpoPushNotificationSender : IPushNotificationSender
{
    public const int MaxMessagesPerRequest = 100;
    public const string DeviceNotRegisteredError = "DeviceNotRegistered";
    public const string AndroidChannelId = "default";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _httpClient;
    private readonly PushOptions _options;
    private readonly ILogger<ExpoPushNotificationSender> _logger;

    public ExpoPushNotificationSender(
        HttpClient httpClient,
        IOptions<PushOptions> options,
        ILogger<ExpoPushNotificationSender> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<PushSendResult> SendAsync(
        IReadOnlyList<PushMessage> messages,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);

        if (messages.Count == 0)
        {
            return PushSendResult.Empty;
        }

        if (!_options.TryGetEndpoint(out var endpoint))
        {
            _logger.LogWarning("Push:Endpoint no es una URL https válida; no se envió la notificación push.");
            return PushSendResult.Empty;
        }

        var unregistered = new List<string>();

        foreach (var batch in messages.Chunk(MaxMessagesPerRequest))
        {
            unregistered.AddRange(
                await SendBatchAsync(endpoint, batch, cancellationToken).ConfigureAwait(false));
        }

        return new PushSendResult(unregistered);
    }

    private async Task<IReadOnlyList<string>> SendBatchAsync(
        Uri endpoint,
        PushMessage[] batch,
        CancellationToken cancellationToken)
    {
        var payload = batch.Select(message => new ExpoPushMessage(
            message.Token,
            message.Title,
            message.Body,
            message.Data,
            Sound: "default",
            Priority: "high",
            ChannelId: AndroidChannelId)).ToArray();

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(payload, options: SerializerOptions)
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        if (!string.IsNullOrWhiteSpace(_options.ExpoAccessToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ExpoAccessToken);
        }

        using var response = await _httpClient
            .SendAsync(request, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning(
                "Expo rechazó un lote de notificaciones push. Estado={StatusCode} Mensajes={Count}",
                (int)response.StatusCode,
                batch.Length);
            return [];
        }

        ExpoPushResponse? body;
        try
        {
            body = await response.Content
                .ReadFromJsonAsync<ExpoPushResponse>(SerializerOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            _logger.LogWarning("Expo devolvió una respuesta push ilegible. Mensajes={Count}", batch.Length);
            return [];
        }

        var tickets = body?.Data ?? [];
        var unregistered = new List<string>();
        var errors = 0;

        // Expo devuelve un ticket por mensaje, en el mismo orden del envío.
        for (var index = 0; index < tickets.Count && index < batch.Length; index++)
        {
            var ticket = tickets[index];
            if (!string.Equals(ticket.Status, "error", StringComparison.Ordinal))
            {
                continue;
            }

            errors++;
            if (string.Equals(ticket.Details?.Error, DeviceNotRegisteredError, StringComparison.Ordinal))
            {
                unregistered.Add(batch[index].Token);
            }
        }

        if (errors > 0)
        {
            _logger.LogInformation(
                "Expo reportó errores en tickets push. Errores={Errors} NoRegistrados={Unregistered} Mensajes={Count}",
                errors,
                unregistered.Count,
                batch.Length);
        }

        return unregistered;
    }

    private sealed record ExpoPushMessage(
        string To,
        string Title,
        string Body,
        IReadOnlyDictionary<string, string> Data,
        string Sound,
        string Priority,
        string ChannelId);

    private sealed record ExpoPushResponse(IReadOnlyList<ExpoPushTicket>? Data);

    private sealed record ExpoPushTicket(string? Status, string? Id, ExpoPushTicketDetails? Details);

    private sealed record ExpoPushTicketDetails(string? Error);
}
