# `PUT /api/v1/admin/cuentas/{accountId}/estado`

| Campo | Valor |
|---|---|
| Módulo | M13 – Administración de cuentas |
| HU | HU-072 |
| Operación OpenAPI | `PUT /api/v1/admin/cuentas/{accountId}/estado` |
| Controlador | `src/UniHome.Api/Controllers/AdminCuentasController.cs` → `SetStatus` (EP-M13-01) |

## Autenticación y autorización

Policy **Admin** a nivel de clase (ver [`get-admin-cuentas.md`](get-admin-cuentas.md)).
**Cerrado en el Bloque 4 de la auditoría:**
`SetAccountStatusService.SetStatusAsync(callerAccountId, targetAccountId, suspender, ...)`
ahora recibe el id del administrador autenticado (`AdminCuentasController.SetStatus`
lo obtiene de `TryGetAccountId`, nunca del cuerpo de la petición) y rechaza
con `403` si `callerAccountId == targetAccountId`, antes de tocar
`IAccountRepository`. Un administrador ya no puede suspender, reactivar
ni de cualquier otra forma cambiar el estado de su propia cuenta a través
de este endpoint.

## Request

Parámetro de ruta `accountId` (`Guid`). Body JSON
`CambiarEstadoCuentaRequest` con `Suspendida` (bool).
`RequestSizeLimit(8 * 1024)`.

## Response

`200 OK` con `AdminCuentaResponse.FromDomain(value)`.

## Validaciones

- `accountId` debe existir; si no, `404`.
- `account.Suspend()` / `account.Reactivate()` (reglas de dominio): si la
  cuenta ya está en el estado destino, o está `Deleted`, lanzan
  `InvalidOperationException` → `400` sobre el campo `estado`.

## Códigos de error

| Código | Causa |
|---|---|
| 400 | La cuenta ya está suspendida/activa, o está eliminada (no admite cambio de estado). |
| 401 | Sin sesión válida. |
| 403 | La cuenta no tiene privilegio administrativo, o el administrador intenta cambiar el estado de su propia cuenta. |
| 404 | La cuenta objetivo no existe. |
| 409 | La cuenta cambió entre la lectura y la escritura (versión optimista obsoleta); la escritura se rechaza. |
| 413 | Solicitud excede 8 KB. |
| 503 | Preflight de esquema Mongo fallido. |

## Reglas de negocio

- **Suspender revoca todas las sesiones activas** de la cuenta objetivo
  (`IRefreshSessionRepository.RevokeAllForAccountAsync`, razón
  `"account_suspended_by_admin"`), igual que la eliminación de cuenta
  (HU-096): una cuenta suspendida no debe seguir operando con un token ya
  emitido (consistente con BE-SEC-008, revisión de estado en cada
  petición autenticada).
- Reactivar **no restaura** sesiones. Antes de volver a `Active` revoca
  cualquier sesión residual que hubiera quedado si la revocación durante
  la suspensión falló (razón `"account_reactivation_cleanup"`). Si esa
  limpieza falla, la cuenta permanece `Suspended` y la operación puede
  reintentarse; nunca se activa con sesiones residuales vivas.
- Cada escritura de cuenta comprueba la versión optimista leída; una confirmación de correo,
  edición de perfil o reset concurrente no puede sobrescribir el estado
  `Suspended`/`Deleted` con una instantánea obsoleta. Un conflicto de versión
  responde `409` y no ejecuta efectos secundarios de la suspensión/reactivación.
- **Cascada sobre unidades y propiedades (Bloque 4):** al suspender, se
  vencen de inmediato (`expiresAt = ahora`) las invitaciones vigentes de
  todas las unidades del propietario (`IUnitInvitationRepository.ExpireActiveByUnitIdsAsync`)
  y se evicta por tag el output cache público (`IPublicCacheInvalidator`,
  `PublicCacheTags.Exploration`), así que sus unidades/propiedades
  desaparecen de inmediato de exploración (mapa, lista, tarjeta) y de la
  ficha autenticada (`GetUnitCardService`/`GetUnitDetailService`/
  `ExploreUnitsService` filtran por `IAccountRepository.ListBlockedIdsAsync`/
  `FindAccessStateAsync`), sin esperar el TTL del cache. Al reactivar
  también se evicta el mismo tag para que las propiedades reaparezcan de
  inmediato, pero las invitaciones que ya vencieron **no se reviven**:
  quien tenía un código antes de la suspensión debe pedir uno nuevo al
  propietario. **Decisión deliberada:** los inquilinos ya activos (con
  `OccupancyLink` vigente) no se expulsan ni se tocan al suspender o
  reactivar; solo se bloquea la unión de inquilinos *nuevos* y la
  visibilidad pública. Ver Memoria.md, incidente del Bloque 4.
- Reutiliza `cuentas` (`M01-001`), `unidades` (`M05-001`) e
  `invitaciones_unidad` (`M09-001`); sin migración nueva.

## Controles de seguridad aplicados

- Autorización por función en `/admin/*`.
- Revocación inmediata de sesiones al suspender, cerrando la ventana de
  uso de un token ya emitido.
- Al reactivar, limpieza de sesiones residuales antes de escribir `Active`;
  un fallo de esa limpieza mantiene la cuenta suspendida.
- **Autosuspensión bloqueada (Bloque 4):** `callerAccountId == targetAccountId`
  devuelve `403` antes de leer o modificar la cuenta; cubierto por
  `SetStatusAsync_UnAdminIntentaCambiarSuPropioEstado_DevuelveForbidden` y
  `CambiarEstado_UnAdminSobreSuPropiaCuenta_DebeResponder403`.
- **Cascada de suspensión (Bloque 4):** invitaciones vencidas de inmediato
  y contenido público invalidado; cubierto por
  `SetStatusAsync_Suspender_VenceLasInvitacionesVigentesYEvictaElCachePublico`,
  `SetStatusAsync_Reactivar_EvictaElCachePublicoParaQueLasPropiedadesReaparezcan`
  y, de punta a punta vía HTTP,
  `tests/UniHome.IntegrationTests/AccountStatusCascadeEndpointTests.cs::Suspender_OcultaDeInmediatoYRechazaUnirse_Reactivar_Restaura_SinRevivirElCodigo`.

## Pruebas que la cubren

- Unitarias: `tests/UniHome.UnitTests/Application/SetAccountStatusServiceTests.cs`
  (`SetStatusAsync_Suspender_CambiaEstadoYRevocaTodasLasSesiones`,
  `SetStatusAsync_ReactivarSinSesionesResiduales_CambiaEstado`,
  `SetStatusAsync_CuentaInexistente_DevuelveNotFound`,
  `SetStatusAsync_SuspenderUnaCuentaYaSuspendida_DevuelveValidationFailed`,
  `SetStatusAsync_ReactivarUnaCuentaEliminada_DevuelveValidationFailed`,
  `SetStatusAsync_ReactivarConSesionResidual_RevocaAntesDeActivar`,
  `SetStatusAsync_ReactivarSiFallaLaRevocacion_MantieneCuentaSuspendida`,
  `ActualizacionObsoleta_TrasSuspension_NoResucitaLaCuenta`,
  `SetStatusAsync_SuspenderConConflictoCAS_NoEjecutaEfectosSecundarios`,
  `SetStatusAsync_ReactivarConConflictoCAS_RevocaResidualesPeroNoEvictaNiAudita`,
  `SetStatusAsync_UnAdminIntentaCambiarSuPropioEstado_DevuelveForbidden`).
- Integración: `tests/UniHome.IntegrationTests/AdminCuentasEndpointTests.cs`
  (`Suspender_ComoAdmin_DebeResponder200YRevocarSesionesDelUsuario`,
  `Reactivar_SobreCuentaSuspendida_DebeResponder200YVolverActiva`,
  `CambiarEstado_CuentaInexistente_DebeResponder404`,
  `CambiarEstado_SinPrivilegioAdministrativo_DebeResponder403`,
  `CambiarEstado_UnAdminSobreSuPropiaCuenta_DebeResponder403`).
- Conflictos CAS: `tests/UniHome.IntegrationTests/ConcurrencyConflictEndpointTests.cs`
  (`SuspenderCuenta_ConflictoDeVersion_DebeResponder409`,
  `ReactivarCuenta_ConflictoDeVersion_DebeResponder409`).
- Seguridad: cubierto por el recorrido dinámico de ZAP y la gramática
  RESTler sobre el documento OpenAPI.
