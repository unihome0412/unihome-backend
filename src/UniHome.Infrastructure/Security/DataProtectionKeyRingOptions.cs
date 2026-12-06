using System.Security.Cryptography;

namespace UniHome.Infrastructure.Security;

/// <summary>
/// Configuración del key ring compartido de ASP.NET Core Data Protection.
/// La clave de cifrado en reposo es independiente de JWT, de la clave
/// documental y de cualquier otra clave de aplicación. Fuera de Development es
/// obligatoria; en Development se genera una efímera si no está configurada.
/// </summary>
public sealed class DataProtectionKeyRingOptions
{
    public const string SectionName = "DataProtection";
    public const string ApplicationName = "UniHome";
    public const int KeyBytes = 32;
    public const int MaxKeyVersions = 6;

    public string KeyEncryptionKey { get; set; } = string.Empty;

    public int CurrentKeyVersion { get; set; } = 1;

    /// <summary>Claves anteriores en Base64, ordenadas de la versión 1 a N-1.</summary>
    public List<string> PreviousEncryptionKeys { get; set; } = [];

    public bool EphemeralKey { get; set; }

    /// <summary>
    /// True cuando Producción arrancó sin clave. Swagger se desactiva en
    /// Program; no se usa un key ring compartido inseguro.
    /// </summary>
    public bool Misconfigured { get; set; }

    public byte[] GetKeyBytes(int version)
    {
        if (version == CurrentKeyVersion)
        {
            return ParseKey(KeyEncryptionKey, "KeyEncryptionKey");
        }

        var index = version - 1;

        if (version < 1 || index >= PreviousEncryptionKeys.Count)
        {
            throw new InvalidOperationException(
                $"No existe una clave de Data Protection para la versión {version}.");
        }

        return ParseKey(PreviousEncryptionKeys[index], $"PreviousEncryptionKeys[{index}]");
    }

    public bool HasValidEncryptionKey()
    {
        try
        {
            return ParseKey(KeyEncryptionKey, "KeyEncryptionKey").Length == KeyBytes;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public bool IsValid() =>
        HasValidEncryptionKey() &&
        CurrentKeyVersion is >= 1 and <= MaxKeyVersions &&
        PreviousEncryptionKeys.Count == CurrentKeyVersion - 1 &&
        PreviousEncryptionKeys.All(IsValidKey);

    public static string CreateEphemeralKey() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(KeyBytes));

    private static bool IsValidKey(string value)
    {
        try
        {
            return ParseKey(value, "PreviousEncryptionKeys").Length == KeyBytes;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static byte[] ParseKey(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(
                $"{SectionName}:{name} es obligatoria.");
        }

        try
        {
            var bytes = Convert.FromBase64String(value);
            return bytes.Length == KeyBytes
                ? bytes
                : throw new InvalidOperationException(
                    $"{SectionName}:{name} debe contener {KeyBytes} bytes en Base64.");
        }
        catch (FormatException)
        {
            throw new InvalidOperationException(
                $"{SectionName}:{name} debe ser Base64 válido.");
        }
    }
}
