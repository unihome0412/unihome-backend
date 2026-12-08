using System.Diagnostics.CodeAnalysis;
using System.Net;
using CloudinaryDotNet;
using CloudinaryDotNet.Actions;
using Microsoft.Extensions.Options;
using UniHome.Infrastructure.Configuration;

namespace UniHome.Infrastructure.Storage;

/// <summary>
/// Adaptador del SDK oficial CloudinaryDotNet. Las imágenes se suben con
/// delivery type authenticated; las URLs firmadas se generan solo en servidor y
/// nunca se serializan al cliente. El flag incoming strip_profile elimina EXIF
/// (incluida ubicación GPS) antes de almacenar la imagen.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class CloudinaryPhotoClient : ICloudinaryPhotoClient, IDisposable
{
    private const int MaxDownloadBytes = 6 * 1024 * 1024;
    private const string CloudinaryDeliveryHost = "res.cloudinary.com";

    private readonly Cloudinary _cloudinary;
    private readonly HttpClient _httpClient;

    public CloudinaryPhotoClient(IOptions<CloudinaryOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var value = options.Value;

        _cloudinary = new Cloudinary(new Account(
            value.CloudName!,
            value.ApiKey!,
            value.ApiSecret!))
        {
            Api =
            {
                Timeout = checked(value.EffectiveTimeoutSeconds * 1000)
            }
        };

        _httpClient = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None
        })
        {
            Timeout = value.Timeout
        };
    }

    public async Task<string> UploadAsync(
        string fileName,
        string contentType,
        byte[] content,
        string publicId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(publicId);

        try
        {
            await using var stream = new MemoryStream(content, writable: false);
            var parameters = new ImageUploadParams
            {
                File = new FileDescription(fileName, stream),
                PublicId = publicId,
                Type = "authenticated",
                Overwrite = false,
                UniqueFilename = false,
                UseFilename = false,
                Transformation = new Transformation().Add("flags", "strip_profile")
            };
            var result = await _cloudinary
                .UploadAsync(parameters, cancellationToken)
                .ConfigureAwait(false);

            if (result.Error is not null || string.IsNullOrWhiteSpace(result.PublicId))
            {
                throw CloudinaryProviderException.FromStatusCode(
                    (int)result.StatusCode);
            }

            return result.PublicId;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (CloudinaryProviderException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw CloudinaryProviderException.FromTransport(exception);
        }
    }

    public async Task<CloudinaryDownload> DownloadAsync(
        string publicId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicId);

        try
        {
            var signedUrl = _cloudinary.Api.UrlImgUp
                .Type("authenticated")
                .Secure(true)
                .Signed(true)
                .BuildUrl(publicId);

            var deliveryUri = CreateTrustedDeliveryUri(signedUrl);

            using var response = await _httpClient
                .GetAsync(deliveryUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new CloudinaryDownload(404, null, null);
            }

            if ((int)response.StatusCode is >= 300 and < 400 ||
                !response.IsSuccessStatusCode)
            {
                throw CloudinaryProviderException.FromStatusCode(
                    (int)response.StatusCode);
            }

            var contentLength = response.Content.Headers.ContentLength;
            if (contentLength is > MaxDownloadBytes)
            {
                throw CloudinaryProviderException.FromUnidentifiedResponse();
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (string.IsNullOrWhiteSpace(mediaType) ||
                !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                throw CloudinaryProviderException.FromUnidentifiedResponse();
            }

            await using var responseStream = await response.Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            var total = 0;

            while (true)
            {
                var read = await responseStream
                    .ReadAsync(chunk, cancellationToken)
                    .ConfigureAwait(false);

                if (read == 0)
                {
                    break;
                }

                total += read;
                if (total > MaxDownloadBytes)
                {
                    throw CloudinaryProviderException.FromUnidentifiedResponse();
                }

                await buffer
                    .WriteAsync(chunk.AsMemory(0, read), cancellationToken)
                    .ConfigureAwait(false);
            }

            return new CloudinaryDownload(200, buffer.ToArray(), mediaType);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (CloudinaryProviderException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw CloudinaryProviderException.FromTransport(exception);
        }
    }

    public async Task DeleteAsync(
        string publicId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicId);

        try
        {
            // Destroy es la operación de un solo asset del Upload API. Es la
            // que aplica invalidate=true; el borrado masivo Admin no garantiza
            // invalidación CDN salvo que la cuenta la tenga habilitada.
            var result = await _cloudinary
                .DestroyAsync(BuildDeletionParams(publicId))
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
            ValidateDeletionResult(result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (CloudinaryProviderException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw CloudinaryProviderException.FromTransport(exception);
        }
    }

    internal static DeletionParams BuildDeletionParams(string publicId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicId);

        return new DeletionParams(publicId)
        {
            Type = "authenticated",
            ResourceType = ResourceType.Image,
            Invalidate = true
        };
    }

    internal static void ValidateDeletionResult(DeletionResult? result)
    {
        if (result is null)
        {
            throw CloudinaryProviderException.FromUnidentifiedResponse();
        }

        // Destruir un recurso ya inexistente es idempotente, incluso si el SDK
        // no adjuntó un objeto Error al 404.
        if ((int)result.StatusCode == (int)HttpStatusCode.NotFound)
        {
            return;
        }

        if (result.Error is not null)
        {
            throw CloudinaryProviderException.FromStatusCode(
                (int)result.StatusCode);
        }

        var outcome = (result.Result ?? string.Empty).Trim();
        if (outcome.Equals("ok", StringComparison.OrdinalIgnoreCase) ||
            outcome.Equals("not found", StringComparison.OrdinalIgnoreCase) ||
            outcome.Equals("not_found", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        throw CloudinaryProviderException.FromUnidentifiedResponse();
    }

    internal static Uri CreateTrustedDeliveryUri(string signedUrl)
    {
        if (!Uri.TryCreate(signedUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(
                uri.Host,
                CloudinaryDeliveryHost,
                StringComparison.OrdinalIgnoreCase))
        {
            throw CloudinaryProviderException.FromUnidentifiedResponse();
        }

        return uri;
    }

    public void Dispose() => _httpClient.Dispose();
}
