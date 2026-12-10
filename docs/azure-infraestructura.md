# Infraestructura en Azure (Bloque 3 de la auditoría)

Descripción de los recursos reales de `rg-unihome-dev` (East US), leída con
`az resource list` y `az <servicio> show` el 2026-11-27, y de cómo el código
de la API los usa. El Bicep que los describe como código vive en
[`infra/main.bicep`](../infra/main.bicep); este documento es la lectura
humana, con los hechos que `az` devolvió y las decisiones detrás.

## Inventario real

| Recurso | Nombre | Tipo | Notas |
|---|---|---|---|
| Log Analytics | `log-unihome-dev` | `Microsoft.OperationalInsights/workspaces` | SKU `PerGB2018`, retención 30 días. |
| Container Registry | `acrunihomedev` | `Microsoft.ContainerRegistry/registries` | SKU `Basic`, `adminUserEnabled: false` (corregido, ver nota de seguridad abajo). |
| Entorno de Container Apps | `cae-unihome-dev` | `Microsoft.App/managedEnvironments` | Perfil de carga `Consumption`, IP estática `20.81.111.105`, dominio por defecto `agreeablesky-4cd63e24.eastus.azurecontainerapps.io`. |
| Container App | `unihome-api` | `Microsoft.App/containerApps` | Identidad administrada asignada por el sistema; única réplica en este momento. |
| Application Insights | `appi-unihome-dev` | `Microsoft.Insights/components` | Workspace-based sobre `log-unihome-dev`, `kind: web`, East US. Creado el 2026-11-30 (Bloque 4) con `az monitor app-insights component create`, no con el Bicep completo (ver más abajo). |

No hay ningún otro recurso en el grupo que no esté en esta tabla (confirmado
con `az resource list --resource-group rg-unihome-dev` el 2026-11-27, y
reconfirmado tras agregar Application Insights el 2026-11-30): ni un
Application Gateway/Front Door independiente, ni una cuenta de CDN de Azure.

## Estado vigente del despliegue (2026-12-04)

El inventario anterior describe el grupo; este bloque fija la revisión
productiva y evita confundir el HEAD documental de `main` con la imagen
desplegada.

| Dato | Valor |
|---|---|
| Commit desplegado | `f3940d7d0ea8fe5370e1089ef205df3f8037c25f` |
| Revisión | `unihome-api--sha-47404272389-1` |
| Estado | `Healthy`; `/health/live` y `/health/ready` en 200 |
| Réplicas | 1 (`min=1`, `max=1`), `activeRevisionsMode=Single` |
| CPU / memoria | 0.25 vCPU / 0.5 GiB, perfil Consumption |
| Versión reportada | 1.11.0 (`X-UniHome-Version`) |
| Imagen | `acrunihomedev.azurecr.io/unihome-api@sha256:5fcdc8ce...` |
| Digest de configuración OCI | `sha256:80d275f0ed1d9b092ff141cc46ff392c545eb6194e9f89aa4d77e64eca413c13` |
| Digest de manifiesto OCI | `sha256:5594f6690956af6540af8351f6263f2b28de35f578e6abed1d3de962b64a0a64` |
| IaC | Bicep; Terraform no implementado |
| Observabilidad | Application Insights + OpenTelemetry + Log Analytics |
| Alertas | Sin `metricAlerts`/`actionGroups` acreditados |
| Redundancia | No implementada; una réplica, sin zona redundante |

**Trivy de la imagen desplegada:** 0 CRITICAL, 0 HIGH, 84 MEDIUM, 12 LOW.
**SBOM:** CycloneDX 1.7, 223 componentes. **Antecedente histórico:** las 5
HIGH de `aspnet:10.0.14` (4 CVE únicas) están corregidas y desplegadas; no
son el estado vigente. No se realizó otro despliegue al escribir esta
sección.

## Balanceador de carga: el ingress de Container Apps

UniHome no tiene un Application Gateway ni un Front Door propio. El punto de
entrada HTTP(S) es el **ingress administrado de Azure Container Apps**, que
actúa como balanceador L7 ante las réplicas de la Container App:

- `external: true`, `targetPort: 8080`, `transport: Auto` (negocia HTTP/1.1 o
  HTTP/2 según el cliente).
- `allowInsecure: false`: el ingress rechaza HTTP en claro y solo acepta
  HTTPS; la terminación TLS ocurre en el ingress, con el certificado
  administrado de Azure para el dominio
  `*.agreeablesky-4cd63e24.eastus.azurecontainerapps.io` (no hay dominio
  personalizado configurado — `customDomains: null`).
- `traffic: [{ latestRevision: true, weight: 100 }]` con
  `activeRevisionsMode: Single`: el 100 % del tráfico va siempre a la última
  revisión lista; no hay despliegues *blue/green* ni *canary* todavía.
- IP estática de entrada: `20.81.111.105` (del entorno, compartida por todas
  las apps que viva en él). Las IPs de **salida** son el pool compartido de
  Azure Container Apps (decenas de IPs, visibles con `az containerapp show
  --query properties.outboundIpAddresses`); esto importa para cualquier
  *allowlist* del lado de Mongo Atlas/Upstash/Cloudinary/SMTP que dependa de
  IP de origen — hoy ninguno de esos servicios restringe por IP.

## Réplicas

`template.scale.minReplicas: 2` y `maxReplicas: 2` — **dos réplicas fijas**
desde el 2026-12-08, sin autoescalado configurado (`rules: null`). El cambio
se hizo desde el portal de Azure (`unihome-api` → Escala) y creó la revisión
`unihome-api--0000006`, con las 2 réplicas en ejecución, listas y sin
reinicios; `infra/main.bicep` declara los mismos valores. El ingress reparte
las peticiones entre las dos instancias. Es seguro porque el estado
compartido no vive en memoria del proceso: Redis para denylist de JWT, output
cache y rate limiting; Mongo para todo lo demás, incluido el key ring de Data
Protection (PR #103). El reparto real de tráfico todavía no se ha medido
(consulta preparada en `infra/runbooks/dos-replicas.kql`).

`activeRevisionsMode: Single` + `maxInactiveRevisions: 100`: solo una
revisión recibe tráfico a la vez, pero Azure conserva hasta 100 revisiones
inactivas (historial de despliegues, útil para rollback por sufijo de
revisión — ver `.claude/skills/despliegue-azure/SKILL.md`).

## TLS y HSTS

- **TLS de borde:** lo termina el ingress de Container Apps (`allowInsecure:
  false`), con el certificado administrado del dominio
  `*.azurecontainerapps.io`.
- **HSTS de aplicación:** `StrictTransportSecurityMiddleware`
  (`src/UniHome.Api/Security/StrictTransportSecurityMiddleware.cs`) emite
  `Strict-Transport-Security: max-age=31536000; includeSubDomains` (365 días,
  subdominios incluidos, sin `preload`) en toda respuesta fuera de
  Development, tanto si la petición llegó por HTTPS directo como si el
  ingress la reenvió con `X-Forwarded-Proto: https` — el salto interno entre
  el ingress y el proceso de la API es HTTP simple dentro de la red de Azure,
  por lo que el middleware necesita confiar en esa cabecera reenviada
  (`Proxy__KnownProxies`/`Proxy__KnownNetworks`, ya configurados en el
  Container App real) para no omitir HSTS en el caso normal.
- `ASPNETCORE_ENVIRONMENT=Production` en el Container App real confirma que
  este middleware está activo en producción (se omite solo en Development).

## CDN de imágenes: Cloudinary con proxy autenticado

No hay una cuenta de Azure CDN ni Front Door delante de las fotos. El CDN de
imágenes es **Cloudinary** (plan Free, DEC-04), con una particularidad
deliberada: **nunca se entrega la URL de Cloudinary al cliente.**

1. Las fotos se suben a Cloudinary con `type=authenticated` (una URL sin
   firma no entrega el archivo) y `fl_strip_profile` (elimina EXIF/GPS antes
   de guardar).
2. MongoDB solo guarda el `public_id` opaco de Cloudinary
   (`unidades.fotos[].storageKey`); nunca el binario ni una URL permanente.
3. El cliente (app Android) nunca ve una URL de Cloudinary: ve
   `GET /api/v1/fotos/{photoRef}` — un proxy propio de la API
   (`UnitPhotosController.Read`) con una referencia opaca
   (`PhotoReference`, base64url del `storageKey`, nunca el `public_id` en
   claro).
4. El proxy decodifica la referencia, localiza la unidad, comprueba
   visibilidad/ownership (pública y disponible, o el propietario con sesión)
   y **recién entonces** genera una URL firmada de Cloudinary en el servidor
   y descarga el binario para reenviarlo. Las credenciales de Cloudinary y la
   URL firmada nunca salen del backend.
5. `Cache-Control`: `public, max-age=300` para unidades aprobadas y
   disponibles (cacheable por CDNs/proxies intermedios igual que cualquier
   recurso público), `private, no-store` para borradores o unidades no
   públicas.

Ver [`docs/dec-04-cloudinary.md`](dec-04-cloudinary.md) para la decisión
completa y los límites del plan Free.

## Observabilidad

- **Logs de la app:** van del Container App al entorno
  (`appLogsConfiguration.destination: log-analytics`) y de ahí a
  `log-unihome-dev`.
- **Salud:** las sondas `liveness`/`readiness` del Container App llaman a
  `/health/live` y `/health/ready` cada 10 s (ver `HealthResponseWriter`, que
  desde el Bloque 2 también incluye la versión desplegada).
- **Métricas y trazas (Bloque 4, 2026-11-30):** `appi-unihome-dev`
  (`Microsoft.Insights/components`, workspace-based sobre `log-unihome-dev`,
  East US) es el primer y único recurso de Application Insights del grupo.
  Se creó con `az monitor app-insights component create --workspace
  <id de log-unihome-dev>`, **no** aplicando `infra/main.bicep` completo con
  `az deployment group create` — decisión explícita para no re-evaluar en la
  misma operación el ACR y la Container App, ya corregidos fuera de banda en
  el Bloque 3 (ver incidentes en `Memoria.md`). El Bicep se actualizó solo
  como documentación del estado real (recurso `appInsights` nuevo en
  `infra/main.bicep`), sin aplicarse contra Azure.

  La cadena de conexión se guardó como secreto de la Container App
  (`appinsights-connection-string`, `az containerapp secret set`) en una
  operación separada de solo-secreto: guardar un secreto no reinicia la
  Container App ni crea una revisión nueva por sí solo (confirmado leyendo
  `latestRevisionName` antes/después — sin cambio; Azure además lo advierte
  explícitamente: *"must be restarted in order for secret changes to take
  effect"*). La variable de entorno que lo referencia
  (`Observability__ApplicationInsightsConnectionString`, vía `secretRef`) se
  agrega en la misma `az containerapp update` que despliega la imagen nueva,
  para que ambos cambios lleguen en una sola revisión. OpenTelemetry con
  exportador a Azure Monitor (código del Bloque 3,
  `src/UniHome.Api/Program.cs`) se activa automáticamente en cuanto esa
  variable está presente — `ObservabilityOptions.IsEnabled` depende solo de
  que la cadena de conexión no esté vacía.

## Hallazgos de seguridad notados al escribir el Bicep

- **ACR con `adminUserEnabled: true` (corregido, aplicado contra el recurso real el 2026-11-28).**
  Verificado en modo lectura antes de tocar nada: el Container App real ya
  no usaba esa credencial para el *pull* (`registries[0]` tiene
  `identity: 'system'` con `username`/`password` vacíos — confirmado con
  `az containerapp show`), el secreto `acrunihomedevazurecrio-acrunihomedev`
  del Container App no tiene ninguna variable de entorno que lo referencie
  (`envName: ''`), y los workflows de CI/CD (`ci.yml`,
  `azure-oidc-preflight.yml`) autentican contra el ACR por OIDC + ARM
  (`az acr login` sin `--username`/`--password`, sin ningún secreto
  `ACR_USERNAME`/`ACR_PASSWORD`). Con eso confirmado y con aprobación
  explícita del usuario, se ejecutó `az acr update --name acrunihomedev
  --resource-group rg-unihome-dev --admin-enabled false` contra el recurso
  real; `infra/main.bicep` ya declaraba `adminUserEnabled: false`, así que
  el Bicep y la realidad vuelven a coincidir. Verificado después: la
  Container App sigue `Running`/`Succeeded`, `GET /health/live` responde
  `200`, `az acr login` sigue autenticando por AAD/ARM (sin el usuario
  admin) y un `docker pull`/`docker push` reales contra ese ACR funcionan.
  **Incidente durante la verificación, corregido en el momento:** al
  limpiar una etiqueta temporal de prueba (`verificacion-admin-deshabilitado-temporal`)
  con `az acr repository delete`, ese comando borra el *manifest* completo
  — y por lo tanto **todas** las etiquetas que apuntan a él, no solo la
  indicada. Como la etiqueta de prueba compartía manifest con la imagen de
  producción (`acrunihomedev.azurecr.io/unihome-api:6af478e9f2b5d7857db35f41d994221637c1823d`, el
  mismo contenido retiquetado para la prueba), el comando borró también la
  etiqueta de producción del registro. Se detectó de inmediato con `az acr
  repository show-tags` y se restauró con `docker push` de la misma imagen
  (todavía en caché local tras el `docker pull` anterior) bajo el tag
  original; el digest restaurado (`sha256:ef756ee0...`) es idéntico al
  original, confirmado antes y después. La Container App no se vio
  afectada (la réplica activa ya tenía la imagen cargada), pero una
  revisión nueva o un reinicio durante esa ventana sí habría fallado al
  hacer *pull*. Lección para la próxima limpieza de tags de prueba: usar
  una imagen dummy sin relación con el contenido de producción, nunca un
  retag de la imagen real.
- **Secreto `acrunihomedevazurecrio-acrunihomedev`** en el Container App: no
  tiene ninguna variable de entorno que lo referencie (`secretRef`) hoy.
  Probablemente es un remanente de antes de migrar a identidad administrada
  para el pull. Candidato a limpieza (`az containerapp secret remove`), no a
  recrear.
- **ACR con `publicNetworkAccess: 'Enabled'` (no corregido aquí, documentado para el Bloque 4/5).**
  El registro es SKU `Basic`, que no soporta reglas de red ni *private
  endpoints* — restringir acceso público requeriría primero subir a
  `Premium` (costo recurrente mayor). Mitigación parcial ya real: el *pull*
  productivo va por identidad administrada (`AcrPull`), no por el usuario
  admin ni por un cliente externo con la IP del registro expuesta (y, tras
  el punto anterior, el usuario admin del registro queda además
  desactivado). Decisión de costo/producto para el Bloque 4/5, no algo que
  este Bicep deba cambiar unilateralmente.

SonarCloud marca ambos puntos como vulnerabilidad en `infra/main.bicep`
(`azureresourcemanager:S6379` para `adminUserEnabled`,
`azureresourcemanager:S6329` para `publicNetworkAccess`). El primero ya no
necesita excepción: se corrigió de verdad. El segundo sigue excluido para
ese archivo en `.github/workflows/ci.yml`
(`sonar.issue.ignore.multicriteria`) con un comentario que apunta a esta
sección — es una excepción documentada, no una supresión silenciosa.
