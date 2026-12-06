using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UniHome.Infrastructure.Analysis;
using UniHome.Infrastructure.Configuration;
using UniHome.Infrastructure.Security;

namespace UniHome.UnitTests.Infrastructure;

/// <summary>
/// Pruebas de los caminos de fallo del key ring compartido y de los límites
/// temporales del análisis documental. No usan MongoDB ni servicios externos.
/// </summary>
public sealed class DataProtectionRepositoryHardeningTests
{
    private static readonly string Key1 =
        Convert.ToBase64String(Enumerable.Range(1, 32).Select(value => (byte)value).ToArray());

    private static readonly string Key2 =
        Convert.ToBase64String(Enumerable.Range(33, 32).Select(value => (byte)value).ToArray());

    [Fact]
    public void SinMongoFueraDeDevelopment_FallaCerrado()
    {
        Assert.Throws<InvalidOperationException>(() =>
            CreateRepository(
                new FakeStore(isAvailable: false),
                environmentName: "Production"));
    }

    [Fact]
    public void SinMongoEnDevelopment_UsaElKeyRingLocalDeDesarrollo()
    {
        var repository = CreateRepository(
            new FakeStore(isAvailable: false),
            environmentName: "Development");
        var element = new XElement("key", new XAttribute("id", Guid.NewGuid().ToString("N")),
            "material-de-prueba");

        repository.StoreElement(element, "prueba-" + Guid.NewGuid().ToString("N"));

        Assert.Contains(
            repository.GetAllElements(),
            stored => stored.Attribute("id")?.Value == element.Attribute("id")?.Value);
    }

    [Fact]
    public void KeyRingCorrupto_NoSeRegeneraSilenciosamente()
    {
        var cipher = CreateCipher();
        var store = new FakeStore(isAvailable: true);
        store.Upsert(new StoredDataProtectionKey(
            "clave-corrupta",
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(DataProtectionKeyCipher.NonceBytes)),
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(DataProtectionKeyCipher.TagBytes)),
            1));

        var repository = CreateRepository(store, "Production", cipher);

        Assert.Throws<InvalidOperationException>(() => repository.GetAllElements());
    }

    [Fact]
    public void StoreElement_RechazaElementoNuloYNombreVacio()
    {
        var repository = CreateRepository(new FakeStore(isAvailable: true), "Production");

        Assert.Throws<ArgumentNullException>(() => repository.StoreElement(null!, "clave"));
        Assert.Throws<ArgumentException>(() => repository.StoreElement(new XElement("key"), " "));
    }

    [Fact]
    public void Cipher_RechazaBase64InvalidoNonceInvalidoYVersionDesconocida()
    {
        var cipher = CreateCipher();
        var protectedXml = cipher.Encrypt("<key id=\"1\">material</key>");

        Assert.Throws<CryptographicException>(() =>
            cipher.Decrypt("no-base64", protectedXml.Nonce, protectedXml.Tag, 1));
        Assert.Throws<CryptographicException>(() =>
            cipher.Decrypt(
                protectedXml.Ciphertext,
                Convert.ToBase64String(new byte[1]),
                protectedXml.Tag,
                1));
        Assert.Throws<CryptographicException>(() =>
            cipher.Decrypt(
                protectedXml.Ciphertext,
                protectedXml.Nonce,
                protectedXml.Tag,
                2));
    }

    [Fact]
    public void KeyRingOptions_RechazaRotacionIncompletaYVersionInexistente()
    {
        var options = new DataProtectionKeyRingOptions
        {
            KeyEncryptionKey = Key1,
            CurrentKeyVersion = 2,
            PreviousEncryptionKeys = ["no-base64"]
        };

        Assert.False(options.IsValid());
        Assert.Throws<InvalidOperationException>(() =>
            new DataProtectionKeyRingOptions
            {
                KeyEncryptionKey = Key1,
                CurrentKeyVersion = 1
            }.GetKeyBytes(2));
        Assert.NotEmpty(DataProtectionKeyRingOptions.CreateEphemeralKey());
    }

    [Fact]
    public void DirectorioTemporal_AislaCreaYEliminaSinAfectarElAnalisis()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            $"unihome-temp-hardening-{Guid.NewGuid():N}");
        var options = new DocumentAnalysisOptions { TempDirectory = root };
        var directory = AnalysisTemporaryDirectory.Create("prueba", options);

        Assert.True(Directory.Exists(directory));
        Assert.StartsWith(root, directory, StringComparison.Ordinal);

        AnalysisTemporaryDirectory.TryDelete(directory);

        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public async Task LectorAcotado_CuandoYaSeAlcanzoElTope_SigueDrenandoSinAgregarTexto()
    {
        var content = new string('B', 20_000);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
        using var reader = new StreamReader(stream, Encoding.UTF8);

        var result = await BoundedStreamReader.ReadAsync(
            reader,
            1_000,
            CancellationToken.None);

        Assert.True(result.Truncated);
        Assert.Equal(1_000, result.Text.Length);
        Assert.All(result.Text, character => Assert.Equal('B', character));
    }

    private static DataProtectionXmlRepository CreateRepository(
        IDataProtectionKeyStore store,
        string environmentName,
        DataProtectionKeyCipher? cipher = null) =>
        new(
            store,
            cipher ?? CreateCipher(),
            new TestHostEnvironment(environmentName),
            NullLoggerFactory.Instance);

    private static DataProtectionKeyCipher CreateCipher() =>
        new(Options.Create(new DataProtectionKeyRingOptions
        {
            KeyEncryptionKey = Key1,
            CurrentKeyVersion = 1
        }));

    private sealed class FakeStore : IDataProtectionKeyStore
    {
        private readonly Dictionary<string, StoredDataProtectionKey> _keys =
            new(StringComparer.Ordinal);

        public FakeStore(bool isAvailable)
        {
            IsAvailable = isAvailable;
        }

        public bool IsAvailable { get; }

        public IReadOnlyList<StoredDataProtectionKey> ReadAll() => _keys.Values.ToArray();

        public void Upsert(StoredDataProtectionKey key) => _keys[key.FriendlyName] = key;
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public TestHostEnvironment(string environmentName)
        {
            EnvironmentName = environmentName;
        }

        public string EnvironmentName { get; set; }

        public string ApplicationName { get; set; } = "UniHome.UnitTests";

        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
