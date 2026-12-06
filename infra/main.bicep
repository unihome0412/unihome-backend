// Bloque 3 de la auditoría de evaluación v2 (sección Backend): infraestructura
// como código de los recursos REALES de rg-unihome-dev (East US), leídos con
// `az resource list` / `az <servicio> show` el 2026-11-27. Desde la sesión B
// (2026-12-06) minReplicas/maxReplicas valen 2 como estado objetivo aprobado
// para H; el recurso desplegado sigue en 1/1 hasta ejecutar el runbook. No crea nada nuevo
// por sí solo: describe lo que ya existe para poder validarlo (`az bicep
// build`, `az deployment group what-if`, ambos de solo lectura) antes de que
// cualquier cambio futuro pase por este archivo. Ningún valor de secreto vive
// aquí: los 17 secretos del Container App se reciben como parámetros @secure()
// sin valor por defecto (ver main.parameters.example.json, con placeholders,
// nunca secretos reales).
//
// Application Insights (Bloque 4, 2026-11-30): recurso real `appi-unihome-dev`
// creado con `az monitor app-insights component create` (no con
// `az deployment group create` contra este Bicep, a propósito: aplicar el
// archivo completo habría re-evaluado también ACR y Container App, ya
// corregidos fuera de banda — ver Memoria.md). Este archivo se actualiza
// solo como documentación del estado real; `appInsights` abajo describe el
// recurso workspace-based ya existente para que un `what-if` futuro lo
// reconozca en vez de proponer crearlo de nuevo. Ver
// docs/azure-infraestructura.md.

targetScope = 'resourceGroup'

@description('Región de todos los recursos. Real: eastus.')
param location string = 'eastus'

@description('Nombre del Log Analytics workspace existente (log-unihome-dev).')
param logAnalyticsWorkspaceName string = 'log-unihome-dev'

@description('Retención de logs en días. Real: 30.')
param logAnalyticsRetentionInDays int = 30

@description('Nombre del Azure Container Registry existente (acrunihomedev).')
param containerRegistryName string = 'acrunihomedev'

@description('SKU del ACR. Real: Basic.')
@allowed(['Basic', 'Standard', 'Premium'])
param containerRegistrySku string = 'Basic'

@description('Nombre del entorno de Container Apps existente (cae-unihome-dev).')
param containerAppsEnvironmentName string = 'cae-unihome-dev'

@description('Nombre de la Container App existente (unihome-api).')
param containerAppName string = 'unihome-api'

@description('Nombre del recurso de Application Insights existente (appi-unihome-dev), workspace-based sobre logAnalyticsWorkspaceName.')
param applicationInsightsName string = 'appi-unihome-dev'

@description('Imagen completa (registro/repositorio:tag) a desplegar. Debe ser un SHA de commit, nunca "latest" (ver docs/despliegue-azure.md). Real en producción al redactar este archivo: ver docs/sprint-08-cierre.md.')
param containerImage string = 'acrunihomedev.azurecr.io/unihome-api:6af478e9f2b5d7857db35f41d994221637c1823d'

@description('CPU por réplica, en vCPU. Real: 0.25.')
param containerCpuCores string = '0.25'

@description('Memoria por réplica. Real: 0.5Gi.')
param containerMemory string = '0.5Gi'

@description('Réplicas mínimas. Estado objetivo aprobado para H: 2. El recurso desplegado sigue en 1 hasta ejecutar el runbook de habilitación; este valor evita que un CD completo restaure una sola réplica.')
param minReplicas int = 2

@description('Réplicas máximas. Estado objetivo aprobado para H: 2. Se mantiene igual a minReplicas para no ocultar escalado no autorizado.')
param maxReplicas int = 2

@description('Sufijo de revisión para esta implementación (p. ej. sprintNN-YYYYMMDD). No tiene valor por defecto real: cada despliegue debe indicar uno propio.')
param revisionSuffix string = 'auditoria-bloque3-placeholder'

@description('Variables de entorno no sensibles, en el formato real observado.')
param plainEnvironmentVariables array = [
  { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
  { name: 'Proxy__TrustForwardedHeaders', value: 'true' }
  { name: 'Jwt__Issuer', value: 'UniHome' }
  { name: 'Jwt__Audience', value: 'UniHome.Mobile' }
  { name: 'MongoDb__DatabaseName', value: 'unihome_verificacion' }
  { name: 'Smtp__Host', value: 'smtp-relay.brevo.com' }
  { name: 'Smtp__Port', value: '587' }
  { name: 'Smtp__UseStartTls', value: 'true' }
  { name: 'Smtp__FromEmail', value: 'unihome0412@gmail.com' }
  { name: 'Smtp__FromName', value: 'UniHome' }
  { name: 'Api__EnableSwagger', value: 'true' }
  { name: 'Redis__Enabled', value: 'true' }
  { name: 'Cloudinary__PublicBaseUrl', value: 'https://unihome-api.agreeablesky-4cd63e24.eastus.azurecontainerapps.io' }
  { name: 'Proxy__KnownProxies__0', value: '127.0.0.1' }
  { name: 'Proxy__KnownProxies__1', value: '::1' }
  { name: 'DocumentAnalysis__TesseractLanguage', value: 'spa+eng' }
  { name: 'Admin__AccountIds__0', value: '154dd2d0c9f94a16a6e35319aa350ecd' }
  { name: 'SwaggerAccess__CookieLifetimeMinutes', value: '15' }
  { name: 'Proxy__KnownNetworks__0', value: '100.64.0.0/10' }
  { name: 'PasswordRecovery__ResetLinkBaseUrl', value: 'https://unihome0412.github.io/unihome-landing-page/restablecer' }
  { name: 'Ai__Model', value: 'gemini-3.5-flash-lite' }
  { name: 'Verification__AutoDecision__Enabled', value: 'true' }
  { name: 'Verification__AutoDecision__FallbackTimeoutSeconds', value: '180' }
  { name: 'Verification__AutoDecision__PollIntervalSeconds', value: '15' }
  { name: 'Verification__AutoDecision__RejectOnSuspiciousSignals', value: 'true' }
]

@description('Valores de los 17 secretos del Container App (16 reales + Data Protection de M16). Sin valor por defecto a propósito: quien aplique este archivo debe suministrarlos desde un almacén seguro (nunca desde un archivo versionado). Ver main.parameters.example.json para los nombres, con placeholders.')
@secure()
param containerAppSecretValues object

// Mismo orden que `az containerapp show --name unihome-api` (2026-11-27):
// what-if compara arreglos por posición, así que reordenar esta lista frente
// a la real haría parecer un cambio donde no lo hay.
var secretDefinitions = [
  { name: 'mongodb-connection-string', envName: 'MongoDb__ConnectionString', value: containerAppSecretValues.mongoDbConnectionString }
  { name: 'smtp-username', envName: 'Smtp__Username', value: containerAppSecretValues.smtpUsername }
  { name: 'upstash-rest-url', envName: 'Redis__RestUrl', value: containerAppSecretValues.upstashRestUrl }
  { name: 'upstash-rest-token', envName: 'Redis__RestToken', value: containerAppSecretValues.upstashRestToken }
  { name: 'auth-rate-limit-ip-hash-salt', envName: 'Auth__RateLimit__IpHashSalt', value: containerAppSecretValues.authRateLimitIpHashSalt }
  { name: 'cloudinary-cloud-name', envName: 'Cloudinary__CloudName', value: containerAppSecretValues.cloudinaryCloudName }
  { name: 'smtp-password', envName: 'Smtp__Password', value: containerAppSecretValues.smtpPassword }
  // El pull de ACR usa la identidad administrada del Container App, no
  // usuario/password. El secreto legado `acrunihomedevazurecrio-...` ya no
  // existe en el recurso; no se recrea. En su lugar se declara el secreto de
  // Gemini que sí referencia `Ai__ApiKey` en la revisión real.
  { name: 'gemini-api-key', envName: 'Ai__ApiKey', value: containerAppSecretValues.geminiApiKey }
  { name: 'jwt-signing-key', envName: 'Jwt__SigningKey', value: containerAppSecretValues.jwtSigningKey }
  { name: 'verification-code-hmac-secret', envName: 'VerificationCode__HmacSecret', value: containerAppSecretValues.verificationCodeHmacSecret }
  // Procedimiento de respaldo (docs/mongodb-promocion.md §5) en Bloque 4 real;
  // aquí solo se declara el secreto existente.
  { name: 'backup-recovery-key', envName: '', value: containerAppSecretValues.backupRecoveryKey }
  { name: 'document-encryption-key', envName: 'DocumentSecurity__EncryptionKey', value: containerAppSecretValues.documentEncryptionKey }
  { name: 'cloudinary-api-secret', envName: 'Cloudinary__ApiSecret', value: containerAppSecretValues.cloudinaryApiSecret }
  { name: 'cloudinary-api-key', envName: 'Cloudinary__ApiKey', value: containerAppSecretValues.cloudinaryApiKey }
  { name: 'document-url-signing-key', envName: 'DocumentSecurity__UrlSigningKey', value: containerAppSecretValues.documentUrlSigningKey }
  // Bloque 4: secreto creado el 2026-11-30 (`az containerapp secret set`),
  // todavía sin esta variable de entorno en la revisión activa real al
  // escribir este archivo — se agrega en la misma `az containerapp update`
  // que despliega v1.9.0 (una sola revisión nueva, ver docs/sprint-0X-cierre.md).
  { name: 'appinsights-connection-string', envName: 'Observability__ApplicationInsightsConnectionString', value: containerAppSecretValues.applicationInsightsConnectionString }
  // M16-001: clave exclusiva de Data Protection, 32 bytes Base64. Debe ser
  // idéntica entre réplicas y estable entre despliegues. No se genera aquí.
  { name: 'data-protection-key-encryption-key', envName: 'DataProtection__KeyEncryptionKey', value: containerAppSecretValues.dataProtectionKeyEncryptionKey }
]

var secretsWithEnvironmentVariable = filter(secretDefinitions, secret => secret.envName != '')
var secretEnvironmentVariables = [for secret in secretsWithEnvironmentVariable: {
  name: secret.envName
  secretRef: secret.name
}]

resource logAnalyticsWorkspace 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: logAnalyticsWorkspaceName
  location: location
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: logAnalyticsRetentionInDays
    publicNetworkAccessForIngestion: 'Enabled'
    publicNetworkAccessForQuery: 'Enabled'
  }
}

resource containerRegistry 'Microsoft.ContainerRegistry/registries@2023-11-01-preview' = {
  name: containerRegistryName
  location: location
  sku: {
    name: containerRegistrySku
  }
  properties: {
    // adminUserEnabled: false es un cambio real (no solo documentación).
    // Verificado en modo lectura antes de este cambio que nada lo usa: el
    // pull de la Container App va por identidad administrada (registries[0]
    // con identity:'system', username/password vacíos), el secreto
    // acrunihomedevazurecrio-acrunihomedev no tiene envName (no lo referencia
    // ninguna variable de entorno) y los workflows de CI/CD autentican por
    // OIDC + az acr login sin credenciales de admin. Aplicar contra el
    // recurso real (az acr update --admin-enabled false) requiere
    // aprobación explícita aparte de este Bicep — ver docs/azure-infraestructura.md.
    //
    // publicNetworkAccess sí describe el ACR real tal como está hoy (SKU
    // Basic, sin soporte de endpoints privados/reglas de red); cambiarlo
    // requeriría subir de SKU, decisión de costo para el Bloque 4/5.
    // SonarCloud (azureresourcemanager:S6329) está excluido solo para esta
    // propiedad en .github/workflows/ci.yml con la misma referencia.
    adminUserEnabled: false
    anonymousPullEnabled: false
    dataEndpointEnabled: false
    publicNetworkAccess: 'Enabled'
    networkRuleBypassOptions: 'AzureServices'
    encryption: {
      status: 'disabled'
    }
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02-preview' = {
  name: applicationInsightsName
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logAnalyticsWorkspace.id
    IngestionMode: 'LogAnalytics'
  }
}

resource containerAppsEnvironment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: containerAppsEnvironmentName
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logAnalyticsWorkspace.properties.customerId
        sharedKey: logAnalyticsWorkspace.listKeys().primarySharedKey
      }
    }
    zoneRedundant: false
    peerAuthentication: {
      mtls: {
        enabled: false
      }
    }
    peerTrafficConfiguration: {
      encryption: {
        enabled: false
      }
    }
    workloadProfiles: [
      {
        name: 'Consumption'
        workloadProfileType: 'Consumption'
      }
    ]
  }
}

resource containerApp 'Microsoft.App/containerApps@2024-03-01' = {
  name: containerAppName
  location: location
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    environmentId: containerAppsEnvironment.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      maxInactiveRevisions: 100
      ingress: {
        external: true
        targetPort: 8080
        exposedPort: 0
        transport: 'Auto'
        allowInsecure: false
        traffic: [
          {
            latestRevision: true
            weight: 100
          }
        ]
      }
      registries: [
        {
          server: '${containerRegistryName}.azurecr.io'
          identity: 'system'
        }
      ]
      // El linter no rastrea el valor hasta containerAppSecretValues (@secure())
      // a través de secretDefinitions/el iterador; sí es un valor seguro, solo
      // la indirección impide que el análisis estático lo confirme.
      #disable-next-line use-secure-value-for-secure-inputs
      secrets: [for secret in secretDefinitions: {
        name: secret.name
        value: secret.value
      }]
    }
    template: {
      revisionSuffix: revisionSuffix
      containers: [
        {
          name: containerAppName
          image: containerImage
          resources: {
            cpu: json(containerCpuCores)
            memory: containerMemory
          }
          // Ruido conocido de what-if: la Container App real intercala las
          // variables de secretRef entre las planas según cuándo se agregó
          // cada una por sprint; agruparlas aquí (todas las planas, luego
          // todas las de secreto) es el mismo conjunto de variables con el
          // mismo valor, solo que what-if lo compara por posición y marca
          // la reordenación como "modify" aunque no cambie nada funcional.
          env: concat(plainEnvironmentVariables, secretEnvironmentVariables)
          probes: [
            {
              type: 'Liveness'
              httpGet: {
                path: '/health/live'
                port: 8080
              }
              initialDelaySeconds: 5
              periodSeconds: 10
              failureThreshold: 3
            }
            {
              type: 'Readiness'
              httpGet: {
                path: '/health/ready'
                port: 8080
              }
              initialDelaySeconds: 5
              periodSeconds: 10
              failureThreshold: 3
            }
          ]
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: maxReplicas
      }
    }
  }
}

// AcrPull para la identidad administrada del Container App, acotado al ACR
// (no a la suscripción ni al grupo de recursos). El nombre es el GUID real
// verificado con `az role assignment list --assignee <principalId> --all`
// (2026-11-27): si se usa un guid() calculado en vez de este, what-if
// propone crear un segundo role assignment equivalente en vez de reconocer
// el existente.
resource acrPullRoleAssignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: '0f241659-91ff-4323-bb21-32ee54c901b5'
  scope: containerRegistry
  properties: {
    principalId: containerApp.identity.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')
  }
}

output containerAppFqdn string = containerApp.properties.configuration.ingress.fqdn
output containerAppsEnvironmentDefaultDomain string = containerAppsEnvironment.properties.defaultDomain
output containerAppPrincipalId string = containerApp.identity.principalId
