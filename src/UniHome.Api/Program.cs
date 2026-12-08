using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Net.Http.Headers;
using Microsoft.OpenApi;
using UniHome.Api.Authorization;
using UniHome.Api.Caching;
using UniHome.Api.Configuration;
using UniHome.Api.Errors;
using UniHome.Api.HealthChecks;
using UniHome.Api.Security;
using UniHome.Application.Abstractions.RateLimiting;
using UniHome.Application.AdminAudit;
using UniHome.Application.Ai;
using UniHome.Application.Chat.Abstractions;
using UniHome.Application.Chat.ListConversations;
using UniHome.Application.Chat.ListMessages;
using UniHome.Application.Chat.SendMessage;
using UniHome.Application.Chat.StartConversation;
using UniHome.Application.Devices;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Exploration;
using UniHome.Application.Favorites;
using UniHome.Application.Identity.Admin;
using UniHome.Application.Identity.ConfirmEmail;
using UniHome.Application.Identity.DeleteAccount;
using UniHome.Application.Identity.Login;
using UniHome.Application.Identity.Logout;
using UniHome.Application.Identity.PasswordRecovery;
using UniHome.Application.Identity.RefreshSessions;
using UniHome.Application.Identity.RegisterAccount;
using UniHome.Application.Identity.Sessions;
using UniHome.Application.Notifications;
using UniHome.Application.OccupancyLinks;
using UniHome.Application.OccupancyLinks.GetInvitation;
using UniHome.Application.OccupancyLinks.JoinWithCode;
using UniHome.Application.OccupancyLinks.LeaveUnit;
using UniHome.Application.OccupancyLinks.ListTenants;
using UniHome.Application.OccupancyLinks.RemoveTenant;
using UniHome.Application.OccupancyLinks.SetMaintenance;
using UniHome.Application.Profiles;
using UniHome.Application.Profiles.GetProfile;
using UniHome.Application.Properties.CreateProperty;
using UniHome.Application.Properties.MyProperties;
using UniHome.Application.Publications.AcceptTerms;
using UniHome.Application.Publications.MyPublicationMap;
using UniHome.Application.Publications.SubmitFirstPublication;
using UniHome.Application.Rentals;
using UniHome.Application.Rentals.Configure;
using UniHome.Application.Rentals.Payments;
using UniHome.Application.Rentals.Split;
using UniHome.Application.Reparaciones;
using UniHome.Application.Visits;
using UniHome.Application.Summary;
using UniHome.Application.Units.CreateUnit;
using UniHome.Application.Units.Detail;
using UniHome.Application.Units.Photos;
using UniHome.Application.Units.Preview;
using UniHome.Application.Units.Services;
using UniHome.Application.Units.ZoneRules;
using UniHome.Application.Universities.ChangeUniversityStatus;
using UniHome.Application.Universities.CreateUniversity;
using UniHome.Application.Universities.ListUniversities;
using UniHome.Application.Universities.SearchUniversities;
using UniHome.Application.Universities.UpdateUniversity;
using UniHome.Application.Verification.Abstractions;
using UniHome.Application.Verification.Admin;
using UniHome.Application.Verification.AutoDecision;
using UniHome.Application.Verification.Documents;
using UniHome.Api.Verification;
using UniHome.Infrastructure;
using UniHome.Infrastructure.Configuration;
using UniHome.Infrastructure.Security;

var builder = WebApplication.CreateBuilder(args);

// Fuera de Development el HMAC debe venir de un almacén de secretos: una clave
// efímera por proceso invalidaría códigos al reiniciar o cambiar de instancia.
var hmacSecret = builder.Configuration[
    $"{VerificationCodeOptions.SectionName}:HmacSecret"];

if (!builder.Environment.IsDevelopment() &&
    (string.IsNullOrWhiteSpace(hmacSecret) || hmacSecret.Length < VerificationCodeOptions.MinSecretLength))
{
    throw new InvalidOperationException(
        $"Configure {VerificationCodeOptions.SectionName}:HmacSecret con al menos " +
        $"{VerificationCodeOptions.MinSecretLength} caracteres fuera de Development.");
}

// Fuera de Development la sal criptográfica de rate limiting debe estar configurada
// con al menos MinSaltLength caracteres para evitar ataques rainbow table sobre IPs seudonimizadas en Redis.
var ipHashSalt = builder.Configuration[
    $"{AuthRateLimitOptions.SectionName}:IpHashSalt"];

if (!builder.Environment.IsDevelopment() &&
    (string.IsNullOrWhiteSpace(ipHashSalt) || ipHashSalt.Length < ClientIpHasher.MinSaltLength))
{
    throw new InvalidOperationException(
        $"Configure {AuthRateLimitOptions.SectionName}:IpHashSalt con al menos " +
        $"{ClientIpHasher.MinSaltLength} caracteres fuera de Development.");
}

// Composición de la aplicación: Api orquesta; Application/Domain/Infrastructure
// se registran detrás de sus puertos. Se valida que fuera de Development Redis sea obligatorio.
// Debe ir antes de AddOutputCache: si Redis está habilitado, AddInfrastructure ya
// registró IOutputCacheStore con el adaptador de Redis, y AddOutputCache (que usa
// TryAddSingleton para su almacén en memoria) respeta esa registración previa.
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment.IsDevelopment());

builder.Services
    .AddOptions<OutputCacheOptions>()
    .Bind(builder.Configuration.GetSection(OutputCacheOptions.SectionName))
    .Validate(
        options => options.IsValid(),
        $"{OutputCacheOptions.SectionName}:PublicTtlSeconds debe estar entre " +
        $"{OutputCacheOptions.MinPublicTtlSeconds} y {OutputCacheOptions.MaxPublicTtlSeconds}.")
    .ValidateOnStart();

// Bloque 2 (auditoría): caché de salida solo para los cuatro GET públicos sin
// datos personales (búsqueda de universidades, mapa, lista y tarjeta). La
// política base deniega todo por defecto; cada endpoint debe pedirla
// explícitamente con [OutputCache(PolicyName = ...)]. "lista" y "tarjeta"
// cambian de forma (incluyen esFavorito) cuando hay sesión, así que su
// política además exige que la petición no traiga Authorization.
//
// El TTL se resuelve por petición dentro de PublicOutputCachePolicy vía
// IOptionsMonitor, no aquí: leer OutputCacheOptions directamente de
// builder.Configuration en este punto (antes de builder.Build()) capturaría
// el valor por defecto en vez del que agrega ConfigureAppConfiguration en
// las pruebas de integración, que solo queda aplicado en el IConfiguration
// final una vez que el host termina de construirse.
builder.Services.AddOutputCache(options =>
{
    options.AddBasePolicy(build => build.NoCache());

    options.AddPolicy(
        OutputCachePolicies.PublicMap,
        new PublicOutputCachePolicy(OutputCachePolicies.ExplorationTag, requireAnonymous: false));

    options.AddPolicy(
        OutputCachePolicies.PublicListAndCard,
        new PublicOutputCachePolicy(OutputCachePolicies.ExplorationTag, requireAnonymous: true));

    options.AddPolicy(
        OutputCachePolicies.PublicUniversitySearch,
        new PublicOutputCachePolicy(OutputCachePolicies.UniversitiesTag, requireAnonymous: false));
});

// Bloque 2 (auditoría): Brotli/Gzip solo se activan (ver UseWhen más abajo)
// para las mismas rutas públicas del output cache. Nunca para /api/v1/auth,
// /api/v1/perfil ni cualquier respuesta con datos personales — mitigación de
// BREACH, donde la compresión de una respuesta que mezcla datos del atacante
// y un secreto permite inferir el secreto por el tamaño comprimido.
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProvider>();
    options.Providers.Add<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProvider>();
    options.MimeTypes = ["application/json", "application/problem+json"];
});

// Bloque 3 (auditoría): OpenTelemetry con exportador a Azure Monitor, activo
// SOLO si hay una cadena de conexión de Application Insights configurada.
// Sin ella, no se registra ningún servicio de OpenTelemetry — no es que el
// exportador falle en silencio, es que no existe en el contenedor de DI.
// El recurso de Application Insights en Azure no se crea por este cambio;
// queda pendiente de una ventana separada con aprobación explícita.
var observabilityOptions = builder.Configuration
    .GetSection(ObservabilityOptions.SectionName)
    .Get<ObservabilityOptions>() ?? new ObservabilityOptions();

if (observabilityOptions.IsEnabled)
{
    builder.Services
        .AddOpenTelemetry()
        .UseAzureMonitor(options =>
        {
            options.ConnectionString = observabilityOptions.ApplicationInsightsConnectionString;
        });
}

// La clave JWT se valida después de que todas las fuentes de configuración
// (incluidas las de pruebas) hayan sido aplicadas. En Development se genera una
// clave efímera para no guardar secretos en appsettings.
builder.Services
    .AddOptions<JwtOptions>()
    .Configure<IHostEnvironment>((options, environment) =>
    {
        if (string.IsNullOrWhiteSpace(options.SigningKey))
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException(
                    $"Configure {JwtOptions.SectionName}:SigningKey con al menos " +
                    $"{JwtOptions.MinSigningKeyLength} caracteres fuera de Development.");
            }

            options.SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
            options.EphemeralSigningKey = true;
        }
        else if (options.SigningKey.Length < JwtOptions.MinSigningKeyLength)
        {
            throw new InvalidOperationException(
                $"La clave {JwtOptions.SectionName}:SigningKey debe tener al menos " +
                $"{JwtOptions.MinSigningKeyLength} caracteres.");
        }

        if (options.AccessTokenMinutes <= 0 || options.RefreshTokenDays <= 0)
        {
            throw new InvalidOperationException(
                "Las vigencias JWT deben ser mayores que cero.");
        }
    })
    .Validate(
        options => options.HasSecureSigningKey,
        $"La clave {JwtOptions.SectionName}:SigningKey no es segura.")
    .Validate(
        options => options.HasValidLifetimes,
        $"{JwtOptions.SectionName}:AccessTokenMinutes debe ser mayor que cero y menor que " +
        $"{JwtOptions.SectionName}:RefreshTokenDays convertido a minutos.")
    .ValidateOnStart();

builder.Services
    .AddControllers()
    .AddJsonOptions(options =>
    {
        // El contrato de M01 usa los nombres de género y no acepta valores numéricos.
        options.JsonSerializerOptions.Converters.Add(
            new JsonStringEnumConverter(allowIntegerValues: false));
    });

builder.Services.AddAntiforgery(options =>
{
    // El formulario de login y el de logout son same-site y solo publican a
    // /swagger. La cookie antiforgery no autentica ni se acepta en /api/*.
    options.Cookie.Name = "__Host-unihome-antiforgery";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Strict;
    options.Cookie.Path = "/";
    options.Cookie.IsEssential = true;
});

builder.Services.AddScoped<RegisterAccountService>();
builder.Services.AddScoped<LoginService>();
builder.Services.AddScoped<RefreshSessionService>();
builder.Services.AddScoped<LogoutService>();
builder.Services.AddScoped<ConfirmEmailService>();
builder.Services.AddScoped<ResendConfirmationService>();
builder.Services.AddScoped<DeleteAccountService>();
builder.Services.AddScoped<RequestPasswordResetService>();
builder.Services.AddScoped<ConfirmPasswordResetService>();
builder.Services.AddScoped<SessionAccessValidator>();
builder.Services.AddScoped<GetProfileService>();
builder.Services.AddScoped<UpdateMyProfileService>();
builder.Services.AddScoped<PublishingEligibilityService>();
builder.Services.AddScoped<CreatePropertyService>();
builder.Services.AddScoped<GetMyPropertiesService>();
builder.Services.AddScoped<CreateUnitService>();
builder.Services.AddScoped<AddUnitPhotosService>();
builder.Services.AddScoped<ConfigureUnitServicesService>();
builder.Services.AddScoped<ConfigureUnitZoneRulesService>();
builder.Services.AddScoped<GetUnitPreviewService>();
builder.Services.AddScoped<GetUnitDetailForOwnerService>();
builder.Services.AddScoped<UnitPhotoUrlResolver>();
builder.Services.AddScoped<ExploreUnitsService>();
builder.Services.AddScoped<SearchAssistantService>();
builder.Services.AddScoped<ListingDraftAssistantService>();
builder.Services.AddScoped<GetUnitCardService>();
builder.Services.AddScoped<GetUnitDetailService>();
builder.Services.AddScoped<AddFavoriteService>();
builder.Services.AddScoped<RemoveFavoriteService>();
builder.Services.AddScoped<ListFavoritesService>();
builder.Services.AddScoped<AcceptTermsService>();
builder.Services.AddScoped<SubmitFirstPublicationService>();
builder.Services.AddScoped<GetMyPublicationMapService>();
builder.Services.AddScoped<UnitAvailabilityRecalculator>();
builder.Services.AddScoped<GetUnitInvitationService>();
builder.Services.AddScoped<JoinUnitWithCodeService>();
builder.Services.AddScoped<SetUnitMaintenanceService>();
builder.Services.AddScoped<RemoveTenantService>();
builder.Services.AddScoped<LeaveUnitService>();
builder.Services.AddScoped<ListUnitTenantsService>();
builder.Services.AddScoped<RentPeriodResolver>();
builder.Services.AddScoped<ConfigureRentPeriodService>();
builder.Services.AddScoped<SplitRentPeriodService>();
builder.Services.AddScoped<RegisterRentPaymentService>();
builder.Services.AddScoped<ListRentPaymentsService>();
builder.Services.AddScoped<GetMyRentShareService>();
builder.Services.AddScoped<GetMyPaymentHistoryService>();
builder.Services.AddScoped<GetMyRentSummaryService>();
builder.Services.AddScoped<ListMyNotificationsService>();
builder.Services.AddScoped<StartConversationService>();
builder.Services.AddScoped<SendMessageService>();
builder.Services.AddScoped<RegisterPushTokenService>();
builder.Services.AddScoped<UnregisterPushTokenService>();
builder.Services.AddScoped<PushNotificationDispatcher>();
builder.Services.AddScoped<ListConversationMessagesService>();
builder.Services.AddScoped<ListMyConversationsService>();
builder.Services.AddScoped<UploadVerificationDocumentService>();
builder.Services.AddScoped<GetMyExpedienteService>();
builder.Services.AddScoped<ListExpedientesService>();
builder.Services.AddScoped<GetExpedienteDetailService>();
builder.Services.AddScoped<IssueDocumentAccessUrlService>();
builder.Services.AddScoped<ReadVerificationDocumentService>();
builder.Services.AddScoped<DecideExpedienteService>();
builder.Services.AddScoped<IAutomaticExpedienteProcessor, AutoDecideExpedienteService>();
builder.Services.AddScoped<IDocumentAccessUrlBuilder, DocumentAccessUrlBuilder>();
builder.Services.AddScoped<CreateUniversityService>();
builder.Services.AddScoped<ListUniversitiesService>();
builder.Services.AddScoped<UpdateUniversityService>();
builder.Services.AddScoped<ChangeUniversityStatusService>();
builder.Services.AddScoped<SearchUniversitiesService>();
builder.Services.AddScoped<CreateReparacionService>();
builder.Services.AddScoped<ListReparacionesService>();
builder.Services.AddScoped<ChangeReparacionStatusService>();
builder.Services.AddScoped<VisitableUnitResolver>();
builder.Services.AddScoped<VisitViewAssembler>();
builder.Services.AddScoped<VisitScheduleService>();
builder.Services.AddScoped<GetUnitVisitAvailabilityService>();
builder.Services.AddScoped<RequestVisitService>();
builder.Services.AddScoped<ListVisitsService>();
builder.Services.AddScoped<ChangeVisitStatusService>();
builder.Services.AddScoped<GetMySummaryService>();
builder.Services.AddScoped<SearchAccountsService>();
builder.Services.AddScoped<SetAccountStatusService>();
builder.Services.AddScoped<EditAccountService>();
builder.Services.AddScoped<AdminAuditRecorder>();
builder.Services.AddScoped<ChangeMyUniversityService>();

builder.Services
    .AddAuthentication(options =>
    {
        // El selector conserva Bearer para /api/* y solo acepta la cookie de
        // documentación en /swagger y /openapi. Una cookie robada no sirve para
        // operar la API.
        options.DefaultAuthenticateScheme = SwaggerAccessOptions.PolicyScheme;
        options.DefaultChallengeScheme = SwaggerAccessOptions.PolicyScheme;
        options.DefaultForbidScheme = SwaggerAccessOptions.PolicyScheme;
    })
    .AddJwtBearer()
    .AddScheme<AuthenticationSchemeOptions, SwaggerCookieAuthenticationHandler>(
        SwaggerAccessOptions.AuthenticationScheme,
        _ => { })
    .AddPolicyScheme(
        SwaggerAccessOptions.PolicyScheme,
        "UniHome: Bearer para la API y cookie solo para documentación",
        options =>
        {
            options.ForwardDefaultSelector = context =>
                SwaggerAccessOptions.IsDocumentationPath(context.Request.Path) &&
                !context.Request.Headers.ContainsKey(HeaderNames.Authorization)
                    ? SwaggerAccessOptions.AuthenticationScheme
                    : JwtBearerDefaults.AuthenticationScheme;
        });

builder.Services
    .AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((options, jwtOptionsAccessor) =>
    {
        var jwtOptions = jwtOptionsAccessor.Value;

        options.MapInboundClaims = false;
        options.SaveToken = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtOptions.SigningKey!)),
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidTypes = ["JWT"],
            ClockSkew = TimeSpan.Zero,
            NameClaimType = "sub"
        };

        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var subject = context.Principal?.FindFirst("sub")?.Value;
                var session = context.Principal?.FindFirst("sid")?.Value;

                if (!Guid.TryParseExact(subject, "N", out var accountId) ||
                    !Guid.TryParseExact(session, "N", out var sessionId))
                {
                    context.Fail("El token no contiene un sujeto o una sesión válida.");
                    return;
                }

                // Revocación inmediata de JWT: Redis es el camino rápido. Si no
                // responde, SessionAccessValidator consulta la sesión durable en
                // MongoDB. Si tampoco puede verificarse, la excepción de
                // almacenamiento llega al manejador global y responde 503, no 401:
                // un JWT potencialmente legítimo no se presenta como revocado.
                var validator = context.HttpContext.RequestServices
                    .GetRequiredService<SessionAccessValidator>();

                var access = await validator
                    .ValidateAsync(accountId, sessionId, context.HttpContext.RequestAborted)
                    .ConfigureAwait(false);

                if (access != SessionAccessStatus.Allowed)
                {
                    context.Fail("La sesión o la cuenta no están habilitadas.");
                }
            }
        };
    });

builder.Services
    .AddOptions<AdminAccessOptions>()
    .Bind(builder.Configuration.GetSection(AdminAccessOptions.SectionName))
    .Validate(
        options => AdminAccessOptions.AreValidAccountIds(options.AccountIds),
        $"{AdminAccessOptions.SectionName}:AccountIds contiene identificadores inválidos.")
    .ValidateOnStart();

builder.Services.AddSingleton<IAuthorizationHandler, AdminAccessHandler>();
builder.Services.AddSingleton<IAdminAccessChecker, AdminAccessChecker>();

builder.Services
    .AddOptions<SwaggerAccessOptions>()
    .Bind(builder.Configuration.GetSection(SwaggerAccessOptions.SectionName))
    .Validate(
        options => options.IsValid(),
        $"{SwaggerAccessOptions.SectionName}:CookieLifetimeMinutes debe estar entre " +
        $"{SwaggerAccessOptions.MinLifetimeMinutes} y {SwaggerAccessOptions.MaxLifetimeMinutes}.")
    .ValidateOnStart();

builder.Services
    .AddOptions<DocumentationAccessOptions>()
    .Bind(builder.Configuration.GetSection(DocumentationAccessOptions.SectionName))
    .Validate(
        options => DocumentationAccessOptions.AreValidAccountIds(options.AccountIds),
        $"{DocumentationAccessOptions.SectionName}:AccountIds contiene identificadores inválidos.")
    .ValidateOnStart();

builder.Services.AddSingleton<SwaggerAccessTicketService>();
builder.Services.AddSingleton<SwaggerAccessCookie>();
builder.Services.AddSingleton<DocumentationAccessEvaluator>();
builder.Services.AddSingleton<IAuthorizationHandler, DocumentationAccessHandler>();

builder.Services
    .AddAuthorizationBuilder()
    .AddPolicy(AdminAccessOptions.PolicyName, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.AddRequirements(new AdminAccessRequirement());
    })
    .AddPolicy(SwaggerAccessOptions.PolicyName, policy =>
    {
        // Administrador o lector documental. Un lector no recibe acceso a
        // /api/v1/admin ni a ninguna operación de escritura de la API.
        policy.RequireAuthenticatedUser();
        policy.AddRequirements(new DocumentationAccessRequirement());
    });

builder.Services.Configure<AuthRateLimitOptions>(
    builder.Configuration.GetSection(AuthRateLimitOptions.SectionName));

builder.Services.Configure<ProxyOptions>(
    builder.Configuration.GetSection(ProxyOptions.SectionName));

builder.Services.Configure<ApiOptions>(
    builder.Configuration.GetSection(ApiOptions.SectionName));

// Data Protection solo protege la cookie antiforgery de Swagger. Si falta su
// clave fuera de Development, se desactiva Swagger para no tumbar la API móvil
// ni aceptar un key ring local no compartido entre réplicas.
var dataProtectionKey = builder.Configuration[
    $"{DataProtectionKeyRingOptions.SectionName}:KeyEncryptionKey"];

if (!builder.Environment.IsDevelopment() &&
    string.IsNullOrWhiteSpace(dataProtectionKey))
{
    builder.Services.PostConfigure<ApiOptions>(options => options.EnableSwagger = false);
}

// Azure Container Apps termina TLS en su ingress y reenvía HTTP.
// Seguridad estricta contra spoofing: nunca se confía ciegamente en X-Forwarded-For.
// Si TrustForwardedHeaders=true, se exige al menos una IP o red CIDR confiable.
var proxyConfig = builder.Configuration.GetSection(ProxyOptions.SectionName).Get<ProxyOptions>();

if (proxyConfig?.TrustForwardedHeaders == true)
{
    var hasTrustedProxies = proxyConfig.KnownProxies.Count > 0 || proxyConfig.KnownNetworks.Count > 0;
    if (!hasTrustedProxies)
    {
        throw new InvalidOperationException(
            "Proxy:TrustForwardedHeaders está activo pero no se especificó ninguna dirección o red confiable en " +
            "Proxy:KnownProxies o Proxy:KnownNetworks. Configure al menos un proxy o red CIDR confiable para evitar spoofing.");
    }

    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;

        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();

        foreach (var proxy in proxyConfig.KnownProxies)
        {
            if (IPAddress.TryParse(proxy, out var ip))
            {
                options.KnownProxies.Add(ip);
            }
        }

        foreach (var network in proxyConfig.KnownNetworks)
        {
            var parts = network.Split('/');
            if (parts.Length == 2 && IPAddress.TryParse(parts[0], out var prefix) && int.TryParse(parts[1], out var prefixLength))
            {
                options.KnownIPNetworks.Add(new System.Net.IPNetwork(prefix, prefixLength));
            }
        }
    });
}

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.OnRejected = async (context, cancellationToken) =>
    {
        // 1. Distinguir HTTP 503 (indisponibilidad técnica de Redis) de HTTP 429 (límite superado)
        if (context.Lease.TryGetMetadata(DistributedRateLimitLease.IsServiceUnavailableMetadataName, out var isUnavailableObj) &&
            isUnavailableObj is true)
        {
            context.HttpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;

            var unavailableProblem = ApiProblemDetails.Create(
                context.HttpContext,
                StatusCodes.Status503ServiceUnavailable,
                detail: "Servicio de control de tasa no disponible temporalmente. Intente más tarde.");

            await ApiProblemDetailsWriter
                .WriteAsync(context.HttpContext, unavailableProblem, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        // 2. HTTP 429 (límite superado)
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter = Math
                .Ceiling(retryAfter.TotalSeconds)
                .ToString(CultureInfo.InvariantCulture);
        }

        // No se registra la IP ni el correo intentado.
        var problem = ApiProblemDetails.Create(
            context.HttpContext,
            StatusCodes.Status429TooManyRequests,
            detail: "Demasiados intentos. Intenta de nuevo más tarde.");

        await ApiProblemDetailsWriter
            .WriteAsync(context.HttpContext, problem, cancellationToken)
            .ConfigureAwait(false);
    };

    options.AddPolicy(
        AuthRateLimitPolicies.Register,
        httpContext =>
        {
            var limits = httpContext.RequestServices
                .GetRequiredService<IOptions<AuthRateLimitOptions>>()
                .Value;
            var distributedLimiter = httpContext.RequestServices
                .GetRequiredService<IDistributedRateLimiter>();
            var partitionKey = GetClientPartitionKey(httpContext, limits.IpHashSalt);
            var redisKey = $"unihome:rl:{AuthRateLimitPolicies.Register}:{partitionKey}";

            return RateLimitPartition.Get(
                redisKey,
                key => new DistributedRateLimiterBridge(
                    distributedLimiter,
                    key,
                    Math.Max(1, limits.RegisterPermitLimit),
                    TimeSpan.FromSeconds(Math.Max(1, limits.RegisterWindowSeconds))));
        });

    options.AddPolicy(
        AuthRateLimitPolicies.Login,
        httpContext =>
        {
            var limits = httpContext.RequestServices
                .GetRequiredService<IOptions<AuthRateLimitOptions>>()
                .Value;
            var distributedLimiter = httpContext.RequestServices
                .GetRequiredService<IDistributedRateLimiter>();
            var partitionKey = GetClientPartitionKey(httpContext, limits.IpHashSalt);
            var redisKey = $"unihome:rl:{AuthRateLimitPolicies.Login}:{partitionKey}";

            return RateLimitPartition.Get(
                redisKey,
                key => new DistributedRateLimiterBridge(
                    distributedLimiter,
                    key,
                    Math.Max(1, limits.LoginPermitLimit),
                    TimeSpan.FromSeconds(Math.Max(1, limits.LoginWindowSeconds))));
        });

    options.AddPolicy(
        AuthRateLimitPolicies.Refresh,
        httpContext =>
        {
            var limits = httpContext.RequestServices
                .GetRequiredService<IOptions<AuthRateLimitOptions>>()
                .Value;
            var distributedLimiter = httpContext.RequestServices
                .GetRequiredService<IDistributedRateLimiter>();
            var partitionKey = GetClientPartitionKey(httpContext, limits.IpHashSalt);
            var redisKey = $"unihome:rl:{AuthRateLimitPolicies.Refresh}:{partitionKey}";

            return RateLimitPartition.Get(
                redisKey,
                key => new DistributedRateLimiterBridge(
                    distributedLimiter,
                    key,
                    Math.Max(1, limits.RefreshPermitLimit),
                    TimeSpan.FromSeconds(Math.Max(1, limits.RefreshWindowSeconds))));
        });

    options.AddPolicy(
        AuthRateLimitPolicies.ConfirmEmail,
        httpContext =>
        {
            var limits = httpContext.RequestServices
                .GetRequiredService<IOptions<AuthRateLimitOptions>>()
                .Value;
            var distributedLimiter = httpContext.RequestServices
                .GetRequiredService<IDistributedRateLimiter>();
            var partitionKey = GetClientPartitionKey(httpContext, limits.IpHashSalt);
            var redisKey = $"unihome:rl:{AuthRateLimitPolicies.ConfirmEmail}:{partitionKey}";

            return RateLimitPartition.Get(
                redisKey,
                key => new DistributedRateLimiterBridge(
                    distributedLimiter,
                    key,
                    Math.Max(1, limits.ConfirmEmailPermitLimit),
                    TimeSpan.FromSeconds(Math.Max(1, limits.ConfirmEmailWindowSeconds))));
        });

    options.AddPolicy(
        AuthRateLimitPolicies.Resend,
        httpContext =>
        {
            var limits = httpContext.RequestServices
                .GetRequiredService<IOptions<AuthRateLimitOptions>>()
                .Value;
            var distributedLimiter = httpContext.RequestServices
                .GetRequiredService<IDistributedRateLimiter>();
            var partitionKey = GetClientPartitionKey(httpContext, limits.IpHashSalt);
            var redisKey = $"unihome:rl:{AuthRateLimitPolicies.Resend}:{partitionKey}";

            return RateLimitPartition.Get(
                redisKey,
                key => new DistributedRateLimiterBridge(
                    distributedLimiter,
                    key,
                    Math.Max(1, limits.ResendPermitLimit),
                    TimeSpan.FromSeconds(Math.Max(1, limits.ResendWindowSeconds))));
        });

    options.AddPolicy(
        AuthRateLimitPolicies.PasswordResetRequest,
        httpContext =>
        {
            var limits = httpContext.RequestServices
                .GetRequiredService<IOptions<AuthRateLimitOptions>>()
                .Value;
            var distributedLimiter = httpContext.RequestServices
                .GetRequiredService<IDistributedRateLimiter>();
            var partitionKey = GetClientPartitionKey(httpContext, limits.IpHashSalt);
            var redisKey = $"unihome:rl:{AuthRateLimitPolicies.PasswordResetRequest}:{partitionKey}";

            return RateLimitPartition.Get(
                redisKey,
                key => new DistributedRateLimiterBridge(
                    distributedLimiter,
                    key,
                    Math.Max(1, limits.PasswordResetRequestPermitLimit),
                    TimeSpan.FromSeconds(Math.Max(1, limits.PasswordResetRequestWindowSeconds))));
        });

    options.AddPolicy(
        AuthRateLimitPolicies.PasswordResetConfirm,
        httpContext =>
        {
            var limits = httpContext.RequestServices
                .GetRequiredService<IOptions<AuthRateLimitOptions>>()
                .Value;
            var distributedLimiter = httpContext.RequestServices
                .GetRequiredService<IDistributedRateLimiter>();
            var partitionKey = GetClientPartitionKey(httpContext, limits.IpHashSalt);
            var redisKey = $"unihome:rl:{AuthRateLimitPolicies.PasswordResetConfirm}:{partitionKey}";

            return RateLimitPartition.Get(
                redisKey,
                key => new DistributedRateLimiterBridge(
                    distributedLimiter,
                    key,
                    Math.Max(1, limits.PasswordResetConfirmPermitLimit),
                    TimeSpan.FromSeconds(Math.Max(1, limits.PasswordResetConfirmWindowSeconds))));
        });

    options.AddPolicy(
        AuthRateLimitPolicies.DocumentUpload,
        httpContext =>
        {
            var limits = httpContext.RequestServices
                .GetRequiredService<IOptions<AuthRateLimitOptions>>()
                .Value;
            var distributedLimiter = httpContext.RequestServices
                .GetRequiredService<IDistributedRateLimiter>();
            var partitionKey = GetClientPartitionKey(httpContext, limits.IpHashSalt);
            var redisKey = $"unihome:rl:{AuthRateLimitPolicies.DocumentUpload}:{partitionKey}";

            return RateLimitPartition.Get(
                redisKey,
                key => new DistributedRateLimiterBridge(
                    distributedLimiter,
                    key,
                    Math.Max(1, limits.DocumentUploadPermitLimit),
                    TimeSpan.FromSeconds(Math.Max(1, limits.DocumentUploadWindowSeconds))));
        });
});

builder.Services.AddHsts(options =>
{
    // Azure termina TLS en el ingress. La política se emite solo cuando la
    // request ya es HTTPS (X-Forwarded-Proto confiable) y evita preload, que
    // requiere autorización explícita sobre el dominio.
    options.MaxAge = TimeSpan.FromDays(365);
    options.IncludeSubDomains = true;
    options.Preload = false;
});

builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        context.ProblemDetails.Extensions["traceId"] =
            ApiProblemDetails.GetTraceId(context.HttpContext);
    };
});
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var problem = ApiProblemDetails.CreateValidation(context.HttpContext, context.ModelState);

        return new BadRequestObjectResult(problem)
        {
            ContentTypes = { ApiProblemDetailsWriter.ContentType }
        };
    };
});

builder.Services
    .AddHealthChecks()
    .AddCheck(
        "self",
        () => HealthCheckResult.Healthy("Proceso vivo."),
        tags: [HealthCheckTags.Live])
    .AddCheck<StorageHealthCheck>(
        "storage",
        tags: [HealthCheckTags.Ready])
    .AddCheck<RedisHealthCheck>(
        "redis",
        tags: [HealthCheckTags.Degraded]);

builder.Services.AddOpenApi("v1", options =>
{
    // Esquema nativo para que el contrato documente el Bearer de logout sin
    // instalar Scalar ni Swagger UI.
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??=
            new Dictionary<string, IOpenApiSecurityScheme>(StringComparer.Ordinal);
        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "Token de acceso JWT emitido por POST /api/v1/auth/login."
        };

        // El generador nativo describe todos los enums como integer. El contrato
        // HTTP, y el consumidor Android, usan los nombres string; se corrige cada
        // componente público después de generar los esquemas sin tocar el runtime.
        if (document.Components.Schemas is { } schemas)
        {
            foreach (var (name, enumType) in PublicApiEnums.Schemas)
            {
                if (schemas.TryGetValue(name, out var rawSchema) &&
                    rawSchema is OpenApiSchema schema)
                {
                    schema.Type = JsonSchemaType.String;
                    schema.Format = null;
                    schema.Enum = Enum.GetNames(enumType)
                        .Select(value => (JsonNode)JsonValue.Create(value)!)
                        .ToList();
                }
            }
        }

        return Task.CompletedTask;
    });

    options.AddOperationTransformer((operation, context, _) =>
    {
        var relativePath = context.Description.RelativePath?.TrimStart('/');

        // universidadId es obligatorio en el contrato de exploración. El DTO lo
        // declara nullable para poder responder 400 con ProblemDetails; el
        // documento OpenAPI debe reflejar la obligatoriedad real.
        if (string.Equals(relativePath, "api/v1/exploracion/mapa", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(relativePath, "api/v1/exploracion/lista", StringComparison.OrdinalIgnoreCase))
        {
            var universityParameter = operation.Parameters?
                .FirstOrDefault(parameter =>
                    string.Equals(parameter.Name, "universidadId", StringComparison.OrdinalIgnoreCase));

            if (universityParameter is OpenApiParameter openApiParameter)
            {
                openApiParameter.Required = true;
            }

            foreach (var parameter in operation.Parameters ?? [])
            {
                if (parameter.Schema is not OpenApiSchema schema)
                {
                    continue;
                }

                if (string.Equals(parameter.Name, "page", StringComparison.OrdinalIgnoreCase))
                {
                    schema.Minimum = "1";
                }
                else if (string.Equals(parameter.Name, "pageSize", StringComparison.OrdinalIgnoreCase))
                {
                    schema.Minimum = "1";
                    schema.Maximum = "100";
                }
            }
        }

        if (string.Equals(
                relativePath,
                UnitPhotosOpenApiContract.RelativePath,
                StringComparison.OrdinalIgnoreCase) &&
            string.Equals(
                context.Description.HttpMethod,
                UnitPhotosOpenApiContract.Method,
                StringComparison.OrdinalIgnoreCase))
        {
            UnitPhotosOpenApiContract.Apply(operation);
        }

        if (DocumentUploadOpenApiContract.AppliesTo(relativePath) &&
            string.Equals(
                context.Description.HttpMethod,
                DocumentUploadOpenApiContract.Method,
                StringComparison.OrdinalIgnoreCase))
        {
            DocumentUploadOpenApiContract.Apply(operation);
        }

        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        var requiresAuthentication = metadata.OfType<IAuthorizeData>().Any() &&
            !metadata.OfType<IAllowAnonymous>().Any();

        if (!requiresAuthentication)
        {
            return Task.CompletedTask;
        }

        operation.Security ??= [];
        operation.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference("Bearer", context.Document)] = []
        });

        return Task.CompletedTask;
    });
});

var app = builder.Build();

// Cabeceras de endurecimiento aplicadas a todas las respuestas, incluidas las
// generadas por el manejador de errores (OnStarting se ejecuta al iniciar el
// envío). La CSP estricta es para respuestas de API; Swagger UI necesita una
// política que permita sus recursos propios e inline.
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        var headers = context.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        // Bloque 2 (auditoría): versión visible en toda respuesta, no solo
        // en /health/*. No es un dato sensible (no distingue entornos ni
        // expone configuración), así que se expone sin condición.
        headers["X-UniHome-Version"] = ApiVersionInfo.Version;

        var path = context.Request.Path;
        var isSwaggerUi = path.StartsWithSegments("/swagger") || path == "/";
        headers["Content-Security-Policy"] = isSwaggerUi
            ? "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; object-src 'none'; form-action 'self'"
            : "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";

        if (isSwaggerUi || path.StartsWithSegments("/openapi"))
        {
            // La documentación es interna y autenticada; no debe quedar en cachés
            // compartidas ni indexarse. Los assets de Swagger UI se sirven con la
            // misma política porque el navegador los solicita desde /swagger.
            headers.CacheControl = "no-store";
            headers["X-Robots-Tag"] = "noindex, nofollow";
        }

        if (path.StartsWithSegments("/api/v1/auth") ||
            path.StartsWithSegments("/api/v1/cuentas") ||
            path.StartsWithSegments("/api/v1/perfil") ||
            path.StartsWithSegments("/api/v1/expedientes") ||
            path.StartsWithSegments("/api/v1/admin/expedientes") ||
            path.StartsWithSegments("/api/v1/publicaciones") ||
            path.StartsWithSegments("/api/v1/mis-propiedades") ||
            path.StartsWithSegments("/api/v1/dispositivos") ||
            path.StartsWithSegments("/api/v1/visitas") ||
            path.StartsWithSegments("/api/v1/mis-horarios-visita") ||
            IsUnitVisitPath(path))
        {
            headers.CacheControl = "no-store";
        }

        return Task.CompletedTask;
    });

    await next();
});

var jwtSettings = app.Services.GetRequiredService<IOptions<JwtOptions>>().Value;

if (jwtSettings.EphemeralSigningKey)
{
    app.Logger.LogWarning(
        "JWT:SigningKey no está configurada. Se usa una clave efímera de Development; " +
        "los tokens emitidos dejarán de ser válidos al reiniciar el proceso.");
}

var documentSecurity = app.Services
    .GetRequiredService<IOptions<DocumentSecurityOptions>>()
    .Value;

if (documentSecurity.EphemeralEncryptionKey)
{
    app.Logger.LogWarning(
        "DocumentSecurity:EncryptionKey no está configurada. Se usa una clave efímera de " +
        "Development; los documentos cifrados dejarán de poder abrirse al reiniciar el proceso.");
}

var dataProtection = app.Services
    .GetRequiredService<IOptions<DataProtectionKeyRingOptions>>()
    .Value;

if (dataProtection.Misconfigured)
{
    app.Logger.LogError(
        "DataProtection:KeyEncryptionKey no está configurada. Swagger se desactiva; " +
        "la API móvil continúa y no se usa un key ring local como sustituto.");
}
else if (dataProtection.EphemeralKey)
{
    app.Logger.LogWarning(
        "DataProtection:KeyEncryptionKey no está configurada. Se usa una clave efímera de " +
        "Development; el key ring compartido dejará de poder descifrarse al reiniciar el proceso.");
}

// Errores homogéneos: excepciones no controladas y códigos sin cuerpo.
app.UseExceptionHandler();
app.UseStatusCodePages(async statusCodeContext =>
{
    var http = statusCodeContext.HttpContext;

    if (http.Response.HasStarted)
    {
        return;
    }

    var problem = ApiProblemDetails.Create(http, http.Response.StatusCode);
    await ApiProblemDetailsWriter
        .WriteAsync(http, problem, http.RequestAborted)
        .ConfigureAwait(false);
});

var proxyCurrentConfig = app.Services.GetRequiredService<IOptions<ProxyOptions>>().Value;

if (proxyCurrentConfig.TrustForwardedHeaders)
{
    // Debe ir antes de HSTS, HTTPS redirection, rate limiter y autenticación:
    // todos ellos deben ver el esquema/IP ya reescritos, no los del salto HTTP
    // interno entre el ingress de Container Apps y este proceso.
    app.UseForwardedHeaders();
}

if (!app.Environment.IsDevelopment())
{
    // El ingress de Container Apps termina TLS y reenvía HTTP. HSTS se emite
    // también con X-Forwarded-Proto: https, aunque la allowlist de proxies no
    // cubra el salto interno; esa cabecera solo decide este header y no altera
    // el esquema ni la IP usados por autenticación o rate limiting.
    app.UseMiddleware<StrictTransportSecurityMiddleware>();
    app.UseHttpsRedirection();
}

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// Bloque 2 (auditoría): compresión y output cache solo para los cuatro GET
// públicos declarados en OutputCachePolicies. UseWhen rama el pipeline sin
// desviarlo: las peticiones que no igualan el predicado siguen de largo sin
// compresión ni intento de servir/guardar desde caché. El predicado revisa
// método + ruta exacta (o el patrón de /unidades/{id}/tarjeta); la decisión
// fina de "esta respuesta en particular lleva datos personales" (lista/
// tarjeta con sesión) la toma la política de output cache de arriba
// (With(...)); la compresión aquí comparte el mismo filtro de ruta porque
// esas dos rutas con sesión igual pasan por este branch, solo que el output
// cache ya decidió no participar para ellas — comprimir su JSON de todas
// formas no filtra nada (la respuesta sigue siendo del propio llamante).
app.UseWhen(
    context => HttpMethods.IsGet(context.Request.Method) &&
               PublicCacheablePaths.Matches(context.Request.Path),
    branch =>
    {
        branch.UseResponseCompression();
        branch.UseOutputCache();
    });

var apiOptions = app.Services.GetRequiredService<IOptions<ApiOptions>>().Value;

if (apiOptions.EnableSwagger)
{
    // Documento OpenAPI nativo de .NET 10; Swagger UI solo lo renderiza, no lo
    // genera (sin Swashbuckle.AspNetCore completo). El esquema Bearer y los
    // requisitos de seguridad por operación ya están en el documento (ver
    // AddOpenApi arriba), así que el botón "Authorize" de Swagger UI los toma
    // de ahí sin configuración adicional.
    //
    // Ni el JSON ni la interfaz son anónimos. La policy documental admite al
    // administrador configurado o a un lector de DocumentationAccess. El
    // navegador inicia sesión en /swagger/login; un cliente Bearer también
    // puede canjearlo por la cookie de corta vida para cargar Swagger UI.
    app.MapOpenApi()
        .RequireAuthorization(SwaggerAccessOptions.PolicyName);
    app.UseMiddleware<SwaggerAccessMiddleware>();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "UniHome API v1");
        options.RoutePrefix = "swagger";
        options.IndexStream = () => new MemoryStream(
            Encoding.UTF8.GetBytes(SwaggerUiIndexHtml.Content));
    });
    app.MapGet("/", () => Results.Redirect("/swagger"))
        .RequireAuthorization(SwaggerAccessOptions.PolicyName)
        .ExcludeFromDescription();
}

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains(HealthCheckTags.Live),
    ResponseWriter = HealthResponseWriter.WriteAsync
}).AllowAnonymous();

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains(HealthCheckTags.Ready),
    ResponseWriter = HealthResponseWriter.WriteAsync
}).AllowAnonymous();

// Redis es una dependencia degradada: su caída deshabilita las rutas
// fail-closed de rate limiting, pero no debe retirar la réplica del balanceo
// porque MongoDB sigue siendo la fuente autoritativa de sesiones y hay
// operaciones autenticadas que pueden continuar. No se usa para routing.
app.MapHealthChecks("/health/degraded", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains(HealthCheckTags.Degraded),
    ResponseWriter = HealthResponseWriter.WriteAsync
}).AllowAnonymous();

app.MapControllers();

app.Run();

// M15: /api/v1/unidades/{unitId}/horarios-visita y /visitas. No se marca
// todo /unidades porque la tarjeta pública sí usa output cache.
static bool IsUnitVisitPath(PathString path) =>
    path.StartsWithSegments("/api/v1/unidades") &&
    path.Value is { } value &&
    (value.EndsWith("/horarios-visita", StringComparison.OrdinalIgnoreCase) ||
     value.EndsWith("/visitas", StringComparison.OrdinalIgnoreCase));

static string GetClientPartitionKey(HttpContext context, string? salt) =>
    ClientIpHasher.Hash(context.Connection.RemoteIpAddress?.ToString(), salt);

public partial class Program { }
