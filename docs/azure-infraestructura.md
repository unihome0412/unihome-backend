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
| Container Registry | `acrunihomedev` | `Microsoft.ContainerRegistry/registries` | SKU `Basic`, `adminUserEnabled: true` (ver nota de seguridad abajo). |
| Entorno de Container Apps | `cae-unihome-dev` | `Microsoft.App/managedEnvironments` | Perfil de carga `Consumption`, IP estática `20.81.111.105`, dominio por defecto `agreeablesky-4cd63e24.eastus.azurecontainerapps.io`. |
| Container App | `unihome-api` | `Microsoft.App/containerApps` | Identidad administrada asignada por el sistema; única réplica en este momento. |

No hay ningún otro recurso en el grupo (confirmado con `az resource list
--resource-group rg-unihome-dev`): ni Application Insights, ni un Application
Gateway/Front Door independiente, ni una cuenta de CDN de Azure.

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

`template.scale.minReplicas: 1` y `maxReplicas: 1` — **una sola réplica**,
sin autoescalado configurado (`rules: null`). Esto significa que, hoy, el
"balanceo" del ingress no reparte carga entre instancias: solo termina TLS,
aplica el enrutamiento y reenvía a la única réplica activa. Subir
`maxReplicas` por encima de 1 sin antes revisar que el estado de sesión/caché
(JWT denylist y output cache del Bloque 2) ya vive en Redis compartido — y no
en memoria del proceso — es la única condición real para que escalar
horizontalmente sea seguro; con el diseño actual (Redis para denylist y
output cache, Mongo para todo lo demás) ya lo es, pero no se ha probado con
`maxReplicas > 1` en este entorno todavía.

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

## Observabilidad hoy (antes de este bloque)

- **Logs de la app:** van del Container App al entorno
  (`appLogsConfiguration.destination: log-analytics`) y de ahí a
  `log-unihome-dev`. No hay métricas ni trazas distribuidas: no hay
  Application Insights configurado (`appInsightsConfiguration: null` en
  `az containerapp env show`).
- **Salud:** las sondas `liveness`/`readiness` del Container App llaman a
  `/health/live` y `/health/ready` cada 10 s (ver `HealthResponseWriter`, que
  desde el Bloque 2 también incluye la versión desplegada).

La adición de OpenTelemetry con exportador a Azure Monitor (este mismo
bloque) añade trazas/métricas **solo si se configura una cadena de conexión
de Application Insights**; sin ella, queda desactivado por diseño — ningún
recurso de Application Insights se crea todavía (ver sección siguiente y
`Memoria.md`/el PR de este bloque para la aprobación pendiente).

## Hallazgos de seguridad notados al escribir el Bicep (no corregidos aquí, documentados para el Bloque 4/5)

- **ACR con `adminUserEnabled: true`.** El Container App real ya no usa esa
  credencial para el pull (usa su identidad administrada con el rol
  `AcrPull`, verificado con `az role assignment list`), así que el usuario
  admin del registro parece un acceso de más sin uso activo — candidato a
  desactivar, pero es una decisión de producto/operación, no algo que este
  Bicep deba cambiar unilateralmente al describir el estado actual.
- **Secreto `acrunihomedevazurecrio-acrunihomedev`** en el Container App: no
  tiene ninguna variable de entorno que lo referencie (`secretRef`) hoy.
  Probablemente es un remanente de antes de migrar a identidad administrada
  para el pull. Candidato a limpieza (`az containerapp secret remove`), no a
  recrear.
