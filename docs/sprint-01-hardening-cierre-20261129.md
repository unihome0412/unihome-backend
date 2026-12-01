# Cierre técnico Sprint 1 — tolerancia a fallos y auditoría Azure

**Fecha:** 2026-11-29  
**Rama:** `fix/sprint-01-hardening`  
**PR:** #78  
**SHA certificado por el CI previo:** `99549ff8d82615ea744d1c6c40af8524244fd4f9`  
**Alcance:** backend exclusivamente. Esta ventana no realizó cambios en el repositorio móvil, PR #59, Sprint 2, Atlas, Redis, Azure ni CI/CD.

> **Nota 2026-11-30:** la auditoría de infraestructura eliminó el secreto
> huérfano `acrunihomedevazurecrio-acrunihomedev`; el estado actual tiene 14
> secretos, no 15. El resto de este documento es evidencia histórica del
> 2026-11-29.

> Este documento separa tres estados que no son equivalentes: **merge técnico**,
> **despliegue** y **operación en producción**. Un resultado PASS local o de CI
> no demuestra por sí mismo que la versión esté desplegada.

## 1. Tolerancia a fallos — matriz

| Requisito | Implementación comprobada | Prueba / evidencia | Resultado | Riesgo residual |
|---|---|---|---|---|
| MongoDB no disponible no autoriza accesos | `SessionAccessValidator` propaga `StorageUnavailableException`; `GlobalExceptionHandler` responde 503 | `SessionFallbackEndpointTests.RedisYMongoNoDisponibles_Devuelve503SinDetallesInternos`; job manual 46228361611 | **PASS simulado** | No se detuvo Atlas real. La prueba usa `ToggleableRefreshSessionRepository`. |
| MongoDB no disponible no permite refresh | `RefreshSessionService` propaga la excepción de storage y el controlador responde 503 | `RefreshEndpointTests` + caminos de error; `StorageUnavailableException` mapeada a 503 | **PASS por código/pruebas** | Falta prueba HTTP con Mongo real detenido; **NO EJECUTADO**. |
| Redis no disponible no deniega ni autoriza por sí solo | `SessionAccessValidator` consulta Redis y, ante `Unavailable`, valida sesión y cuenta en MongoDB | `SessionFallbackEndpointTests.RedisNoDisponible_SesionActiva_PermiteValidandoMongo`; `RedisNoDisponible_SesionRevocada_Deniega`; `RedisNoDisponible_SesionInexistente_Deniega` | **PASS simulado** | No se detuvo Upstash real; la denylist controlable sustituye HTTP. **NO EJECUTADO real**. |
| Pérdida total de Redis no revive sesiones | MongoDB es autoritativo; una clave ausente no se interpreta como sesión válida | `RedisPierdeTodasLasClaves_TrasLogout_DeniegaPorMongo`; `RedisPierdeTodasLasClaves_TrasReusoRefresh_InvalidaFamiliaPorMongo` | **PASS simulado** | Falta pérdida real de claves Upstash; **NO EJECUTADO**. |
| Redis restablecido no revive sesiones | La validación sigue consultando Mongo; la denylist solo acelera la denegación | `RedisRecuperado_MantieneSesionActivaYNoReactivaRevocadas` | **PASS simulado** | No se ejecutó una ventana real de caída/recuperación de Upstash. |
| Logout revoca access y refresh | Logout revoca en MongoDB y denylistea el `sid`; el access token deja de servir aunque Redis falle | `LogoutEndpointTests.Logout_RevocaDeInmediatoElAccessTokenParaOtrasRutas`; `SessionFallbackEndpointTests.LogoutConRedisCaido_AccessTokenSigueBloqueadoPorMongo`; Mongo real del job manual: `MongoIdentityPersistenceTests` | **PASS** (simulado y Mongo efímero) | No se probó contra la cuenta/instancia productiva. |
| Refresh concurrente con reuso | Rotación CAS; el perdedor revoca la familia y denylistea el `sid` | `RefreshEndpointTests.Refresh_Concurrente_ConElMismoToken_SoloUnaSolicitudDebeGanar`; `Refresh_ConTokenReutilizado...`; `RotacionConcurrenteConRedisCaido_NoAbreVentanaDeAcceso`; Mongo real del job manual | **PASS** | La prueba real de Mongo efímero es del SHA previo; después de las correcciones locales falta nueva ejecución CI. |
| Reinicio lógico del servicio | La revocación durable está en MongoDB; Redis no es fuente de verdad | `ApiReiniciadaTrasRevocacionSinRedis_AccessTokenSigueDenegado`; `DosInstanciasConDenylistsDistintas_DenieganSesionRevocada` | **PASS simulado** | No se reinició un proceso real con Mongo/Redis reales. **NO EJECUTADO real**. |
| Expiración de sesión | Sesión expirada se rechaza en access y refresh | `SesionVencidaConAccessTokenVigente_Deniega`; `Refresh_ConSesionVencida_DebeResponder401` | **PASS** | Sin cambio de contrato. |
| Eliminación de cuenta | Estado `Deleted` se actualiza antes de revocar todas las sesiones; el estado durable también bloquea access | `DeleteAccountServiceTests.Delete_ConContrasenaCorrectaYConfirmacion_EliminaYRevocaSesiones`; `DeleteAccountEndpointTests`; `RedisNoDisponible_CuentaNoActiva_DeniegaPorEstadoDurable` | **PASS** | Si la revocación falla después del borrado, la cuenta ya no puede reactivarse; el estado `Deleted` sigue denegando. |
| Suspensión y reactivación | Suspender actualiza estado, revoca sesiones y denylistea. Reactivar limpia sesiones residuales antes de escribir `Active` | Nuevas pruebas `SetStatusAsync_ReactivarConSesionResidual_RevocaAntesDeActivar` y `SetStatusAsync_ReactivarSiFallaLaRevocacion_MantieneCuentaSuspendida` | **PASS** | Si la revocación de una suspensión falla, la cuenta queda suspendida; la reactivación limpia lo residual. |
| Recuperación de contraseña | Revoca sesiones antes y después del CAS de contraseña | Nueva prueba `Confirm_SesionCreadaDuranteElReseteo_TambienQuedaRevocada`; pruebas existentes de fallo de revocación/cambio | **PASS** | Si la segunda revocación falla, la contraseña ya cambió y la API devuelve error; la ventana residual es mínima, pero debe registrarse. |

### Conclusión de tolerancia

- Los caminos de fallo están **diseñados fail-closed** y cubiertos por pruebas con dobles controlables.
- **No se ejecutaron caídas reales de MongoDB Atlas ni de Upstash Redis**, ni un reinicio real de proceso. Esas filas quedan **NO EJECUTADAS** como prueba de infraestructura, no como PASS.
- El job manual de CI sí ejecutó MongoDB 8.0.34 efímero real y 11 pruebas de persistencia: **11/11 PASS**. No sustituye una prueba de indisponibilidad de Atlas.

## 2. Auditoría operativa Azure (solo lectura)

| Elemento | Evidencia observada |
|---|---|
| Suscripción | `Azure subscription 1` (`6d553636-41d1-4c29-bbb3-418894b0b659`) |
| Resource group | `rg-unihome-dev` (East US) |
| Container App | `unihome-api`, `Production`, `Running`, `provisioningState: Succeeded` |
| Revisión activa | `unihome-api--sprint08-20261125`, `Healthy`, `RunningAtMaxScale`, tráfico 100 % |
| Imagen desplegada | `acrunihomedev.azurecr.io/unihome-api:6af478e9f2b5d7857db35f41d994221637c1823d` |
| Commit desplegado | `6af478e9...` (merge Sprint 8, 2026-11-25) |
| Relación con PR #78 | El SHA `99549ff...` está **17 commits adelante**. El backend desplegado no incluye la revocación durable ni la denylist de sesión del PR. |
| Prueba de deriva | `/health/degraded` responde **404** en el despliegue actual; `/health/ready` incluye `redis` y `storage`. El PR mueve Redis a `degraded` y readiness queda solo con `storage`. |
| Modo de revisiones | `Single` |
| Réplicas | `min=1`, `max=1`, una réplica `Running` |
| Recursos | `0.25 vCPU`, `0.5 GiB`, almacenamiento efímero `1 GiB` |
| Zona | Entorno sin redundancia de zona (`zoneRedundant: false`) |
| Liveness | `/health/live`, puerto 8080, `initialDelay 5`, `period 10`, `failureThreshold 3`, sin `timeoutSeconds` explícito |
| Readiness | `/health/ready`, puerto 8080, `initialDelay 5`, `period 10`, `failureThreshold 3`, sin `timeoutSeconds` explícito |
| Timeout efectivo | Los logs muestran `timeout in 1 seconds` para sondas. |
| Fallos de sonda | Últimos 7 días: 64 timeouts de readiness y 5 de liveness en la revisión Sprint 8; no se observó `reached failure threshold` para esa revisión. |
| Salud HTTP actual | `/health/live` = 200; `/health/ready` = 200 (reporta `redis` y `storage` sanos); `/health/degraded` = 404. |
| Dependencia Mongo | Connection string es `mongodb+srv`, incluye `w=majority`, no contiene `journal=false`, y usa `retryWrites`. El guard de arranque es compatible. |
| Journal | No está declarado explícitamente. Se delega al default del clúster Atlas; debe confirmarse en el Gate de producción. |
| Redis | `Redis__Enabled=true` con referencias a secretos `upstash-rest-url` y `upstash-rest-token`; el readiness actual lo reporta Healthy. No se probó una caída real. |
| Secretos | 15 secretos nativos de Container Apps. Están presentes los de Mongo, JWT, Redis, sal de rate limit, SMTP, Cloudinary y documentos. No se publicaron valores; la URI de Mongo se evaluó solo para `w`/`journal` sin imprimirla. No hay referencias a Key Vault. |
| Swagger | `Api__EnableSwagger=true` en el despliegue actual. El documento de readiness recomendaba `false`; hay deriva de configuración. Cookie documental de 15 minutos. |
| Proxy | `Proxy__TrustForwardedHeaders=true`, `Proxy__KnownProxies__0=127.0.0.1`, `Proxy__KnownProxies__1=::1`, `Proxy__KnownNetworks__0=100.64.0.0/10`. |
| Recuperación de contraseña | `PasswordRecovery__ResetLinkBaseUrl` no está presente en el entorno actual. El endpoint de solicitud responde de forma genérica, pero no puede generar el enlace de recuperación; es un Gate de configuración, no un defecto de código. |
| ACR | `acrunihomedev`, Basic, `adminUserEnabled=false`, identidad del sistema con pull. Sin retención ni trust policy configuradas. |
| Tag de imagen | El tag `6af478e9...` apunta hoy al digest `sha256:ef756ee0ada079023f2f38f0da3899dcf82b83454c5bb0f8791bf765b588b115`, creado el 2026-11-28T23:33Z. La revisión se creó el 2026-11-26T04:35Z. El tag es mutable y fue republicado después de crear la revisión: **no se puede certificar desde la revisión qué digest exacto está ejecutándose**. |
| Alertas | No hay alertas métricas ni action groups en `rg-unihome-dev`. |
| Diagnóstico | No hay diagnostic settings a nivel de Container App. Los logs de consola y sistema llegan a `log-unihome-dev` (30 días de retención). No hay Application Insights ni exportador de trazas. |
| Rollback | Revisión anterior sana disponible: `unihome-api--fix-guard-20261125` (imagen `a811b680...`). También existen imágenes históricas en ACR. No se ejecutó ningún rollback. |

### Riesgos operativos observados

1. **Deriva de despliegue crítica:** la app desplegada no contiene la revocación durable del PR #78; logout/refresh revocado no invalida access tokens de inmediato en la versión antigua.
2. **Tag mutable:** el tag por SHA fue republicado; la revisión no registra digest. El despliegue debería fijar digest o verificar el digest efectivo antes de actualizar.
3. **Sondas de 1 s:** readiness hace ping y `listIndexes` contra Atlas; se observaron timeouts intermitentes. Antes de desplegar, considerar `timeoutSeconds` de al menos 5 para readiness (y valorar liveness), sin tocar la app.
4. **Una réplica y modo Single:** cualquier revisión/actualización puede implicar indisponibilidad breve; no hay staging aislado.
5. **Sin alertas:** no hay notificación automática de 503, caída de sonda o error 5xx.
6. **Swagger activo en Production:** superficie adicional; debe evaluarse si se mantiene `true` o se desactiva.
7. **Recuperación de contraseña incompleta en el entorno:** falta `PasswordRecovery__ResetLinkBaseUrl`; la solicitud responde 200 pero no se puede entregar un enlace utilizable.
8. **Secretos nativos sin Key Vault:** rotación y auditoría dependen de Container Apps; no se modificó nada.

## 3. Defectos reales identificados y corregidos

### D1 — Reactivación podía revivir sesiones residuales

**Riesgo:** si la revocación de sesiones fallaba durante una suspensión (Mongo/Redis
temporalmente no disponible), la cuenta quedaba `Suspended` con sesiones durables
sin revocar. Al reactivarla, el estado volvía a `Active` y esas sesiones podían
recuperar acceso (el access token ya emitido y el refresh seguían vigentes).

**Corrección:** `SetAccountStatusService` ahora limpia las sesiones residuales
antes de persistir `Active`. Si la limpieza falla, la cuenta permanece
`Suspended`; no se activa con sesiones vivas. La suspensión conserva el orden
estado→revocación para que un login concurrente ya vea la cuenta bloqueada.

**Pruebas nuevas:**
- `SetStatusAsync_ReactivarConSesionResidual_RevocaAntesDeActivar`
- `SetStatusAsync_ReactivarSiFallaLaRevocacion_MantieneCuentaSuspendida`

### D2 — Sesión creada durante el reseteo de contraseña podía sobrevivir

**Riesgo:** la recuperación de contraseña revocaba sesiones antes del CAS de
contraseña. Entre esa revocación y el cambio de hash, una sesión creada con la
contraseña anterior podía quedar fuera de la lista revocada y sobrevivir.

**Corrección:** `ConfirmPasswordResetService` ejecuta la revocación y denylist
antes y después del cambio de contraseña. La segunda pasada cierra la ventana.

**Prueba nueva:**
- `Confirm_SesionCreadaDuranteElReseteo_TambienQuedaRevocada`

No se modificaron contratos HTTP ni controles de autenticación.

## 4. Pruebas y verificaciones ejecutadas después de las correcciones

| Comando | Resultado |
|---|---|
| `dotnet build UniHome.Backend.slnx --configuration Release --no-restore -warnaserror` | **PASS**, 0 advertencias, 0 errores |
| `dotnet test tests/UniHome.UnitTests/... --no-build --no-restore` | **1151/1151 PASS** |
| `dotnet test tests/UniHome.IntegrationTests/... --no-build --no-restore` | **418 PASS, 12 SKIP**, 0 fail |
| `dotnet format UniHome.Backend.slnx --verify-no-changes --no-restore` | **PASS** |
| `git diff --check` | **PASS** |
| Pruebas dirigidas de sesión/refresh/logout/admin/recuperación | **78 unitarias + 76 integración PASS** |
| Job manual CI 46228361611 (SHA 99549ff) | **success**: build, Mongo efímero, mutación, Docker, Dockle, Container Smoke, OpenAPI, ZAP, RESTler y Hardening |
| Mongo CI del job anterior | **11/11 PASS**, MongoDB 8.0.34 efímero, 0 omitidas |

### Evidencia CI ya existente que no se repitió

- PR #78: `mergeable: MERGEABLE`, `mergeStateStatus: CLEAN`.
- PR check rollup: CodeQL, Semgrep, build, dependencias, Gitleaks, SonarCloud, Docker, Dockle, Container Smoke, OpenAPI, PR Quality Gate y Hardening Report en verde.
- Job manual 46228361611: DAST **WARN** (1 Medium: CSP `style-src unsafe-inline` en Swagger; 2 informativas), RESTler **WARN** (44/69 con 2xx, 0 HTTP 5xx, 0 bug buckets), mutación **61.01 %** (umbral 60).
- Sonar fue skipped en el `workflow_dispatch` de rama; el check de Sonar del PR está en verde.

**Importante:** las correcciones D1/D2 son locales y no forman parte del SHA
`99549ff`. Por tanto, la evidencia CI anterior **no cubre el código corregido**.
Se requiere un nuevo commit/push autorizado y una nueva ejecución CI. No se
ejecutó `git add`, commit, push, PR, merge ni despliegue.

## 5. Condiciones de integración del PR #78

### A. Merge técnico

- El código actual compila, 1151 unitarias y 418 integraciones pasan.
- Las correcciones D1/D2 están cubiertas con regresiones.
- El contrato HTTP no cambia.
- **Condición:** ejecutar CI completa sobre el nuevo commit. El dictamen de merge es **GO condicionado a ese run**, no al SHA anterior.

### B. Despliegue

- **NO-GO inmediato** mientras el código corregido no tenga CI nueva y no se
  resuelvan los Gates operativos:
  1. Confirmar digest de imagen inmutable y objetivo de rollback.
  2. Revisar `timeoutSeconds` de probes (1 s es frágil; se observaron timeouts).
  3. Decidir y documentar `Api__EnableSwagger` en Production.
  4. Configurar alertas mínimas y action group, o aceptar formalmente la ausencia.
  5. Confirmar journal efectivo del clúster Atlas.
  6. Configurar `PasswordRecovery__ResetLinkBaseUrl` si se habilitará recuperación de contraseña.
  7. Ejecutar el despliegue con aprobación humana y ventana, con rollback preparado.
- No se desplegó ni se modificó Azure.

### C. Riesgos operativos pendientes

- Deriva actual: el backend desplegado está 17 commits atrás y no contiene el
  endurecimiento de sesiones del PR.
- Tag mutable y digest no certificado en la revisión.
- Una sola réplica, modo Single, sin staging aislado.
- Sin alertas/action groups.
- Sondas de 1 s con timeouts intermitentes.
- Swagger activo en Production.
- Secretos nativos sin Key Vault.

## 6. Plan seguro de despliegue y rollback (no ejecutado)

1. Autorizar commit/push del código corregido y esperar CI completa.
2. Construir/publicar imagen con tag SHA y registrar digest real.
3. Confirmar que la revisión actual `unihome-api--sprint08-20261125` sigue
   `Healthy` y que `/health/live` y `/health/ready` responden 200.
4. Capturar `PREVIOUS_IMAGE`, `PREVIOUS_REVISION`, `PREVIOUS_FQDN` y digest.
5. Ajustar solo con autorización la configuración operativa de probes/alertas/Swagger.
6. Desplegar una revisión nueva con la imagen del commit aprobado; mantener modo
   `Single` y una réplica hasta que exista un entorno aislado.
7. Verificar `/health/live`, `/health/ready`, `/health/degraded`, una ruta
   protegida sin sesión (`401`), login/refresh/logout y una operación autenticada
   con cuenta de prueba autorizada.
8. Rollback preparado, sin ejecutar salvo fallo:
   ```powershell
   az containerapp update --name unihome-api --resource-group rg-unihome-dev `
     --image acrunihomedev.azurecr.io/unihome-api:<digest-o-tag-anterior> `
     --revision-suffix rollback-pr78-20261129
   ```
9. Verificar salud y tráfico tras rollback. Registrar digest, revisión y resultado.

## 7. Dictamen

- **Merge del PR #78:** **GO técnico condicionado** a que el nuevo commit con D1/D2 pase CI completa. El SHA actual `99549ff` ya está aprobado, pero no incluye las correcciones locales.
- **Despliegue a Azure:** **NO-GO** hasta completar CI nueva y los Gates operativos anteriores.
- **Producción actual:** **NO-GO** para declarar el endurecimiento de sesiones como desplegado; la revisión activa es anterior al PR #78 y no contiene la revocación durable.
