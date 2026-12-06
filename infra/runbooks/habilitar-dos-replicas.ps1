#requires -Version 7.0
<#
.SYNOPSIS
  Runbook de solo lectura y cambio controlado para habilitar 2 réplicas de
  UniHome en Azure Container Apps.

.DESCRIPTION
  NO se ejecuta desde CI. No crea una API, URL, ACR ni base de datos nuevas:
  cambia minReplicas/maxReplicas de la misma Container App y de la misma
  revisión/digest. No imprime secretos, valores de entorno sensibles ni
  cadenas de conexión.

  Modos:
    Check    Solo lectura. Registra estado, digest, escalado e ingress.
    Apply    Exige -ExecuteChange, -BudgetApproved, -CompatibilityApproved y
             -AuthorizedBy. Cambia a 2/2 y espera 2 réplicas saludables.
    Verify   Solo lectura. Comprueba que el estado sigue en 2/2 tras otro CD.
    Rollback Exige -ExecuteChange. Restaura el escalado registrado en
             pre-change-state.json; no restaura ni modifica datos.

.EXAMPLE
  pwsh ./infra/runbooks/habilitar-dos-replicas.ps1 -Mode Check

.EXAMPLE
  pwsh ./infra/runbooks/habilitar-dos-replicas.ps1 -Mode Apply `
    -ExecuteChange -BudgetApproved -CompatibilityApproved `
    -AuthorizedBy "nombre-responsable"
#>
[CmdletBinding()]
param(
    [ValidateSet('Check', 'Apply', 'Verify', 'Rollback')]
    [string]$Mode = 'Check',

    [string]$SubscriptionId = '6d553636-41d1-4c29-bbb3-418894b0b659',
    [string]$ResourceGroup = 'rg-unihome-dev',
    [string]$ContainerApp = 'unihome-api',
    [string]$AcrName = 'acrunihomedev',

    # Digest certificado que debe conservarse. El valor por defecto es el
    # observado el 2026-12-06; se puede pasar otro tras un CD autorizado.
    [string]$ExpectedDigest = 'sha256:77e6a2f744e3ee87c0869b61d778a5197010a61c8a73034f0317939ea8069cf4',

    [string]$EvidenceDirectory = (Join-Path $PSScriptRoot '..\..\artifacts\h-two-replicas'),
    [int]$TimeoutMinutes = 15,

    [string]$AuthorizedBy = '',
    [switch]$BudgetApproved,
    [switch]$CompatibilityApproved,
    [switch]$TrafficVerified,
    [switch]$ExecuteChange
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Write-Section {
    param([string]$Title)
    Write-Host ""
    Write-Host "== $Title ==" -ForegroundColor Cyan
}

function Invoke-AzJson {
    param([Parameter(Mandatory)][string[]]$Arguments)

    $output = & az @Arguments --only-show-errors -o json 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "az $($Arguments -join ' ') falló (exit $LASTEXITCODE): $output"
    }
    if ([string]::IsNullOrWhiteSpace(($output -join ''))) {
        return $null
    }
    return (($output -join "`n") | ConvertFrom-Json)
}

function Get-AzValue {
    param([Parameter(Mandatory)][string[]]$Arguments)

    $output = & az @Arguments --only-show-errors -o tsv 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "az $($Arguments -join ' ') falló (exit $LASTEXITCODE): $output"
    }
    return (($output -join "`n").Trim())
}

function Resolve-ImageDigest {
    param([Parameter(Mandatory)][string]$Image)

    if ($Image -match '@(?<digest>sha256:[0-9a-f]{64})$') {
        return $Matches.digest
    }
    if ($Image -notmatch '^(?<registry>[^/]+)/(?<repository>.+):(?<tag>[^/:]+)$') {
        throw "No se pudo separar registro/repositorio/tag de la imagen '$Image'."
    }
    $registry = $Matches.registry
    $repository = $Matches.repository
    $tag = $Matches.tag
    if ($registry -notlike "$AcrName.*") {
        throw "La imagen no pertenece al ACR esperado '$AcrName': $registry"
    }
    return Get-AzValue @(
        'acr', 'repository', 'show',
        '--name', $AcrName,
        '--image', "$repository`:$tag",
        '--query', 'digest'
    )
}

function Get-FullState {
    $app = Invoke-AzJson @(
        'containerapp', 'show',
        '--name', $ContainerApp,
        '--resource-group', $ResourceGroup,
        '--query', '{name:name,location:location,provisioningState:properties.provisioningState,activeRevisionsMode:properties.configuration.activeRevisionsMode,latestRevision:properties.latestRevisionName,latestReadyRevision:properties.latestReadyRevisionName,image:properties.template.containers[0].image,cpu:properties.template.containers[0].resources.cpu,memory:properties.template.containers[0].resources.memory,minReplicas:properties.template.scale.minReplicas,maxReplicas:properties.template.scale.maxReplicas,fqdn:properties.configuration.ingress.fqdn,external:properties.configuration.ingress.external,targetPort:properties.configuration.ingress.targetPort,allowInsecure:properties.configuration.ingress.allowInsecure,transport:properties.configuration.ingress.transport,identityType:identity.type,principalId:identity.principalId,probes:properties.template.containers[0].probes}'
    )
    if ($null -eq $app) {
        throw 'No se obtuvo estado de la Container App.'
    }

    $replicas = @(Invoke-AzJson @(
        'containerapp', 'replica', 'list',
        '--name', $ContainerApp,
        '--resource-group', $ResourceGroup,
        '--query', '[].{name:name,runningState:properties.runningState,createdTime:properties.createdTime,containers:properties.containers[].{name:name,ready:ready,started:started,restartCount:restartCount}}'
    ))
    $revisions = @(Invoke-AzJson @(
        'containerapp', 'revision', 'list',
        '--name', $ContainerApp,
        '--resource-group', $ResourceGroup,
        '--query', '[].{name:name,active:properties.active,health:properties.healthState,provisioningState:properties.provisioningState,replicas:properties.replicas,trafficWeight:properties.trafficWeight,image:properties.template.containers[0].image,createdTime:properties.createdTime}'
    ))

    $latestRevision = $revisions | Where-Object { $_.name -eq $app.latestRevision } | Select-Object -First 1
    $redisEnabled = Get-AzValue @(
        'containerapp', 'show',
        '--name', $ContainerApp,
        '--resource-group', $ResourceGroup,
        '--query', "properties.template.containers[0].env[?name=='Redis__Enabled'].value | [0]"
    )

    return [pscustomobject]@{
        collectedAtUtc = (Get-Date).ToUniversalTime().ToString('o')
        subscriptionId = $SubscriptionId
        resourceGroup = $ResourceGroup
        containerApp = $app.name
        location = $app.location
        provisioningState = $app.provisioningState
        activeRevisionsMode = $app.activeRevisionsMode
        latestRevision = $app.latestRevision
        latestReadyRevision = $app.latestReadyRevision
        image = $app.image
        digest = Resolve-ImageDigest -Image $app.image
        cpu = $app.cpu
        memory = $app.memory
        minReplicas = $app.minReplicas
        maxReplicas = $app.maxReplicas
        replicaCount = $replicas.Count
        replicas = $replicas
        revisions = $revisions
        latestRevisionHealth = if ($null -eq $latestRevision) { $null } else { $latestRevision.health }
        latestRevisionProvisioningState = if ($null -eq $latestRevision) { $null } else { $latestRevision.provisioningState }
        latestRevisionTrafficWeight = if ($null -eq $latestRevision) { $null } else { $latestRevision.trafficWeight }
        fqdn = $app.fqdn
        external = $app.external
        targetPort = $app.targetPort
        allowInsecure = $app.allowInsecure
        transport = $app.transport
        identityType = $app.identityType
        principalId = $app.principalId
        probes = $app.probes
        redisEnabled = $redisEnabled
    }
}

function Test-Health {
    param([Parameter(Mandatory)][string]$Fqdn)

    $results = @{}
    foreach ($path in @('/health/live', '/health/ready')) {
        $uri = "https://$Fqdn$path"
        try {
            $response = Invoke-WebRequest -Uri $uri -Method Get -TimeoutSec 20 -UseBasicParsing
            $results[$path] = [int]$response.StatusCode
        }
        catch {
            $results[$path] = 0
        }
    }
    return $results
}

function Assert-HealthyReplicaSet {
    param(
        [Parameter(Mandatory)]$State,
        [Parameter(Mandatory)][int]$ExpectedReplicas
    )

    if ($State.provisioningState -ne 'Succeeded') {
        throw "provisioningState=$($State.provisioningState); se esperaba Succeeded."
    }
    if ($State.latestRevisionHealth -ne 'Healthy') {
        throw "latestRevisionHealth=$($State.latestRevisionHealth); se esperaba Healthy."
    }
    if ($State.replicaCount -ne $ExpectedReplicas) {
        throw "replicas=$($State.replicaCount); se esperaban $ExpectedReplicas."
    }
    $notReady = @($State.replicas | Where-Object {
        $_.runningState -ne 'Running' -or
        @($_.containers | Where-Object { -not $_.ready -or -not $_.started }).Count -gt 0
    })
    if ($notReady.Count -gt 0) {
        throw "Réplicas no saludables: $($notReady.name -join ', ')."
    }
    $health = Test-Health -Fqdn $State.fqdn
    if ($health['/health/live'] -ne 200 -or $health['/health/ready'] -ne 200) {
        throw "Health checks fallaron: live=$($health['/health/live']) ready=$($health['/health/ready'])."
    }
}

function Save-Evidence {
    param(
        [Parameter(Mandatory)]$Value,
        [Parameter(Mandatory)][string]$FileName
    )

    if (-not (Test-Path -LiteralPath $EvidenceDirectory)) {
        New-Item -ItemType Directory -Path $EvidenceDirectory -Force | Out-Null
    }
    $path = Join-Path $EvidenceDirectory $FileName
    $Value | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $path -Encoding UTF8
    Write-Host "Evidencia: $path"
    return $path
}

function Show-StateSummary {
    param([Parameter(Mandatory)]$State)
    $State | Select-Object `
        containerApp, location, provisioningState, activeRevisionsMode, latestRevision,
        latestRevisionHealth, image, digest, cpu, memory, minReplicas, maxReplicas,
        replicaCount, fqdn, external, targetPort, allowInsecure, identityType, redisEnabled |
        Format-List
}

function Assert-DigestAndIngress {
    param(
        [Parameter(Mandatory)]$Before,
        [Parameter(Mandatory)]$After
    )
    if ($After.digest -ne $Before.digest) {
        throw "El digest cambió durante el cambio de escalado: $($Before.digest) -> $($After.digest)."
    }
    foreach ($field in @('fqdn', 'external', 'targetPort', 'allowInsecure', 'transport')) {
        if ($After.$field -ne $Before.$field) {
            throw "El ingress cambió en '$field': $($Before.$field) -> $($After.$field)."
        }
    }
    if ($After.digest -ne $ExpectedDigest) {
        throw "El digest actual $($After.digest) no coincide con ExpectedDigest $ExpectedDigest."
    }
}

function Wait-ForReplicaState {
    param(
        [int]$ExpectedReplicas = 2,
        [int]$TimeoutMinutes = 15
    )
    $deadline = (Get-Date).AddMinutes($TimeoutMinutes)
    do {
        Start-Sleep -Seconds 10
        $state = Get-FullState
        try {
            Assert-HealthyReplicaSet -State $state -ExpectedReplicas $ExpectedReplicas
            return $state
        }
        catch {
            Write-Host "Esperando $ExpectedReplicas réplicas saludables: $($_.Exception.Message)"
        }
    } while ((Get-Date) -lt $deadline)
    throw "Timeout de $TimeoutMinutes minutos esperando $ExpectedReplicas réplicas saludables."
}

function Get-BudgetSnapshot {
    try {
        return Invoke-AzJson @('consumption', 'budget', 'show', '--budget-name', 'unihome-dev-budget')
    }
    catch {
        Write-Warning "No se pudo leer el presupuesto (puede requerir permisos de facturación): $($_.Exception.Message)"
        return $null
    }
}

Write-Section 'Precondiciones locales'
if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
    throw 'Azure CLI no está instalado.'
}
$account = Invoke-AzJson @('account', 'show', '--query', '{id:id,name:name,tenantId:tenantId,user:user.name}')
if ($account.id -ne $SubscriptionId) {
    throw "Suscripción activa $($account.id); se esperaba $SubscriptionId. Ejecute 'az account set --subscription $SubscriptionId'."
}
Write-Host "Suscripción: $($account.name) ($($account.id))"
Write-Host "Usuario: $($account.user)"

Write-Section 'Paso 1-3: estado inicial, digest, revisión y escalado'
$before = Get-FullState
Show-StateSummary -State $before
$beforePath = Save-Evidence -Value $before -FileName 'pre-change-state.json'
if ($before.digest -ne $ExpectedDigest) {
    throw "El digest productivo $($before.digest) no coincide con ExpectedDigest $ExpectedDigest. No continúe sin revisar el despliegue."
}
if ($before.provisioningState -ne 'Succeeded' -or $before.latestRevisionHealth -ne 'Healthy') {
    throw 'La Container App no está en estado saludable; no se inicia el cambio.'
}
if ($before.activeRevisionsMode -ne 'Single') {
    throw "activeRevisionsMode=$($before.activeRevisionsMode); el runbook exige Single."
}
if ($before.external -ne $true -or $before.targetPort -ne 8080 -or $before.allowInsecure -ne $false) {
    throw "Ingress inesperado: external=$($before.external), targetPort=$($before.targetPort), allowInsecure=$($before.allowInsecure)."
}
$healthBefore = Test-Health -Fqdn $before.fqdn
if ($healthBefore['/health/live'] -ne 200 -or $healthBefore['/health/ready'] -ne 200) {
    throw "Health checks iniciales fallaron: live=$($healthBefore['/health/live']) ready=$($healthBefore['/health/ready'])."
}
if ($before.redisEnabled -ne 'true') {
    throw "Redis__Enabled=$($before.redisEnabled); sin Redis compartido no se habilita la segunda réplica."
}
Write-Host "Escalado actual: $($before.minReplicas)/$($before.maxReplicas); réplicas activas: $($before.replicaCount)."
Write-Host "Digest estable: $($before.digest); revisión: $($before.latestRevision)."

Write-Section 'Paso 4: presupuesto y autorización'
$budget = Get-BudgetSnapshot
if ($null -ne $budget) {
    $notificationNames = if ($null -eq $budget.notifications) { '' } else {
        (@($budget.notifications.PSObject.Properties.Name) -join ', ')
    }
    Write-Host "Presupuesto: $($budget.name), importe $($budget.amount) $($budget.timeGrain); notificaciones: $notificationNames."
    Write-Warning 'El presupuesto actual de $5/mes puede ser insuficiente para 2 réplicas. La estimación de la sesión B es $10-$34/mes adicionales según uso; requiere aprobación humana.'
}

Write-Section 'Paso 5: compatibilidad distribuida'
$compatibility = [ordered]@{
    jwt = 'misma clave Jwt__SigningKey en la revisión (no se imprime)'
    refreshSessions = 'MongoDB compartido; revocación por familia en Mongo/Redis'
    sessionDenylist = 'Redis compartido + MongoDB autoritativo; un fallo de Redis no invalida la revocación durable'
    rateLimiting = 'Redis compartido obligatorio en Production; fallo de Redis = fail-closed, sin contadores locales'
    outputCache = 'Redis compartido (Redis__Enabled=true)'
    push = 'cola en memoria por réplica; no hay duplicados, pero un reinicio puede perder avisos encolados'
    autoDecision = 'worker en cada réplica; DecideExpedienteService aplica CAS por UpdatedAt'
    ocr = 'Tesseract local por réplica; archivos temporales por solicitud'
    migrations = 'migrador separado; no se ejecutan en el arranque de la API'
    mongo = 'conexiones se duplican; verificar límite del clúster Atlas'
    readiness = 'probes /health/live y /health/ready por réplica'
}
$compatibility | Format-List
Write-Host 'Esta comprobación es de infraestructura; no sustituye las pruebas de carga y concurrencia autorizadas.'

if ($Mode -eq 'Check') {
    Write-Section 'Resultado Check'
    Write-Host 'SOLO LECTURA: no se modificó Azure. Estado registrado en ' -NoNewline
    Write-Host $beforePath
    exit 0
}

if ($Mode -eq 'Verify') {
    Write-Section 'Resultado Verify'
    if ($before.minReplicas -ne 2 -or $before.maxReplicas -ne 2) {
        throw "El escalado actual es $($before.minReplicas)/$($before.maxReplicas); se esperaba 2/2."
    }
    Assert-HealthyReplicaSet -State $before -ExpectedReplicas 2
    Assert-DigestAndIngress -Before $before -After $before
    Write-Host 'PASS: 2/2 réplicas saludables, digest e ingress sin cambios.'
    if (-not $TrafficVerified) {
        Write-Warning 'PENDIENTE: confirmar manualmente que ambas réplicas atendieron tráfico (ver KQL del informe) y que las sesiones/revocación siguen funcionando.'
    }
    exit 0
}

if ($Mode -eq 'Rollback') {
    if (-not $ExecuteChange) {
        throw 'Rollback requiere -ExecuteChange.'
    }
    Write-Section 'Rollback de escalado'
    $previous = Get-Content -LiteralPath $beforePath -Raw | ConvertFrom-Json
    Write-Host "Restaurando escalado $($previous.minReplicas)/$($previous.maxReplicas) (no se tocan datos ni imagen)."
    $suffix = 'rb-h2-' + (Get-Date).ToUniversalTime().ToString('yyyyMMddHHmmss')
    Invoke-AzJson @(
        'containerapp', 'update',
        '--name', $ContainerApp,
        '--resource-group', $ResourceGroup,
        '--min-replicas', "$($previous.minReplicas)",
        '--max-replicas', "$($previous.maxReplicas)",
        '--revision-suffix', $suffix
    ) | Out-Null
    $afterRollback = Wait-ForReplicaState -ExpectedReplicas ([int]$previous.replicaCount) -TimeoutMinutes $TimeoutMinutes
    Assert-DigestAndIngress -Before $before -After $afterRollback
    Save-Evidence -Value $afterRollback -FileName 'post-rollback-state.json' | Out-Null
    Write-Host 'Rollback de escalado completado y verificado; el digest y el ingress no cambiaron.'
    exit 0
}

# Mode Apply
if (-not $ExecuteChange) {
    throw 'Apply requiere -ExecuteChange. Sin ese switch el runbook no modifica Azure.'
}
if (-not $BudgetApproved) {
    throw 'Apply requiere -BudgetApproved tras revisar la estimación y ampliar el presupuesto si aplica.'
}
if (-not $CompatibilityApproved) {
    throw 'Apply requiere -CompatibilityApproved tras revisar los riesgos distribuidos.'
}
if ([string]::IsNullOrWhiteSpace($AuthorizedBy)) {
    throw 'Apply requiere -AuthorizedBy con el nombre del responsable que autoriza el cambio.'
}

Write-Section 'Paso 6-14: cambio autorizado a 2 réplicas'
if ($before.minReplicas -eq 2 -and $before.maxReplicas -eq 2 -and $before.replicaCount -eq 2) {
    Write-Host 'La Container App ya está en 2/2 con 2 réplicas. No se crea una revisión nueva.'
    exit 0
}
$secretNames = @(Invoke-AzJson @(
    'containerapp', 'secret', 'list',
    '--name', $ContainerApp,
    '--resource-group', $ResourceGroup,
    '--query', '[].name'
))
$envNames = @(Invoke-AzJson @(
    'containerapp', 'show',
    '--name', $ContainerApp,
    '--resource-group', $ResourceGroup,
    '--query', 'properties.template.containers[0].env[].name'
))
if ($secretNames -notcontains 'data-protection-key-encryption-key') {
    throw 'Falta el secreto data-protection-key-encryption-key; no se habilita 2/2 sin Data Protection.'
}
if ($envNames -notcontains 'DataProtection__KeyEncryptionKey') {
    throw 'Falta la variable DataProtection__KeyEncryptionKey; no se habilita 2/2 sin Data Protection.'
}
$suffix = 'h2-' + (Get-Date).ToUniversalTime().ToString('yyyyMMddHHmmss')
Write-Host "Autorizado por: $AuthorizedBy"
Write-Host "Aplicando minReplicas=2, maxReplicas=2, revisionSuffix=$suffix"
Invoke-AzJson @(
    'containerapp', 'update',
    '--name', $ContainerApp,
    '--resource-group', $ResourceGroup,
    '--min-replicas', '2',
    '--max-replicas', '2',
    '--revision-suffix', $suffix
) | Out-Null

$after = Wait-ForReplicaState -ExpectedReplicas 2 -TimeoutMinutes $TimeoutMinutes
Assert-DigestAndIngress -Before $before -After $after
if ($after.latestRevisionTrafficWeight -ne 100) {
    throw "El tráfico de la revisión más reciente es $($after.latestRevisionTrafficWeight); se esperaba 100."
}
Save-Evidence -Value $after -FileName 'post-change-state.json' | Out-Null

Write-Section 'Paso 8-13: comprobaciones finales'
Assert-HealthyReplicaSet -State $after -ExpectedReplicas 2
Write-Host 'PASS: 2/2 réplicas Running y ready; /health/live y /health/ready en 200.'
Write-Host "URL sin cambios: https://$($after.fqdn)"
Write-Host "Digest sin cambios: $($after.digest)"
Write-Host "Revisión nueva: $($after.latestRevision)"
Write-Host 'Tráfico: 100% a la revisión más reciente (Single).'

Write-Host ''
Write-Host 'Comprobaciones humanas pendientes (no automatizadas para no tocar datos reales):'
Write-Host '1. Iniciar sesión con una cuenta sintética y refrescar dos veces; ambas deben funcionar.'
Write-Host '2. Ejecutar logout y confirmar que el access token revocado deja de servir en la otra réplica.'
Write-Host '3. Consultar en Log Analytics qué réplicas atendieron solicitudes (KQL en docs/cierre-final-sesion-b.md).'
Write-Host '4. Revisar 5xx, latencia, CPU/memoria y reinicios durante 15 minutos.'
Write-Host '5. Ejecutar -Mode Verify después del siguiente CD para confirmar que no volvió a 1/1.'
if (-not $TrafficVerified) {
    Write-Warning 'No se declaró -TrafficVerified: el cambio de escalado está aplicado, pero la verificación de tráfico/sesiones queda PENDIENTE.'
}
Write-Host 'Cambio local completado. No se modificaron datos, secretos, RBAC ni la imagen.'
