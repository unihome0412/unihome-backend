namespace UniHome.Infrastructure.Security;

internal sealed record StoredDataProtectionKey(
    string FriendlyName,
    string Ciphertext,
    string Nonce,
    string Tag,
    int KeyVersion);

/// <summary>
/// Persistencia compartida del key ring. La implementación de producción es
/// MongoDB; las pruebas usan un almacén en memoria con la misma semántica.
/// </summary>
internal interface IDataProtectionKeyStore
{
    /// <summary>False solo en Development cuando Mongo no está configurado.</summary>
    bool IsAvailable { get; }

    IReadOnlyList<StoredDataProtectionKey> ReadAll();

    void Upsert(StoredDataProtectionKey key);
}
