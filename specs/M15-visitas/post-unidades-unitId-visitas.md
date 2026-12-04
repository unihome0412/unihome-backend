# `POST /api/v1/unidades/{unitId}/visitas`

| Campo | Valor |
|---|---|
| Módulo | M15 – Visitas a unidades |
| HU | El estudiante solicita una visita a una unidad |
| Operación OpenAPI | `POST /api/v1/unidades/{unitId}/visitas` |
| Controlador | `src/UniHome.Api/Controllers/VisitasController.cs` → `RequestVisit` (`RequestVisitService.RequestAsync`) |

## Autenticación y autorización

`[Authorize]` (Bearer JWT). El estudiante es **siempre** la cuenta del JWT; cualquier `accountId`/`studentId` en el body se ignora. Sin sesión válida responde `401`.

## Request

- Parámetro de ruta: `unitId` (`Guid`).
- Body JSON, `[RequestSizeLimit(8 KB)]`:

```json
{ "fechaIso": "2026-12-04", "time": "18:00", "note": "Voy con mi mamá" }
```

## Response

`201 Created` con `VisitRequestItem` (sin cabecera `Location`: no existe un `GET` por id; la visita aparece en `GET /api/v1/visitas`):

```json
{
  "requestId": "9b1e…",
  "id": "3f2c…",
  "unitName": "Habitación Individual",
  "landlord": "Mariana Pérez",
  "requesterName": "Luis Gómez",
  "day": "Vie 4 dic",
  "fechaIso": "2026-12-04",
  "time": "18:00",
  "note": "Voy con mi mamá",
  "status": "Pendiente"
}
```

`id` es el `unitId`; `requestId` es el id de la visita. `unitName` es el tipo y la ocupación de la unidad (nunca la dirección). `requesterEmail` no aparece (ver privacidad en [get-visitas.md](get-visitas.md)). `Cache-Control: no-store`.

## Validaciones (`400`)

| Campo | Regla |
|---|---|
| `fechaIso` | Obligatorio, formato exacto `YYYY-MM-DD` y fecha válida. |
| `time` | Obligatorio, formato exacto `HH:00` con hora entre `09` y `18` (turnos de 1 hora; el último termina a las 19:00). |
| `note` | Opcional, máximo 300 caracteres (se recortan y colapsan espacios). |

## Códigos de error

Los `409`/`422` traen la extensión `code` en el ProblemDetails (estable, sin datos personales).

| Código | `code` | Causa |
|---|---|---|
| 400 | — | `fechaIso`, `time` o `note` inválidos. |
| 401 | — | Sesión inválida o ausente. |
| 404 | — | La unidad no existe, no está `Aprobada` y `Disponible`, o su dueño está suspendido o eliminado. |
| 409 | `horario_ocupado` | Ya hay una visita activa del mismo arrendador en esa fecha y hora (en cualquiera de sus unidades). |
| 413 | — | El cuerpo excede 8 KB. |
| 422 | `visita_propia` | La unidad es de la cuenta que solicita. |
| 422 | `horario_pasado` | El turno ya empezó (`inicio ≤ ahora`, en hora de la Ciudad de México). |
| 422 | `fuera_de_horario` | El turno no está en el horario del arrendador, el arrendador no tiene horario, o la fecha está fuera de la ventana de 14 días (hoy + 13). |
| 422 | `limite_pendientes` | El estudiante ya tiene 5 solicitudes `Pendiente`. |
| 429 | — | Más de 10 solicitudes por cuenta en 10 minutos. |
| 503 | — | MongoDB no disponible o `M15-001` sin aplicar (fail-closed). |

Orden de evaluación: formato (`400`) → rate limit (`429`) → unidad visible (`404`) → `visita_propia` → `horario_pasado` → `fuera_de_horario` → `limite_pendientes` → inserción (`409`).

## Reglas de negocio

- **Ocupación por arrendador.** Solo puede haber una visita activa (Pendiente o Confirmada) por arrendador + fecha + hora, sin importar la unidad. Lo garantiza el **índice único parcial** `ux_visitas_arrendador_fecha_hora_activa` (`{arrendadorId, fechaIso, hora}`, `partialFilterExpression: { activa: true }`) de `M15-001`; con dos solicitudes simultáneas, una gana (`201`) y la otra recibe `409`. Una visita Cancelada o Rechazada pasa a `activa: false` y libera el turno.
- **Fechas y zona horaria.** `fechaIso` y `time` se interpretan en `America/Mexico_City`. En MongoDB se guardan `fechaIso` y `hora` tal como los eligió el estudiante (para la unicidad del turno) y los instantes en UTC: `inicioUtc` (inicio del turno), `creadoEn` y `actualizadoEn`.
- **Límite de 5 pendientes (suave).** Se cuentan las visitas `Pendiente` del estudiante **antes** de insertar. Es un límite «suave»: dos solicitudes simultáneas del mismo estudiante podrían dejarlo con 6. El rate limit por cuenta hace ese caso improbable; las `Confirmada` no cuentan.
- **Rate limit.** 10 intentos por cuenta en 10 minutos con el `IDistributedRateLimiter` compartido (clave `unihome:rl:visit-request:<accountId>`); cuentan también los intentos rechazados. Fail-open si Redis no está disponible, igual que el chat: la unicidad del turno no depende de este límite.
- **Push.** Al crear la visita se encola un aviso al arrendador con `title` `Visitas`, `body` fijo «Tienes una nueva solicitud de visita» y `data` = `{ tipo: "visita", visitaId }`. Nunca lleva nombres, correo ni la nota. Usa el dispatcher de M14 (PR #87) en segundo plano: si Expo falla, la visita ya quedó guardada.
- **Cascada.** Al suspender (`PUT /admin/cuentas/{id}/estado`) o eliminar (`DELETE /cuentas/mi-cuenta`) una cuenta se cancelan sus visitas activas, como estudiante y como arrendador, con `cancelReason` «Cuenta no disponible» y sin aviso push.

## Persistencia

Colección `visitas` (`M15-001`): `_id`, `unitId`, `arrendadorId`, `estudianteId`, `fechaIso`, `hora`, `inicioUtc`, `nota?`, `estado`, `activa`, `motivo?`, `creadoEn`, `actualizadoEn`. Validador `$jsonSchema` strict/error: tipos, `hora` con patrón `^(09|1[0-8]):00$`, `estado` en los 4 valores, `nota` ≤ 300, `motivo` ≤ 120 y `activa` coherente con `estado` (`oneOf`).

## Controles de seguridad aplicados

- `accountId` solo del JWT (API1/API3); prueba `Solicitar_IgnoraCualquierCuentaEnElBody`.
- Unicidad del turno en la base, no en memoria (condición de carrera cubierta con MongoDB real).
- Rate limit por cuenta, `RequestSizeLimit` 8 KB y tope de pendientes (API4).
- Push sin datos personales ni la nota.

## Pruebas que la cubren

- Unitarias: `tests/UniHome.UnitTests/Application/VisitServicesTests.cs` (todos los `Solicitar_*`, incluidos `Solicitar_UltimoTurnoDeLas1800_DebeAceptarse`, `Solicitar_DosSolicitudesSimultaneasAlMismoTurno_SoloUnaGana`, `Solicitar_SextaPendiente_DebeResponder422LimitePendientes`, `Solicitar_ExcedeElRateLimitPorCuenta_DebeResponder429`), `tests/UniHome.UnitTests/Domain/VisitDomainTests.cs`, `PushNotificationDispatcherTests.Dispatch_Visita_EnviaTextoFijoConVisitaIdYSinDatosPersonales`.
- Integración: `tests/UniHome.IntegrationTests/VisitasEndpointTests.cs` (`Solicitar_*`: `201`, `400`, `404`, `409`, `422` con `code`, `429`, concurrencia HTTP y `SinSesion_DebeResponder401`).
- Mongo real (opt-in, job `mongo-db-test`): `MongoVisitsPersistenceTests.SolicitudesSimultaneasAlMismoTurnoDelArrendador_SoloUnaSeInserta` (8 inserciones simultáneas, exactamente una gana; cancelar libera el turno) y `Validador_RechazaTurnoFueraDeRangoYActivaIncoherente`.
- OpenAPI: `OpenApi_M15_VisitasConBearerYCodigosDeLaSpec`.

## Revisión de seguridad (skill `revision-seguridad`, 2026-12-03)

| Control | Resultado | Evidencia |
|---|---|---|
| API1 BOLA/IDOR | OK | `accountId` solo del claim `sub` (`AuthenticatedControllerBase.TryGetAccountId`); visitas y horarios se filtran o se autorizan contra la cuenta del JWT; visita ajena → `404` (`CambiarEstado_VisitaAjenaOInexistente_DebeResponder404`, `Listar_ConCursor_PaginaSinRepetirYSoloVisitasPropias`). |
| API2 autenticación | OK | `[Authorize]` a nivel de clase en `VisitasController`; `security: Bearer` en el OpenAPI real (`OpenApi_M15_VisitasConBearerYCodigosDeLaSpec`); `401` sin sesión (`SinSesion_DebeResponder401`). |
| API3 asignación masiva / exposición | OK | DTOs `record` explícitos sin ids de cuenta ni `activa`; `requesterEmail` solo para el arrendador con visita `Confirmada`; push sin nombres, correo, nota ni motivo. |
| API4 consumo de recursos | OK | `RequestSizeLimit` 8 KB, `limite` ≤ 50, rate limit 10/600 s por cuenta en `POST` (fail-open) y límite suave de 5 `Pendiente`. |
| API5 autorización por función | N/A | Ninguna ruta `/admin/*`; la cascada desde `PUT /admin/cuentas/{id}/estado` reutiliza la policy `Admin` existente. |
| API8 configuración | OK | `Cache-Control: no-store` global para `/api/v1/visitas`, `/api/v1/mis-horarios-visita` y `/api/v1/unidades/{id}/horarios-visita` y `/api/v1/unidades/{id}/visitas` (incluye `401`); sin cambios de CORS ni cabeceras. |
| Inyección NoSQL | OK | Filtros tipados (`Builders<>.Filter`) con GUIDs, enums y fechas formateadas por el dominio; el cursor se valida (longitud, base64url, `ticks.idN`). |
| Secretos | OK | `git diff` sin cadenas de conexión, claves ni tokens reales. |
| Revisión estática (`/security-review`) | Sin hallazgos ≥ 8/10 | Revisión del diff completo de M15. |

Pendientes conocidos que este cambio no toca y siguen abiertos (ver `README.md`): DEC-09, DEC-10, ADR-005, autosuspensión/autoeliminación de administrador y `ForwardedHeaders`. El rate limit de M15 es por cuenta, así que no depende de `ForwardedHeaders`.
