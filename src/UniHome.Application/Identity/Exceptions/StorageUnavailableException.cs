namespace UniHome.Application.Identity.Exceptions;

/// <summary>
/// El almacenamiento no está configurado o no respondió. El mensaje no debe
/// contener cadenas de conexión, nombres de servidor ni datos personales.
/// </summary>
public sealed class StorageUnavailableException : Exception
{
    public StorageUnavailableException()
        : base("El almacenamiento no está disponible.")
    {
    }

    /// <summary>
    /// Conserva la causa técnica para diagnóstico interno sin cambiar el
    /// mensaje de dominio que se devuelve al cliente.
    /// </summary>
    public StorageUnavailableException(Exception innerException)
        : base("El almacenamiento no está disponible.", innerException)
    {
    }
}
