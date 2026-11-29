using Microsoft.Extensions.Options;
using MongoDB.Driver;
using UniHome.Infrastructure.Configuration;

namespace UniHome.Infrastructure.Persistence.Mongo;

/// <summary>
/// Crea el cliente de MongoDB de forma perezosa. Si no hay configuración,
/// no se crea ningún cliente ni se intenta abrir una conexión al iniciar la API.
/// </summary>
internal sealed class MongoDbClientProvider : IDisposable
{
    private readonly IOptions<MongoDbOptions> _options;
    private readonly Lazy<MongoClient>? _client;
    private bool _disposed;

    public MongoDbClientProvider(IOptions<MongoDbOptions> options)
    {
        _options = options;

        if (Current.IsConfigured)
        {
            _client = new Lazy<MongoClient>(CreateClient, LazyThreadSafetyMode.ExecutionAndPublication);
        }
    }

    private MongoDbOptions Current => _options.Value;

    public bool IsConfigured => Current.IsConfigured;

    public IMongoDatabase GetDatabase()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_client is null)
        {
            throw new InvalidOperationException("MongoDB no está configurado.");
        }

        return _client.Value.GetDatabase(Current.DatabaseName!.Trim());
    }

    internal MongoClientSettings CreateSettings() => BuildSettings(Current);

    internal static MongoClientSettings BuildSettings(MongoDbOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            throw new InvalidOperationException(
                $"Configure {MongoDbOptions.SectionName}:ConnectionString antes de usar MongoDB.");
        }

        var settings = MongoClientSettings.FromConnectionString(options.ConnectionString.Trim());
        settings.ServerSelectionTimeout = options.GetServerSelectionTimeout();
        // La revocación de sesiones es una decisión de seguridad: se lee siempre
        // del primario para no aceptar un token desde una réplica retrasada.
        settings.ReadPreference = ReadPreference.Primary;
        // WriteConcern no se sobrescribe: hereda w/journal/wtimeout del connection
        // string y, si no se especifican, la política por defecto del clúster.
        // MongoWriteConcernGuard exige majority fuera de Development.
        settings.ApplicationName = "UniHome.Api";

        return settings;
    }

    /// <summary>
    /// Una escritura es durable para revocaciones si el connection string pide
    /// mayoría y no desactiva explícitamente el journal. El journal no se exige
    /// cuando no está especificado: Atlas lo aplica por defecto para majority,
    /// pero esa política del clúster debe verificarse en cada entorno.
    /// </summary>
    internal static bool HasDurableWriteConcern(MongoClientSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var writeConcern = settings.WriteConcern;
        return writeConcern?.W is not null &&
               string.Equals(
                   writeConcern.W.ToString(),
                   "majority",
                   StringComparison.OrdinalIgnoreCase) &&
               writeConcern.Journal != false;
    }

    private MongoClient CreateClient() => new(BuildSettings(Current));

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_client is { IsValueCreated: true })
        {
            _client.Value.Dispose();
        }
    }
}
