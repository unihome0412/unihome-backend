using System.Net;
using System.Security.Cryptography;
using CloudinaryDotNet;
using CloudinaryDotNet.Actions;
using Microsoft.Extensions.Options;
using UniHome.Application.Identity.Exceptions;
using UniHome.Application.Units.Abstractions;
using UniHome.Infrastructure.Configuration;
using UniHome.Infrastructure.Storage;
using UniHome.IntegrationTests.TestSupport;

namespace UniHome.IntegrationTests;

/// <summary>
/// Prueba real de Cloudinary Free. Si faltan credenciales se omite y se reporta
/// como PENDIENTE; si se activa con la bandera y faltan credenciales, falla.
/// </summary>
public sealed class CloudinaryPersistenceTests
{
    // PNG RGB 2x2 auténtico, sin texto, EXIF ni datos personales.
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAFElEQVR42mP4z8DAAMb//0MZUA4Aep8J9x7TI9wAAAAASUVORK5CYII=");

    [CloudinaryIntegrationFact]
    public async Task SubidaLecturaYEliminacionReales_DebenFuncionar()
    {
        var credentials = CloudinaryIntegrationEnvironment.RequireConfiguration();
        var options = Options.Create(new CloudinaryOptions
        {
            CloudName = credentials.CloudName,
            ApiKey = credentials.ApiKey,
            ApiSecret = credentials.ApiSecret,
            Folder = "unihome/integration-tests",
            TimeoutSeconds = 30
        });
        using var client = new CloudinaryPhotoClient(options);
        var storage = new CloudinaryUnitPhotoStorage(client, options);
        var admin = new Cloudinary(new Account(
            credentials.CloudName,
            credentials.ApiKey,
            credentials.ApiSecret));
        using var deletionTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        string? storageKey = null;
        string? authenticatedUrl = null;
        var deleted = false;

        try
        {
            StoredUnitPhoto stored;
            try
            {
                await using var upload = new MemoryStream(Png);
                stored = await storage.SaveAsync(upload, "image/png");
            }
            catch (StorageUnavailableException exception)
                when (exception.InnerException is CloudinaryProviderException provider)
            {
                Assert.Fail(
                    "Cloudinary upload failed. " +
                    $"HTTP={provider.StatusCode?.ToString() ?? "sin respuesta"}; " +
                    $"Categoría={provider.Category}; Detalle={provider.Message}");
                return;
            }

            storageKey = stored.StorageKey;

            Assert.StartsWith("unihome/integration-tests/", stored.StorageKey);
            Assert.Equal(Png.Length, stored.SizeBytes);
            Assert.Equal(
                Convert.ToHexString(SHA256.HashData(Png)),
                stored.Sha256);

            var storedResource = await GetResourceAsync(
                admin,
                stored.StorageKey,
                deletionTimeout.Token);
            Assert.Equal(stored.StorageKey, storedResource.PublicId);
            Assert.Equal("authenticated", storedResource.Type);
            Assert.Equal(ResourceType.Image, storedResource.ResourceType);
            Assert.Equal(2, storedResource.Width);
            Assert.Equal(2, storedResource.Height);

            var content = await storage.ReadAsync(stored.StorageKey);
            Assert.NotNull(content);
            Assert.StartsWith("image/", content.ContentType, StringComparison.Ordinal);
            await using var downloaded = content.Content;
            using var memory = new MemoryStream();
            await downloaded.CopyToAsync(memory);
            Assert.True(
                CloudinaryImageIntegrity.AreVisuallyEquivalent(Png, memory.ToArray()),
                "La imagen entregada no conserva dimensiones, píxeles y transparencia del original.");

            authenticatedUrl = storage.GetReadUrl(stored.StorageKey);
            Assert.Contains("/api/v1/fotos/", authenticatedUrl);

            // La URL directa sin firma no debe entregar el asset authenticated.
            var unsignedUrl =
                $"https://res.cloudinary.com/{Uri.EscapeDataString(credentials.CloudName)}" +
                $"/image/authenticated/{stored.StorageKey}";
            using var http = new HttpClient(new SocketsHttpHandler
            {
                AllowAutoRedirect = false
            });
            using var unsignedResponse = await http.GetAsync(unsignedUrl);
            Assert.Contains(
                unsignedResponse.StatusCode,
                new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.NotFound });

            // La eliminación se comprueba contra el Admin API, no contra la CDN.
            // La URL firmada puede seguir servida desde caché aunque el binario
            // ya no exista; Cloudinary no invalida signed URLs por defecto.
            await storage.DeleteAsync(storageKey, deletionTimeout.Token);
            await AssertStorageAbsentAsync(admin, storageKey, deletionTimeout.Token);
            deleted = true;

            // Destroy de un recurso ya ausente debe ser idempotente.
            await storage.DeleteAsync(storageKey, deletionTimeout.Token);
            await AssertStorageAbsentAsync(admin, storageKey, deletionTimeout.Token);
        }
        finally
        {
            if (!deleted && !string.IsNullOrWhiteSpace(storageKey))
            {
                try
                {
                    await storage.DeleteAsync(storageKey, CancellationToken.None);
                }
                catch (Exception)
                {
                    // La limpieza no oculta el error original.
                }
            }
        }
    }

    private static Task AssertStorageAbsentAsync(
        Cloudinary admin,
        string publicId,
        CancellationToken cancellationToken) =>
        CloudinaryPolling.PollUntilAsync(
            async token =>
            {
                var resource = await GetResourceAsync(admin, publicId, token);

                if (resource.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    throw new InvalidOperationException(
                        "La credencial de integración no puede consultar el recurso; " +
                        "se requiere lectura de Admin API para verificar el borrado.");
                }

                return resource.StatusCode == HttpStatusCode.NotFound &&
                       resource.PublicId is null;
            },
            TimeSpan.FromSeconds(30),
            cancellationToken);

    private static Task<GetResourceResult> GetResourceAsync(
        Cloudinary admin,
        string publicId,
        CancellationToken cancellationToken) =>
        admin.GetResourceAsync(
            new GetResourceParams(publicId)
            {
                ResourceType = ResourceType.Image,
                Type = "authenticated"
            },
            cancellationToken);
}
