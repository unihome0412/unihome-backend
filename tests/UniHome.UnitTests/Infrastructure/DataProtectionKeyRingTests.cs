using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using UniHome.Infrastructure.Security;

namespace UniHome.UnitTests.Infrastructure;

/// <summary>
/// Verifica que dos proveedores independientes, con el mismo repositorio de
/// claves, compartan el key ring y puedan validar el mismo artefacto protegido.
/// No usa una clave de JWT ni la clave documental.
/// </summary>
public sealed class DataProtectionKeyRingTests
{
    private static readonly string Key1 =
        Convert.ToBase64String(Enumerable.Range(1, 32).Select(value => (byte)value).ToArray());

    private static readonly string Key2 =
        Convert.ToBase64String(Enumerable.Range(33, 32).Select(value => (byte)value).ToArray());

    [Fact]
    public void DosProveedoresIndependientes_CompartenKeyRingYPuedenDescifrarElMismoToken()
    {
        var store = new FakeKeyStore();
        using var first = CreateProvider(store, Key1);
        using var second = CreateProvider(store, Key1);

        var firstProtector = first
            .GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("UniHome.Tests.CrossReplica");
        var secondProtector = second
            .GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("UniHome.Tests.CrossReplica");

        var protectedValue = firstProtector.Protect("antiforgery-token-value");

        Assert.Equal("antiforgery-token-value", secondProtector.Unprotect(protectedValue));
        Assert.NotEmpty(store.All);
        Assert.All(store.All, key =>
        {
            Assert.DoesNotContain("antiforgery-token-value", key.Ciphertext, StringComparison.Ordinal);
            Assert.DoesNotContain("<key", key.Ciphertext, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task Antiforgery_GeneradoEnUnaInstancia_SeValidaEnOtra()
    {
        var store = new FakeKeyStore();
        using var first = CreateProvider(store, Key1);
        using var second = CreateProvider(store, Key1);
        var firstAntiforgery = first.GetRequiredService<IAntiforgery>();
        var secondAntiforgery = second.GetRequiredService<IAntiforgery>();

        var firstContext = CreateContext(first);
        var tokens = firstAntiforgery.GetAndStoreTokens(firstContext);
        var cookie = firstContext.Response.Headers.SetCookie.ToString();

        Assert.False(string.IsNullOrWhiteSpace(tokens.RequestToken));
        Assert.False(string.IsNullOrWhiteSpace(cookie));

        var secondContext = CreateContext(second);
        secondContext.Request.Method = HttpMethods.Post;
        secondContext.Request.ContentType = "application/x-www-form-urlencoded";
        secondContext.Request.Headers.Cookie = cookie.Split(';', 2)[0];
        secondContext.Request.Form = new FormCollection(
            new Dictionary<string, StringValues>(StringComparer.Ordinal)
            {
                [tokens.FormFieldName] = tokens.RequestToken!
            });

        await secondAntiforgery.ValidateRequestAsync(secondContext);
    }

    [Fact]
    public void KeyRingCipher_RotaClavesYRechazaContenedorManipulado()
    {
        var first = new DataProtectionKeyCipher(Options.Create(
            new DataProtectionKeyRingOptions
            {
                KeyEncryptionKey = Key1,
                CurrentKeyVersion = 1
            }));
        var protectedXml = first.Encrypt("<key id=\"1\">material</key>");

        var rotated = new DataProtectionKeyCipher(Options.Create(
            new DataProtectionKeyRingOptions
            {
                KeyEncryptionKey = Key2,
                CurrentKeyVersion = 2,
                PreviousEncryptionKeys = [Key1]
            }));

        Assert.Equal(
            "<key id=\"1\">material</key>",
            rotated.Decrypt(
                protectedXml.Ciphertext,
                protectedXml.Nonce,
                protectedXml.Tag,
                protectedXml.KeyVersion));

        var tampered = protectedXml.Ciphertext[..^4] + "AAAA";
        Assert.Throws<CryptographicException>(() =>
            rotated.Decrypt(
                tampered,
                protectedXml.Nonce,
                protectedXml.Tag,
                protectedXml.KeyVersion));
    }

    [Fact]
    public void KeyRingOptions_RechazaClavesInvalidasYRotacionIncompleta()
    {
        Assert.True(new DataProtectionKeyRingOptions
        {
            KeyEncryptionKey = Key1
        }.IsValid());

        Assert.False(new DataProtectionKeyRingOptions
        {
            KeyEncryptionKey = string.Empty
        }.IsValid());

        Assert.False(new DataProtectionKeyRingOptions
        {
            KeyEncryptionKey = "no-base64"
        }.IsValid());

        Assert.False(new DataProtectionKeyRingOptions
        {
            KeyEncryptionKey = Key1,
            CurrentKeyVersion = 2
        }.IsValid());
    }

    private static ServiceProvider CreateProvider(FakeKeyStore store, string key)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment());
        services.Configure<DataProtectionKeyRingOptions>(options =>
        {
            options.KeyEncryptionKey = key;
            options.CurrentKeyVersion = 1;
        });
        services.AddSingleton<IDataProtectionKeyStore>(store);
        services.AddSingleton<DataProtectionKeyCipher>();
        services.AddSingleton<DataProtectionXmlRepository>();
        services.AddDataProtection()
            .SetApplicationName(DataProtectionKeyRingOptions.ApplicationName);
        services
            .AddOptions<KeyManagementOptions>()
            .Configure<DataProtectionXmlRepository>((options, repository) =>
                options.XmlRepository = repository);
        services.AddAntiforgery();

        return services.BuildServiceProvider(validateScopes: true);
    }

    private static DefaultHttpContext CreateContext(ServiceProvider provider) =>
        new()
        {
            RequestServices = provider
        };

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";

        public string ApplicationName { get; set; } = "UniHome.UnitTests";

        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FakeKeyStore : IDataProtectionKeyStore
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, StoredDataProtectionKey> _keys =
            new(StringComparer.Ordinal);

        public bool IsAvailable => true;

        public IReadOnlyList<StoredDataProtectionKey> All
        {
            get
            {
                lock (_gate)
                {
                    return _keys.Values.ToArray();
                }
            }
        }

        public IReadOnlyList<StoredDataProtectionKey> ReadAll() => All;

        public void Upsert(StoredDataProtectionKey key)
        {
            lock (_gate)
            {
                _keys[key.FriendlyName] = key;
            }
        }
    }
}
