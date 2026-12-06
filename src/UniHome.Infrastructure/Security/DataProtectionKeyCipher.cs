using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace UniHome.Infrastructure.Security;

/// <summary>
/// Cifra el XML del key ring antes de persistirlo. AES-256-GCM autentica el
/// contenido y la versión de clave; no se reutilizan las claves de JWT ni las
/// claves documentales. El key ring de Data Protection sigue siendo la única
/// fuente de claves para cookies/antiforgery.
/// </summary>
internal sealed class DataProtectionKeyCipher
{
    public const int NonceBytes = 12;
    public const int TagBytes = 16;

    private static readonly byte[] AssociatedDataPrefix =
        "UniHome.DataProtection.KeyRing.v1|"u8.ToArray();

    private readonly byte[] _currentKey;
    private readonly int _currentVersion;
    private readonly IReadOnlyDictionary<int, byte[]> _previousKeys;

    public DataProtectionKeyCipher(IOptions<DataProtectionKeyRingOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var value = options.Value;
        _currentKey = value.GetKeyBytes(value.CurrentKeyVersion);
        _currentVersion = value.CurrentKeyVersion;
        _previousKeys = Enumerable
            .Range(1, Math.Max(0, value.CurrentKeyVersion - 1))
            .ToDictionary(
                version => version,
                version => value.GetKeyBytes(version));
    }

    public ProtectedKeyRingXml Encrypt(string plaintext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(plaintext);

        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        var ciphertext = new byte[plaintextBytes.Length];
        var tag = new byte[TagBytes];

        using var aes = new AesGcm(_currentKey, TagBytes);
        aes.Encrypt(
            nonce,
            plaintextBytes,
            ciphertext,
            tag,
            BuildAssociatedData(_currentVersion));

        return new ProtectedKeyRingXml(
            Convert.ToBase64String(ciphertext),
            Convert.ToBase64String(nonce),
            Convert.ToBase64String(tag),
            _currentVersion);
    }

    public string Decrypt(
        string ciphertextBase64,
        string nonceBase64,
        string tagBase64,
        int keyVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ciphertextBase64);
        ArgumentException.ThrowIfNullOrWhiteSpace(nonceBase64);
        ArgumentException.ThrowIfNullOrWhiteSpace(tagBase64);

        byte[] ciphertext;
        byte[] nonce;
        byte[] tag;

        try
        {
            ciphertext = Convert.FromBase64String(ciphertextBase64);
            nonce = Convert.FromBase64String(nonceBase64);
            tag = Convert.FromBase64String(tagBase64);
        }
        catch (FormatException)
        {
            throw new CryptographicException(
                "El contenedor cifrado de Data Protection no es Base64 válido.");
        }

        if (nonce.Length != NonceBytes || tag.Length != TagBytes)
        {
            throw new CryptographicException(
                "El contenedor cifrado de Data Protection no es válido.");
        }

        var key = GetKey(keyVersion);
        var plaintext = new byte[ciphertext.Length];

        try
        {
            using var aes = new AesGcm(key, TagBytes);
            aes.Decrypt(
                nonce,
                ciphertext,
                tag,
                plaintext,
                BuildAssociatedData(keyVersion));
            return Encoding.UTF8.GetString(plaintext);
        }
        catch (AuthenticationTagMismatchException)
        {
            throw new CryptographicException(
                "La integridad del key ring de Data Protection no es válida.");
        }
    }

    private byte[] GetKey(int version)
    {
        if (version == _currentVersion)
        {
            return _currentKey;
        }

        return _previousKeys.TryGetValue(version, out var key)
            ? key
            : throw new CryptographicException(
                "No existe una clave para descifrar esta versión del key ring.");
    }

    private static byte[] BuildAssociatedData(int version)
    {
        var suffix = Encoding.ASCII.GetBytes(version.ToString(
            System.Globalization.CultureInfo.InvariantCulture));
        var associatedData = new byte[AssociatedDataPrefix.Length + suffix.Length];
        AssociatedDataPrefix.CopyTo(associatedData, 0);
        suffix.CopyTo(associatedData, AssociatedDataPrefix.Length);
        return associatedData;
    }
}

internal sealed record ProtectedKeyRingXml(
    string Ciphertext,
    string Nonce,
    string Tag,
    int KeyVersion);
