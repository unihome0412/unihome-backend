using System.Net;
using CloudinaryDotNet.Actions;
using UniHome.Infrastructure.Storage;

namespace UniHome.UnitTests.Infrastructure;

public sealed class CloudinaryDeletionPolicyTests
{
    [Fact]
    public void BuildDeletionParams_UsaAuthenticatedImagenEInvalidate()
    {
        var parameters = CloudinaryPhotoClient.BuildDeletionParams(
            "unihome/integration-tests/foto");

        Assert.Equal("unihome/integration-tests/foto", parameters.PublicId);
        Assert.Equal("authenticated", parameters.Type);
        Assert.Equal(ResourceType.Image, parameters.ResourceType);
        Assert.True(parameters.Invalidate);
    }

    [Theory]
    [InlineData("ok")]
    [InlineData("not found")]
    [InlineData("not_found")]
    public void ValidateDeletionResult_AceptaExitoYAusenciaIdempotente(string result)
    {
        var deletion = new DeletionResult
        {
            StatusCode = HttpStatusCode.OK,
            Result = result
        };

        CloudinaryPhotoClient.ValidateDeletionResult(deletion);
    }

    [Fact]
    public void ValidateDeletionResult_404EsIdempotente()
    {
        var deletion = new DeletionResult
        {
            StatusCode = HttpStatusCode.NotFound
        };

        CloudinaryPhotoClient.ValidateDeletionResult(deletion);
    }

    [Fact]
    public void ValidateDeletionResult_ErrorDeAutorizacionConservaStatusSeguro()
    {
        var deletion = new DeletionResult
        {
            StatusCode = HttpStatusCode.Unauthorized,
            Error = new Error
            {
                Message = "api_key=synthetic\ncloudinary://synthetic:secret@cloud"
            }
        };

        var exception = Assert.Throws<CloudinaryProviderException>(
            () => CloudinaryPhotoClient.ValidateDeletionResult(deletion));

        Assert.Equal(401, exception.StatusCode);
        Assert.Equal(CloudinaryFailureCategory.AuthenticationRejected, exception.Category);
        Assert.Null(exception.InnerException);
        Assert.DoesNotContain("api_key", exception.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("cloudinary://", exception.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("error")]
    [InlineData("unexpected")]
    public void ValidateDeletionResult_RespuestaInesperadaFallaCerrado(string? result)
    {
        var deletion = new DeletionResult
        {
            StatusCode = HttpStatusCode.OK,
            Result = result
        };

        var exception = Assert.Throws<CloudinaryProviderException>(
            () => CloudinaryPhotoClient.ValidateDeletionResult(deletion));

        Assert.Equal(
            CloudinaryFailureCategory.TransportOrUnidentified,
            exception.Category);
        Assert.Null(exception.InnerException);
    }

    [Fact]
    public void ValidateDeletionResult_NullFallaCerrado()
    {
        var exception = Assert.Throws<CloudinaryProviderException>(
            () => CloudinaryPhotoClient.ValidateDeletionResult(null));

        Assert.Equal(
            CloudinaryFailureCategory.TransportOrUnidentified,
            exception.Category);
    }
}
