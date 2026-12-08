using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using UniHome.Api.Errors;
using UniHome.Application.Identity.Exceptions;
using UniHome.Infrastructure.Storage;

namespace UniHome.UnitTests.Infrastructure;

public sealed class CloudinaryDiagnosticSafetyTests
{
    private const string ApiKey = "redacted-api-key";
    private const string ApiSecret = "redacted-api-secret";
    private const string Signature = "redacted-signature";
    private const string BearerToken = "Bearer redacted-token";
    private const string AuthenticatedUrl =
        "https://res.cloudinary.com/test-cloud/image/authenticated/synthetic-private-id";
    private const string CloudinaryUri =
        "cloudinary://redacted-key:redacted-secret@test-cloud";
    private const string PrivateId = "synthetic-private-id";
    private const string NewlineMessage = "linea-uno\nlinea-dos";

    private static readonly string[] SensitiveValues =
    [
        ApiKey,
        ApiSecret,
        Signature,
        BearerToken,
        AuthenticatedUrl,
        CloudinaryUri,
        PrivateId,
        "linea-uno",
        "linea-dos"
    ];

    [Theory]
    [InlineData(400, "InvalidRequest", "Cloudinary rechazó la solicitud (HTTP 400).")]
    [InlineData(401, "AuthenticationRejected", "Cloudinary rechazó la autenticación (HTTP 401).")]
    [InlineData(403, "AuthorizationRejected", "Cloudinary rechazó la autorización (HTTP 403).")]
    [InlineData(404, "NotFound", "Cloudinary no encontró el recurso (HTTP 404).")]
    [InlineData(429, "RateLimited", "Cloudinary aplicó un límite de solicitudes (HTTP 429).")]
    [InlineData(500, "ProviderFailure", "Cloudinary reportó un fallo interno (HTTP 500).")]
    [InlineData(503, "ProviderFailure", "Cloudinary reportó un fallo interno (HTTP 503).")]
    [InlineData(599, "ProviderFailure", "Cloudinary reportó un fallo interno (HTTP 599).")]
    [InlineData(418, "TransportOrUnidentified", "Cloudinary devolvió una respuesta no identificada (HTTP 418).")]
    [InlineData(302, "TransportOrUnidentified", "Cloudinary devolvió una respuesta no identificada (HTTP 302).")]
    public void FromStatusCode_ClasificaSinMensajeDelProveedor(
        int statusCode,
        string expectedCategory,
        string expectedMessage)
    {
        var exception = CloudinaryProviderException.FromStatusCode(statusCode);

        Assert.Equal(statusCode, exception.StatusCode);
        Assert.Equal(
            Enum.Parse<CloudinaryFailureCategory>(expectedCategory),
            exception.Category);
        Assert.Null(exception.InnerException);
        Assert.Equal(expectedMessage, exception.Message);
        AssertSafe(exception.ToString());
    }

    [Fact]
    public void FromTransport_DescartaExcepcionSensibleYNoLaConserva()
    {
        var sensitive = BuildSensitiveException();

        var provider = CloudinaryProviderException.FromTransport(sensitive);
        var publicException = new StorageUnavailableException(provider);
        var text = publicException.ToString();

        Assert.Null(provider.StatusCode);
        Assert.Equal(
            CloudinaryFailureCategory.TransportOrUnidentified,
            provider.Category);
        Assert.Null(provider.InnerException);
        Assert.Equal(
            "Cloudinary no devolvió una respuesta HTTP identificable.",
            provider.Message);
        Assert.Equal(
            "El almacenamiento no está disponible.",
            publicException.Message);
        AssertSafe(text);
        Assert.DoesNotContain("InvalidOperationException", text, StringComparison.Ordinal);
    }

    [Fact]
    public void FromUnidentifiedResponse_NoExponeDetalle()
    {
        var exception = CloudinaryProviderException.FromUnidentifiedResponse();

        Assert.Null(exception.StatusCode);
        Assert.Equal(
            CloudinaryFailureCategory.TransportOrUnidentified,
            exception.Category);
        Assert.Null(exception.InnerException);
        Assert.Equal(
            "Cloudinary no devolvió una respuesta HTTP identificable.",
            exception.Message);
        AssertSafe(exception.ToString());
    }

    [Fact]
    public async Task GlobalExceptionHandler_MapeaCloudinaryA503SinFiltrarDetalle()
    {
        var context = new DefaultHttpContext();
        await using var body = new MemoryStream();
        context.Response.Body = body;
        var handler = new GlobalExceptionHandler(
            NullLogger<GlobalExceptionHandler>.Instance);
        var provider = CloudinaryProviderException.FromStatusCode(401);
        var exception = new StorageUnavailableException(provider);

        var handled = await handler.TryHandleAsync(
            context,
            exception,
            CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
        Assert.StartsWith(
            "application/problem+json",
            context.Response.ContentType,
            StringComparison.OrdinalIgnoreCase);

        body.Position = 0;
        using var document = await JsonDocument.ParseAsync(body);
        var root = document.RootElement;
        Assert.Equal(503, root.GetProperty("status").GetInt32());
        Assert.Equal("Servicio no disponible.", root.GetProperty("title").GetString());
        Assert.False(root.TryGetProperty("detail", out var detail) &&
                     (detail.GetString()?.Contains("Cloudinary", StringComparison.OrdinalIgnoreCase) ?? false));

        body.Position = 0;
        using var reader = new StreamReader(body);
        AssertSafe(await reader.ReadToEndAsync());
    }

    private static Exception BuildSensitiveException() =>
        new InvalidOperationException(
            $"api_key={ApiKey}\napi_secret={ApiSecret}\n{NewlineMessage}",
            new Exception(
                $"{Signature} {BearerToken} {CloudinaryUri} {AuthenticatedUrl} {PrivateId}"));

    private static void AssertSafe(string text)
    {
        foreach (var value in SensitiveValues)
        {
            Assert.DoesNotContain(value, text, StringComparison.Ordinal);
        }
    }
}
