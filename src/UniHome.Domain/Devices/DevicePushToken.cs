using System.Text.RegularExpressions;

namespace UniHome.Domain.Devices;

public enum PushPlatform
{
    Android,
    Ios
}

/// <summary>
/// M14: token de notificaciones push (<c>ExpoPushToken</c>) de un teléfono,
/// ligado a la cuenta que inició sesión en él. El token es la identidad: un
/// mismo teléfono solo puede pertenecer a una cuenta a la vez, así que volver
/// a registrarlo con otra cuenta lo reasigna en lugar de duplicarlo.
/// </summary>
public sealed partial class DevicePushToken
{
    public const int MaxTokenLength = 220;

    private DevicePushToken(string token, Guid accountId, PushPlatform platform, DateTimeOffset updatedAt)
    {
        Token = token;
        AccountId = accountId;
        Platform = platform;
        UpdatedAt = updatedAt;
    }

    public string Token { get; }
    public Guid AccountId { get; }
    public PushPlatform Platform { get; }
    public DateTimeOffset UpdatedAt { get; }

    /// <summary>
    /// Acepta solo el formato que emite Expo (<c>ExponentPushToken[...]</c> o
    /// <c>ExpoPushToken[...]</c>) con un identificador alfanumérico, guion o
    /// guion bajo. Así nunca se guarda contenido arbitrario ni se envía a un
    /// destino distinto de Expo.
    /// </summary>
    public static bool IsValidToken(string? token) =>
        token is not null &&
        token.Length <= MaxTokenLength &&
        TokenPattern().IsMatch(token);

    public static bool TryParsePlatform(string? value, out PushPlatform platform)
    {
        switch (value?.Trim().ToUpperInvariant())
        {
            case "ANDROID":
                platform = PushPlatform.Android;
                return true;
            case "IOS":
                platform = PushPlatform.Ios;
                return true;
            default:
                platform = default;
                return false;
        }
    }

    public static DevicePushToken Create(
        string token,
        Guid accountId,
        PushPlatform platform,
        DateTimeOffset now)
    {
        if (!IsValidToken(token))
        {
            throw new ArgumentException("El token push no tiene un formato válido.", nameof(token));
        }

        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("La cuenta es obligatoria.", nameof(accountId));
        }

        if (!Enum.IsDefined(platform))
        {
            throw new ArgumentOutOfRangeException(nameof(platform));
        }

        return new DevicePushToken(token, accountId, platform, now);
    }

    public static DevicePushToken Restore(
        string token,
        Guid accountId,
        PushPlatform platform,
        DateTimeOffset updatedAt) =>
        new(token, accountId, platform, updatedAt);

    [GeneratedRegex(@"^Expo(nent)?PushToken\[[A-Za-z0-9_\-]{1,200}\]$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex TokenPattern();
}
