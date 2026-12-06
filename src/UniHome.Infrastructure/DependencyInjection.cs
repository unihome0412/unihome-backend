using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using UniHome.Application.Abstractions.Caching;
using UniHome.Application.Abstractions.RateLimiting;
using UniHome.Application.Abstractions.Storage;
using UniHome.Application.AdminAudit.Abstractions;
using UniHome.Application.Ai.Abstractions;
using UniHome.Application.Chat.Abstractions;
using UniHome.Application.Devices.Abstractions;
using UniHome.Application.Favorites.Abstractions;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Identity.Exceptions;
using UniHome.Application.Notifications.Abstractions;
using UniHome.Application.OccupancyLinks.Abstractions;
using UniHome.Application.Properties.Abstractions;
using UniHome.Application.Publications.Abstractions;
using UniHome.Application.Rentals.Abstractions;
using UniHome.Application.Reparaciones.Abstractions;
using UniHome.Application.Visits.Abstractions;
using UniHome.Application.Units.Abstractions;
using UniHome.Application.Universities.Abstractions;
using UniHome.Application.Verification.Abstractions;
using UniHome.Application.Verification.AutoDecision;
using UniHome.Infrastructure.Ai;
using UniHome.Infrastructure.Analysis;
using UniHome.Infrastructure.Persistence.Mongo.AdminAudit;
using UniHome.Infrastructure.Configuration;
using UniHome.Infrastructure.Email;
using UniHome.Infrastructure.Identity;
using UniHome.Infrastructure.Persistence.Mongo;
using UniHome.Infrastructure.Persistence.Mongo.Accounts;
using UniHome.Infrastructure.Persistence.Mongo.Chat;
using UniHome.Infrastructure.Persistence.Mongo.Devices;
using UniHome.Infrastructure.OccupancyLinks;
using UniHome.Infrastructure.Persistence.Mongo.Exploration;
using UniHome.Infrastructure.Persistence.Mongo.Notifications;
using UniHome.Infrastructure.Persistence.Mongo.OccupancyLinks;
using UniHome.Infrastructure.Persistence.Mongo.PasswordResets;
using UniHome.Infrastructure.Persistence.Mongo.Properties;
using UniHome.Infrastructure.Persistence.Mongo.Publications;
using UniHome.Infrastructure.Persistence.Mongo.Rentals;
using UniHome.Infrastructure.Persistence.Mongo.Reparaciones;
using UniHome.Infrastructure.Persistence.Mongo.Visits;
using UniHome.Infrastructure.Persistence.Mongo.Sessions;
using UniHome.Infrastructure.Persistence.Mongo.Units;
using UniHome.Infrastructure.Persistence.Mongo.Universities;
using UniHome.Infrastructure.Persistence.Mongo.Verification;
using UniHome.Infrastructure.Push;
using UniHome.Infrastructure.Redis;
using UniHome.Infrastructure.Security;
using UniHome.Infrastructure.Storage;
using UniHome.Infrastructure.Verification;

namespace UniHome.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registra los adaptadores de Infrastructure. MongoDB no se valida al arrancar:
    /// la configuración ausente se refleja en /health/ready y no impide iniciar la API.
    /// </summary>
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        bool isDevelopment = true)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<MongoDbOptions>()
            .Bind(configuration.GetSection(MongoDbOptions.SectionName));

        var mongoOptions = configuration
            .GetSection(MongoDbOptions.SectionName)
            .Get<MongoDbOptions>() ?? new MongoDbOptions();

        services
            .AddOptions<DataProtectionKeyRingOptions>()
            .Bind(configuration.GetSection(DataProtectionKeyRingOptions.SectionName))
            .Configure<IHostEnvironment>((options, environment) =>
            {
                if (string.IsNullOrWhiteSpace(options.KeyEncryptionKey))
                {
                    // La API móvil no depende de Data Protection. Si falta la
                    // clave en Producción, se permite arrancar pero Swagger se
                    // desactiva en Program: nunca se usa el key ring local como
                    // sustituto silencioso entre réplicas.
                    options.KeyEncryptionKey = DataProtectionKeyRingOptions.CreateEphemeralKey();
                    options.EphemeralKey = true;
                    options.Misconfigured = !environment.IsDevelopment();
                }
            })
            .Validate(
                options => options.IsValid(),
                $"{DataProtectionKeyRingOptions.SectionName}:KeyEncryptionKey o la rotación " +
                "de claves no son válidas.")
            .ValidateOnStart();

        // Application name explícito: el key ring no depende del content root ni
        // del nombre del contenedor, que puede diferir entre réplicas.
        services
            .AddDataProtection()
            .SetApplicationName(DataProtectionKeyRingOptions.ApplicationName);

        var hasConfiguredDataProtectionKey = !string.IsNullOrWhiteSpace(
            configuration[$"{DataProtectionKeyRingOptions.SectionName}:KeyEncryptionKey"]);

        if (mongoOptions.IsConfigured && hasConfiguredDataProtectionKey)
        {
            services.AddSingleton<IDataProtectionKeyStore, MongoDataProtectionKeyStore>();
            services.AddSingleton<DataProtectionKeyCipher>();
            services.AddSingleton<DataProtectionXmlRepository>();

            services
                .AddOptions<KeyManagementOptions>()
                .Configure<DataProtectionXmlRepository>((options, repository) =>
                    options.XmlRepository = repository);
        }

        services
            .AddOptions<GenerativeAiOptions>()
            .Bind(configuration.GetSection(GenerativeAiOptions.SectionName));

        // Fuera de Development no se inicia la API si el WriteConcern efectivo
        // no confirma mayoría: una revocación no durable podría revivir tras un
        // failover. La validación no registra la URI ni credenciales.
        MongoWriteConcernGuard.EnsureDurable(
            configuration.GetSection(MongoDbOptions.SectionName).Get<MongoDbOptions>()
                ?? new MongoDbOptions(),
            isDevelopment);

        services.Configure<CloudinaryOptions>(
            configuration.GetSection(CloudinaryOptions.SectionName));

        services
            .AddOptions<VerificationCodeOptions>()
            .Bind(configuration.GetSection(VerificationCodeOptions.SectionName));

        services
            .AddOptions<PasswordRecoveryOptions>()
            .Bind(configuration.GetSection(PasswordRecoveryOptions.SectionName))
            .Configure(options => options.AllowLoopback = isDevelopment)
            .Validate(
                options => options.IsValid(),
                $"{PasswordRecoveryOptions.SectionName}:ResetLinkBaseUrl o AndroidAppScheme no son válidos.")
            .ValidateOnStart();

        services
            .AddOptions<DocumentSecurityOptions>()
            .Bind(configuration.GetSection(DocumentSecurityOptions.SectionName))
            .Configure<IHostEnvironment>((options, environment) =>
            {
                if (string.IsNullOrWhiteSpace(options.EncryptionKey))
                {
                    if (!environment.IsDevelopment())
                    {
                        throw new InvalidOperationException(
                            $"Configure {DocumentSecurityOptions.SectionName}:EncryptionKey " +
                            "con 32 bytes en Base64 fuera de Development.");
                    }

                    options.EncryptionKey = DocumentSecurityOptions.CreateEphemeralKey();
                    options.EphemeralEncryptionKey = true;
                }
            })
            .Validate(
                options => options.HasValidEncryptionKey(),
                $"{DocumentSecurityOptions.SectionName}:EncryptionKey debe contener 32 bytes en Base64.")
            .Validate(
                options => options.IsValid(),
                $"{DocumentSecurityOptions.SectionName} contiene una vigencia, clave de URL o base pública inválida.")
            .ValidateOnStart();

        services
            .AddOptions<DocumentAnalysisOptions>()
            .Bind(configuration.GetSection(DocumentAnalysisOptions.SectionName))
            .Validate(
                options => options.IsValid(),
                $"{DocumentAnalysisOptions.SectionName} contiene límites de análisis inválidos.")
            .ValidateOnStart();

        services
            .AddOptions<VerificationAutoDecisionOptions>()
            .Bind(configuration.GetSection(VerificationAutoDecisionOptions.SectionName))
            .Validate(
                options => options.IsValid(),
                $"{VerificationAutoDecisionOptions.SectionName} contiene tiempos de revisión automática inválidos.")
            .ValidateOnStart();

        services.AddSingleton(serviceProvider =>
            serviceProvider.GetRequiredService<IOptions<VerificationAutoDecisionOptions>>().Value);
        services.AddHostedService<VerificationAutoDecisionWorker>();

        services
            .AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName));

        services
            .AddOptions<RedisOptions>()
            .Bind(configuration.GetSection(RedisOptions.SectionName))
            .Validate(
                options => options.CommandTimeoutMs is >= RedisOptions.MinCommandTimeoutMs
                    and <= RedisOptions.MaxCommandTimeoutMs,
                $"{RedisOptions.SectionName}:CommandTimeoutMs debe estar entre " +
                $"{RedisOptions.MinCommandTimeoutMs} y {RedisOptions.MaxCommandTimeoutMs}.")
            .Validate(
                options => options.MaxAttempts is >= 1 and <= RedisOptions.MaxAttemptsLimit,
                $"{RedisOptions.SectionName}:MaxAttempts debe estar entre 1 y " +
                $"{RedisOptions.MaxAttemptsLimit}.")
            .Validate(
                options => options.RetryDelayMs is >= 0 and <= RedisOptions.MaxRetryDelayMs,
                $"{RedisOptions.SectionName}:RetryDelayMs debe estar entre 0 y " +
                $"{RedisOptions.MaxRetryDelayMs}.")
            .Validate(
                options => options.ReadinessTimeoutMs is >= RedisOptions.MinReadinessTimeoutMs
                    and <= RedisOptions.MaxReadinessTimeoutMs,
                $"{RedisOptions.SectionName}:ReadinessTimeoutMs debe estar entre " +
                $"{RedisOptions.MinReadinessTimeoutMs} y {RedisOptions.MaxReadinessTimeoutMs}.")
            .ValidateOnStart();

        var redisSection = configuration.GetSection(RedisOptions.SectionName);
        var redisOptions = redisSection.Get<RedisOptions>() ?? new RedisOptions();

        // En entornos fuera de Development (Producción/Staging con réplicas múltiples),
        // Redis es estrictamente obligatorio para evitar contadores locales independientes en memoria.
        if (!isDevelopment)
        {
            if (!redisOptions.Enabled)
            {
                throw new InvalidOperationException(
                    "Redis distribuido es obligatorio fuera del entorno de Development para evitar contadores locales " +
                    "independientes entre réplicas. Configure Redis:Enabled=true y proporcione las credenciales de Upstash.");
            }

            var hasCredentials = !string.IsNullOrWhiteSpace(redisOptions.ConnectionString) ||
                                 (!string.IsNullOrWhiteSpace(redisOptions.RestUrl) && !string.IsNullOrWhiteSpace(redisOptions.RestToken)) ||
                                 (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("UPSTASH_REDIS_REST_URL")) && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("UPSTASH_REDIS_REST_TOKEN"))) ||
                                 !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("REDIS_CONNECTIONSTRING")) ||
                                 !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("Redis__ConnectionString"));

            if (!hasCredentials)
            {
                throw new InvalidOperationException(
                    "Redis:Enabled está activo pero no se configuraron credenciales válidas fuera de Development. " +
                    "Configure Redis:ConnectionString o Redis:RestUrl y Redis:RestToken.");
            }
        }

        if (redisOptions.Enabled)
        {
            services.AddSingleton<IDistributedRateLimiter, UpstashRedisDistributedRateLimiter>();
        }
        else
        {
            services.AddSingleton<IDistributedRateLimiter, InMemoryDistributedRateLimiter>();
        }

        // readiness consulta el mismo almacén que usa el rate limiting. En
        // Development usa el adaptador en memoria; en Production, Upstash real.
        services.AddSingleton<IRateLimiterReadinessProbe>(serviceProvider =>
            serviceProvider.GetRequiredService<IDistributedRateLimiter>());

        // Denylist de sid para revocación inmediata de JWT (logout, reset de
        // contraseña, eliminación o suspensión de cuenta). Mismo criterio que
        // el rate limiting: Redis obligatorio fuera de Development.
        if (redisOptions.Enabled)
        {
            services.AddSingleton<ISessionDenylist, RedisSessionDenylist>();
        }
        else
        {
            services.AddSingleton<ISessionDenylist, InMemorySessionDenylist>();
        }

        // Output cache de los GET públicos (Bloque 2). Solo se registra un
        // almacén de Redis cuando Redis está habilitado; si no, se deja que
        // Program.cs/AddOutputCache registre su almacén en memoria por
        // defecto (TryAddSingleton no sobreescribe esta, pero si esta no
        // existe, sí agrega la suya). Debe registrarse antes de que Program.cs
        // llame a AddOutputCache() para que gane sobre el valor por defecto.
        if (redisOptions.Enabled)
        {
            services.AddSingleton<Microsoft.AspNetCore.OutputCaching.IOutputCacheStore, RedisOutputCacheStore>();
        }

        services.AddSingleton<IPublicCacheInvalidator, OutputCachePublicInvalidator>();

        // La sección Smtp es opcional para desarrollo y pruebas. Si existe
        // cualquier clave, se valida completa al arrancar y no se permite usar
        // texto plano ni credenciales parciales.
        var smtpSection = configuration.GetSection(SmtpOptions.SectionName);
        var smtpConfigured = smtpSection.GetChildren().Any();

        var smtpOptionsBuilder = services
            .AddOptions<SmtpOptions>()
            .Bind(smtpSection);

        if (smtpConfigured)
        {
            services.AddSingleton<IValidateOptions<SmtpOptions>, SmtpOptionsValidator>();
            smtpOptionsBuilder.ValidateOnStart();

            services.AddSingleton<ISmtpClientFactory, MailKitSmtpClientFactory>();
            services.AddSingleton<SmtpEmailTransport>();
            services.AddSingleton<SmtpVerificationEmailSender>();
        }

        services.AddSingleton<MongoDbClientProvider>();
        services.AddSingleton<IStorageReadinessProbe, MongoStorageReadinessProbe>();

        // M01: puertos de identidad y sus adaptadores.
        services.AddSingleton<IAccountRepository, MongoAccountRepository>();
        services.AddSingleton<IRefreshSessionRepository, MongoRefreshSessionRepository>();
        services.AddSingleton<IPasswordResetRepository, MongoPasswordResetRepository>();
        services.AddSingleton<IUniversityRepository, MongoUniversityRepository>();
        services.AddSingleton<IPropertyRepository, MongoPropertyRepository>();
        services.AddSingleton<IUnitRepository, MongoUnitRepository>();
        services.AddSingleton<ITermsAcceptanceRepository, MongoTermsAcceptanceRepository>();
        services.AddSingleton<IUnitFavoriteRepository, MongoFavoriteRepository>();
        services.AddSingleton<IOccupancyLinkRepository, MongoOccupancyLinkRepository>();
        services.AddSingleton<IRentPeriodRepository, MongoRentPeriodRepository>();
        services.AddSingleton<IInformativePaymentRepository, MongoInformativePaymentRepository>();
        services.AddSingleton<INotificationRepository, MongoNotificationRepository>();
        services.AddSingleton<IReparacionRepository, MongoReparacionRepository>();
        services.AddSingleton<IAdminAuditRepository, MongoAdminAuditRepository>();
        services.AddSingleton<IUnitInvitationRepository, MongoUnitInvitationRepository>();
        services.AddSingleton<IUnitInvitationCodeGenerator, RandomUnitInvitationCodeGenerator>();
        services.AddSingleton<IConversationRepository, MongoConversationRepository>();
        services.AddSingleton<IMessageRepository, MongoMessageRepository>();

        // M14: tokens push y envío en segundo plano vía Expo Push API.
        services.Configure<PushOptions>(configuration.GetSection(PushOptions.SectionName));
        services.AddSingleton<IDevicePushTokenRepository, MongoDevicePushTokenRepository>();
        services.AddSingleton<IVisitScheduleRepository, MongoVisitScheduleRepository>();
        services.AddSingleton<IVisitRequestRepository, MongoVisitRequestRepository>();
        services.AddSingleton<PushNotificationQueue>();
        services.AddSingleton<IPushNotificationQueue>(
            serviceProvider => serviceProvider.GetRequiredService<PushNotificationQueue>());
        services.AddHttpClient<IPushNotificationSender, ExpoPushNotificationSender>(
            (serviceProvider, client) =>
            {
                var pushOptions = serviceProvider.GetRequiredService<IOptions<PushOptions>>().Value;
                client.Timeout = TimeSpan.FromSeconds(Math.Clamp(pushOptions.TimeoutSeconds, 1, 60));
            });
        services.AddHostedService<PushNotificationWorker>();
        services.AddSingleton<IVerificationRepository, MongoVerificationRepository>();
        services.AddSingleton<IVerificationAuditRepository, MongoVerificationAuditRepository>();
        services.AddSingleton<IVerificationDocumentStore, MongoVerificationDocumentStore>();
        services.AddSingleton<TesseractCliOcrEngine>();
        services.AddSingleton<PdfRasterizer>();
        services.AddSingleton<IDocumentAnalyzer, LocalDocumentAnalyzer>();
        services.AddSingleton<IDocumentPreviewGenerator, SkiaDocumentPreviewGenerator>();
        services.AddSingleton<IDocumentUrlSigner, HmacDocumentUrlSigner>();
        services.AddSingleton<IGenerativeAiClient, GeminiGenerativeAiClient>();
        services.AddHttpContextAccessor();

        // La decisi?n se eval?a al resolver, no al construir el contenedor: as? la
        // configuraci?n del host (incluidos tests y User Secrets) se aplica antes
        // de elegir el adaptador y nunca hay dos implementaciones compitiendo.
        services.AddSingleton<ICloudinaryPhotoClient>(serviceProvider =>
        {
            var options = serviceProvider
                .GetRequiredService<IOptions<CloudinaryOptions>>()
                .Value;

            if (!options.IsConfigured)
            {
                throw new StorageUnavailableException();
            }

            return new CloudinaryPhotoClient(Options.Create(options));
        });

        services.AddSingleton<IUnitPhotoStorage>(serviceProvider =>
        {
            var options = serviceProvider
                .GetRequiredService<IOptions<CloudinaryOptions>>()
                .Value;

            // Los harnesses DAST/RESTler se ejecutan en Development y necesitan
            // un backend real de fotos sin usar Cloudinary ni secretos. Fuera de
            // Development este flag se ignora y se conserva el fail-closed.
            if (isDevelopment && options.UseEphemeralStorage)
            {
                return new EphemeralUnitPhotoStorage();
            }

            if (!options.IsConfigured)
            {
                return new UnconfiguredUnitPhotoStorage();
            }

            return new CloudinaryUnitPhotoStorage(
                serviceProvider.GetRequiredService<ICloudinaryPhotoClient>(),
                Options.Create(options));
        });
        services.AddSingleton<IPasswordHasher, AspNetCorePasswordHasher>();
        services.AddSingleton<IDummyPasswordHashProvider, DummyPasswordHashProvider>();
        services.AddSingleton<ISystemClock, SystemClock>();
        services.AddSingleton<IVerificationCodeGenerator, RandomVerificationCodeGenerator>();
        services.AddSingleton<IVerificationCodeProtector, HmacVerificationCodeProtector>();
        services.AddSingleton<IPasswordResetTokenGenerator, SecurePasswordResetTokenGenerator>();

        if (smtpConfigured)
        {
            services.AddSingleton<IVerificationEmailSender>(serviceProvider =>
                serviceProvider.GetRequiredService<SmtpVerificationEmailSender>());
            services.AddSingleton<IPasswordResetEmailSender, SmtpPasswordResetEmailSender>();
        }
        else
        {
            services.AddSingleton<IVerificationEmailSender, UnconfiguredVerificationEmailSender>();
            services.AddSingleton<IPasswordResetEmailSender, UnconfiguredPasswordResetEmailSender>();
        }

        services.AddSingleton<IRefreshTokenGenerator, SecureRefreshTokenGenerator>();
        services.AddSingleton<IAccessTokenIssuer, JwtAccessTokenIssuer>();
        services.AddSingleton<IAuthTokenSettings, JwtTokenSettings>();

        return services;
    }
}
