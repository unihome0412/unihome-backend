using System.Diagnostics;
using System.Security.Cryptography;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace UniHome.Infrastructure.Security;

/// <summary>
/// Repositorio XML compartido para el key ring de Data Protection. El XML se
/// cifra antes de salir del proceso; MongoDB solo conserva el contenedor
/// autenticado. Si un registro está corrupto se falla cerrado en vez de generar
/// silenciosamente un key ring nuevo que invalide las cookies existentes.
/// </summary>
internal sealed class DataProtectionXmlRepository : IXmlRepository
{
    private readonly IDataProtectionKeyStore _store;
    private readonly FileSystemXmlRepository? _developmentFallback;
    private readonly DataProtectionKeyCipher _cipher;
    private readonly ILogger<DataProtectionXmlRepository> _logger;

    public DataProtectionXmlRepository(
        IDataProtectionKeyStore store,
        DataProtectionKeyCipher cipher,
        IHostEnvironment environment,
        ILoggerFactory loggerFactory)
    {
        _store = store;
        _cipher = cipher;
        _logger = loggerFactory.CreateLogger<DataProtectionXmlRepository>();

        if (!store.IsAvailable)
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException(
                    "MongoDB no está configurado para el key ring compartido de Data Protection.");
            }

            // Solo Development: si la fábrica local no tiene Mongo, se conserva
            // la comodidad del key ring en disco. Nunca se usa en Producción.
            _developmentFallback = new FileSystemXmlRepository(
                new DirectoryInfo(Path.Combine(
                    Path.GetTempPath(),
                    "unihome-data-protection-development")),
                loggerFactory);
        }
    }

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        if (_developmentFallback is not null)
        {
            return _developmentFallback.GetAllElements();
        }

        var stored = _store.ReadAll();
        var elements = new List<XElement>(stored.Count);

        foreach (var key in stored)
        {
            try
            {
                var xml = _cipher.Decrypt(
                    key.Ciphertext,
                    key.Nonce,
                    key.Tag,
                    key.KeyVersion);
                elements.Add(XElement.Parse(xml, LoadOptions.PreserveWhitespace));
            }
            catch (Exception exception) when (
                exception is CryptographicException or System.Xml.XmlException)
            {
                _logger.LogWarning(
                    "El key ring compartido de Data Protection no pudo descifrarse. " +
                    "Tipo={ExceptionType} TraceId={TraceId}",
                    exception.GetType().FullName,
                    Activity.Current?.Id);
                throw new InvalidOperationException(
                    "El key ring compartido de Data Protection es inválido.");
            }
        }

        return elements;
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentException.ThrowIfNullOrWhiteSpace(friendlyName);

        if (_developmentFallback is not null)
        {
            _developmentFallback.StoreElement(element, friendlyName);
            return;
        }

        var plaintext = element.ToString(SaveOptions.DisableFormatting);
        var protectedXml = _cipher.Encrypt(plaintext);
        _store.Upsert(
            new StoredDataProtectionKey(
                friendlyName,
                protectedXml.Ciphertext,
                protectedXml.Nonce,
                protectedXml.Tag,
                protectedXml.KeyVersion));
    }
}
