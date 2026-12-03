namespace UniHome.Infrastructure.Configuration;

/// <summary>
/// Envío de notificaciones push vía Expo Push API. El backend no guarda
/// credenciales de Firebase: Expo entrega por FCM V1 con la llave subida en
/// expo.dev. <see cref="ExpoAccessToken"/> solo hace falta si se activa
/// "Enhanced Push Security" en Expo y debe venir de variables de entorno o
/// User Secrets, nunca del repositorio.
/// </summary>
public sealed class PushOptions
{
    public const string SectionName = "Push";
    public const string DefaultEndpoint = "https://exp.host/--/api/v2/push/send";
    public const int DefaultTimeoutSeconds = 10;
    public const int DefaultQueueCapacity = 1000;

    /// <summary>
    /// Apagado por defecto en código; <c>appsettings.json</c> lo enciende y
    /// <c>appsettings.Development.json</c> lo apaga (DAST/RESTler en CI). Con el
    /// push apagado los endpoints siguen guardando tokens, solo no se envía.
    /// </summary>
    public bool Enabled { get; set; }

    public string Endpoint { get; set; } = DefaultEndpoint;

    public string? ExpoAccessToken { get; set; }

    public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;

    public int QueueCapacity { get; set; } = DefaultQueueCapacity;

    /// <summary>Solo se acepta un endpoint absoluto <c>https</c>.</summary>
    public bool TryGetEndpoint(out Uri endpoint)
    {
        if (Uri.TryCreate(Endpoint, UriKind.Absolute, out var parsed) &&
            parsed.Scheme == Uri.UriSchemeHttps)
        {
            endpoint = parsed;
            return true;
        }

        endpoint = null!;
        return false;
    }
}
