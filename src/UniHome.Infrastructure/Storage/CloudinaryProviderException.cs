namespace UniHome.Infrastructure.Storage;

/// <summary>
/// Categoría segura del fallo de Cloudinary. No contiene mensajes del
/// proveedor, credenciales, URLs firmadas ni identificadores privados.
/// </summary>
internal enum CloudinaryFailureCategory
{
    InvalidRequest,
    AuthenticationRejected,
    AuthorizationRejected,
    NotFound,
    RateLimited,
    ProviderFailure,
    TransportOrUnidentified
}

/// <summary>
/// Fallo controlado del proveedor Cloudinary. Conserva únicamente el código
/// HTTP estructurado y una categoría/mensaje internos fijos. Nunca conserva la
/// excepción original ni el mensaje devuelto por el proveedor.
/// </summary>
internal sealed class CloudinaryProviderException : Exception
{
    private CloudinaryProviderException(
        int? statusCode,
        CloudinaryFailureCategory category)
        : base(BuildMessage(statusCode, category))
    {
        StatusCode = statusCode;
        Category = category;
    }

    public int? StatusCode { get; }

    public CloudinaryFailureCategory Category { get; }

    public static CloudinaryProviderException FromStatusCode(int statusCode) =>
        new(statusCode, Classify(statusCode));

    /// <summary>
    /// El parámetro existe solo para documentar que la excepción original se
    /// descarta deliberadamente: su mensaje, stack o datos internos podrían
    /// contener credenciales o URLs firmadas.
    /// </summary>
    public static CloudinaryProviderException FromTransport(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return new CloudinaryProviderException(
            null,
            CloudinaryFailureCategory.TransportOrUnidentified);
    }

    public static CloudinaryProviderException FromUnidentifiedResponse() =>
        new(null, CloudinaryFailureCategory.TransportOrUnidentified);

    private static CloudinaryFailureCategory Classify(int statusCode) =>
        statusCode switch
        {
            400 => CloudinaryFailureCategory.InvalidRequest,
            401 => CloudinaryFailureCategory.AuthenticationRejected,
            403 => CloudinaryFailureCategory.AuthorizationRejected,
            404 => CloudinaryFailureCategory.NotFound,
            429 => CloudinaryFailureCategory.RateLimited,
            >= 500 and <= 599 => CloudinaryFailureCategory.ProviderFailure,
            _ => CloudinaryFailureCategory.TransportOrUnidentified
        };

    private static string BuildMessage(
        int? statusCode,
        CloudinaryFailureCategory category) =>
        category switch
        {
            CloudinaryFailureCategory.InvalidRequest =>
                $"Cloudinary rechazó la solicitud (HTTP {statusCode}).",
            CloudinaryFailureCategory.AuthenticationRejected =>
                $"Cloudinary rechazó la autenticación (HTTP {statusCode}).",
            CloudinaryFailureCategory.AuthorizationRejected =>
                $"Cloudinary rechazó la autorización (HTTP {statusCode}).",
            CloudinaryFailureCategory.NotFound =>
                $"Cloudinary no encontró el recurso (HTTP {statusCode}).",
            CloudinaryFailureCategory.RateLimited =>
                $"Cloudinary aplicó un límite de solicitudes (HTTP {statusCode}).",
            CloudinaryFailureCategory.ProviderFailure =>
                $"Cloudinary reportó un fallo interno (HTTP {statusCode}).",
            _ when statusCode is null =>
                "Cloudinary no devolvió una respuesta HTTP identificable.",
            _ =>
                $"Cloudinary devolvió una respuesta no identificada (HTTP {statusCode})."
        };
}
