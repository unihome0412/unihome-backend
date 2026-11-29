using MongoDB.Driver;
using UniHome.Infrastructure.Configuration;

namespace UniHome.Infrastructure.Persistence.Mongo;

/// <summary>
/// Impide arrancar en entornos desplegables con un WriteConcern que no garantice
/// la durabilidad de revocaciones y rotaciones. No se inspecciona ni se registra
/// el valor del connection string: solo se valida la política efectiva.
/// </summary>
internal static class MongoWriteConcernGuard
{
    private const string SafeConfigurationError =
        "MongoDb:ConnectionString no es válida. Revise la configuración sin registrar su valor.";

    private const string MissingMajorityError =
        "MongoDb:ConnectionString debe declarar w=majority y no puede usar journal=false " +
        "fuera de Development: las revocaciones y rotaciones requieren confirmación de mayoría.";

    public static void EnsureDurable(MongoDbOptions options, bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (isDevelopment || !options.IsConfigured)
        {
            return;
        }

        MongoClientSettings settings;
        try
        {
            settings = MongoDbClientProvider.BuildSettings(options);
        }
        catch (Exception)
        {
            // No se encadena la excepción: podría contener la URI o credenciales.
            throw new InvalidOperationException(SafeConfigurationError);
        }

        if (!MongoDbClientProvider.HasDurableWriteConcern(settings))
        {
            throw new InvalidOperationException(MissingMajorityError);
        }
    }
}
